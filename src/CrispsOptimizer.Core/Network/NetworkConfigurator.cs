using System.Text.Json;
using System.Text.RegularExpressions;
using CrispsOptimizer.Core.Platform;

namespace CrispsOptimizer.Core.Network;

/// <summary>
/// 网络栈的读取与修改。真实实现走 NetAdapter / NetTCPIP / NetQos 模块与 netsh；
/// 测试中用内存模型替代。
/// </summary>
public interface INetworkConfigurator
{
    /// <summary>读取网络状态。结果会被缓存，<paramref name="forceRefresh"/> 为 true 时重新探测。</summary>
    Task<NetworkState> GetStateAsync(bool forceRefresh = false, CancellationToken cancellationToken = default);

    /// <summary>丢弃缓存，下次读取时重新探测。</summary>
    void Invalidate();

    /// <summary>按顺序执行一批变更；任何一条失败都会抛出异常并停止后续变更。</summary>
    Task ApplyAsync(IReadOnlyList<NetOp> operations, CancellationToken cancellationToken = default);

    /// <param name="level">normal / disabled / restricted / highlyrestricted / experimental。</param>
    Task SetAutoTuningLevelAsync(string level, CancellationToken cancellationToken = default);

    Task<LoopbackLargeMtu> GetLoopbackLargeMtuAsync(CancellationToken cancellationToken = default);

    Task SetLoopbackLargeMtuAsync(bool ipv6, bool enabled, CancellationToken cancellationToken = default);
}

public sealed partial class PowerShellNetworkConfigurator(IPowerShellHost powerShell, SystemTools tools) : INetworkConfigurator
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private NetworkState? _cached;

    // 只读探测脚本：一次进程启动取回所有需要的状态。
    // 只统计“物理且已启用”的网卡（Up / Disconnected），忽略虚拟网卡与已移除设备的残留项。
    private const string ProbeScript = """
        $physical = @(Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Where-Object { $_.Status -eq 'Up' -or $_.Status -eq 'Disconnected' })
        $names = @($physical | ForEach-Object { $_.Name })

        $adapters = @($physical | ForEach-Object {
            [ordered]@{
                name        = "$($_.Name)"
                description = "$($_.InterfaceDescription)"
                guid        = "$($_.InterfaceGuid)"
                status      = "$($_.Status)"
                medium      = [int]$_.NdisPhysicalMedium
                linkSpeed   = "$($_.LinkSpeed)"
            }
        })

        $rsc = @(Get-NetAdapterRsc -ErrorAction SilentlyContinue | Where-Object { $names -contains $_.Name } | ForEach-Object {
            # OperationalState is blank on adapters that cannot report it; fall back to the configured switch then.
            $op4 = if ($null -eq $_.IPv4OperationalState) { [bool]$_.IPv4Enabled } else { [bool]$_.IPv4OperationalState }
            $op6 = if ($null -eq $_.IPv6OperationalState) { [bool]$_.IPv6Enabled } else { [bool]$_.IPv6OperationalState }
            $reason = if ($op4 -or $op6) { 'NoFailure' } else { "$($_.IPv4FailureReason)" }
            [ordered]@{
                adapter         = "$($_.Name)"
                ipv4            = [bool]$_.IPv4Enabled
                ipv6            = [bool]$_.IPv6Enabled
                ipv4Operational = $op4
                ipv6Operational = $op6
                failureReason   = $reason
            }
        })

        $keywords = @('*InterruptModeration', '*EEE', 'EEELinkAdvertisement', 'AdvancedEEE', 'EnableGreenEthernet', '*RSS')
        $advanced = @(Get-NetAdapterAdvancedProperty -ErrorAction SilentlyContinue | Where-Object { ($names -contains $_.Name) -and ($keywords -contains $_.RegistryKeyword) } | ForEach-Object {
            [ordered]@{
                adapter      = "$($_.Name)"
                keyword      = "$($_.RegistryKeyword)"
                value        = "$(@($_.RegistryValue)[0])"
                defaultValue = "$($_.DefaultRegistryValue)"
                validValues  = @($_.ValidRegistryValues | Where-Object { $null -ne $_ } | ForEach-Object { "$_" })
                displayName  = "$($_.DisplayName)"
                displayValue = "$($_.DisplayValue)"
            }
        })

        $offload = Get-NetOffloadGlobalSetting -ErrorAction SilentlyContinue

        $tcp = @(Get-NetTCPSetting -ErrorAction SilentlyContinue | Where-Object { "$($_.SettingName)" -ne 'Automatic' } | ForEach-Object {
            [ordered]@{ name = "$($_.SettingName)"; congestion = "$($_.CongestionProvider)"; autoTuning = "$($_.AutoTuningLevelLocal)" }
        })

        $qos = @(Get-NetQosPolicy -ErrorAction SilentlyContinue | ForEach-Object {
            [ordered]@{ name = "$($_.Name)"; app = "$($_.AppPathNameMatchCondition)"; dscp = [int]$_.DSCPAction; owner = "$($_.Owner)" }
        })

        $pacer = @(Get-NetAdapterBinding -ComponentID ms_pacer -ErrorAction SilentlyContinue | Where-Object { $names -contains $_.Name } | ForEach-Object {
            [ordered]@{ adapter = "$($_.Name)"; enabled = [bool]$_.Enabled }
        })

        $vbs = $null
        $guard = Get-CimInstance -ClassName Win32_DeviceGuard -Namespace 'root\Microsoft\Windows\DeviceGuard' -ErrorAction SilentlyContinue
        if ($guard) {
            $vbs = [ordered]@{ status = [int]$guard.VirtualizationBasedSecurityStatus; hvci = [bool](@($guard.SecurityServicesRunning) -contains 2) }
        }

        $result = [ordered]@{
            adapters  = $adapters
            rsc       = $rsc
            advanced  = $advanced
            globalRsc = "$($offload.ReceiveSegmentCoalescing)"
            globalRss = "$($offload.ReceiveSideScaling)"
            tcp       = $tcp
            qos       = $qos
            pacer     = $pacer
            vbs       = $vbs
        }
        ConvertTo-Json -InputObject $result -Depth 6 -Compress
        """;

    // 变更脚本：网卡一律按 InterfaceGuid 定位（改名不影响），设置项一律先取对象再经管道交给 Set-* cmdlet，
    // 不把名字/关键字作为参数传入——那些参数支持通配符，"*EEE" 之类的关键字会被当成模式误伤其它属性。
    private const string ApplyScript = """
        $payload = ConvertFrom-Json -InputObject $env:CRISPS_ARGS
        $all = @(Get-NetAdapter -ErrorAction SilentlyContinue)

        function Resolve-CrispsAdapter($op) {
            $found = @($all | Where-Object { "$($_.InterfaceGuid)" -eq "$($op.guid)" })
            if ($found.Count -eq 0) { $found = @($all | Where-Object { $_.Name -eq $op.adapter }) }
            if ($found.Count -eq 0) { throw "Network adapter not found: $($op.adapter)" }
            return $found[0]
        }

        function Switch-CrispsState($enabled) { if ($enabled) { 'Enabled' } else { 'Disabled' } }

        foreach ($op in @($payload.ops)) {
            switch ("$($op.op)") {
                'rsc' {
                    $adapter = Resolve-CrispsAdapter $op
                    $item = @(Get-NetAdapterRsc -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq $adapter.Name })
                    if ($item.Count -eq 0) { throw "Adapter does not expose RSC: $($adapter.Name)" }
                    if ($op.ipv4) { $item | Enable-NetAdapterRsc -IPv4 -NoRestart -Confirm:$false } else { $item | Disable-NetAdapterRsc -IPv4 -NoRestart -Confirm:$false }
                    if ($op.ipv6) { $item | Enable-NetAdapterRsc -IPv6 -NoRestart -Confirm:$false } else { $item | Disable-NetAdapterRsc -IPv6 -NoRestart -Confirm:$false }
                }
                'adv' {
                    $adapter = Resolve-CrispsAdapter $op
                    $item = @(Get-NetAdapterAdvancedProperty -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq $adapter.Name -and $_.RegistryKeyword -eq $op.keyword })
                    if ($item.Count -eq 0) { throw "Advanced property not found: $($adapter.Name) / $($op.keyword)" }
                    $item | Set-NetAdapterAdvancedProperty -RegistryValue "$($op.value)" -NoRestart -Confirm:$false
                }
                'globalRsc' { Set-NetOffloadGlobalSetting -ReceiveSegmentCoalescing (Switch-CrispsState $op.enabled) -Confirm:$false }
                'globalRss' { Set-NetOffloadGlobalSetting -ReceiveSideScaling (Switch-CrispsState $op.enabled) -Confirm:$false }
                'qosCreate' {
                    New-NetQosPolicy -Name "$($op.name)" -AppPathNameMatchCondition "$($op.app)" -IPProtocolMatchCondition TCP -DSCPAction ([sbyte]$op.dscp) -NetworkProfile All -Confirm:$false | Out-Null
                }
                'qosRemove' {
                    Get-NetQosPolicy -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq $op.name } | Remove-NetQosPolicy -Confirm:$false
                }
                'pacer' {
                    $adapter = Resolve-CrispsAdapter $op
                    $item = @(Get-NetAdapterBinding -ComponentID ms_pacer -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq $adapter.Name })
                    if ($item.Count -eq 0) { throw "QoS Packet Scheduler binding not found: $($adapter.Name)" }
                    if ($op.enabled) { $item | Enable-NetAdapterBinding -Confirm:$false } else { $item | Disable-NetAdapterBinding -Confirm:$false }
                }
                'restart' {
                    $adapter = Resolve-CrispsAdapter $op
                    $wasUp = ($adapter.Status -eq 'Up')
                    $adapter | Restart-NetAdapter -Confirm:$false
                    # Wait for the adapter to come back: up to 25 s to reconnect if it was connected, 10 s otherwise.
                    $deadline = (Get-Date).AddSeconds($(if ($wasUp) { 25 } else { 10 }))
                    do {
                        Start-Sleep -Milliseconds 500
                        $now = @(Get-NetAdapter -ErrorAction SilentlyContinue | Where-Object { "$($_.InterfaceGuid)" -eq "$($adapter.InterfaceGuid)" })
                        $status = if ($now.Count -gt 0) { "$($now[0].Status)" } else { '' }
                        $ready = if ($wasUp) { $status -eq 'Up' } else { $status -eq 'Up' -or $status -eq 'Disconnected' }
                    } while (-not $ready -and (Get-Date) -lt $deadline)
                }
                default { throw "Unknown operation: $($op.op)" }
            }
        }
        '{"ok":true}'
        """;

    public async Task<NetworkState> GetStateAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_cached is not null && !forceRefresh)
            {
                return _cached;
            }

            var json = await powerShell.RunAsync(ProbeScript, null, cancellationToken).ConfigureAwait(false);
            _cached = ParseState(json);
            return _cached;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Invalidate() => _cached = null;

    public async Task ApplyAsync(IReadOnlyList<NetOp> operations, CancellationToken cancellationToken = default)
    {
        if (operations.Count == 0)
        {
            return;
        }

        var payload = JsonSerializer.Serialize(new NetOpBatch { Ops = [.. operations] }, CoreJsonContext.Default.NetOpBatch);
        try
        {
            await powerShell.RunAsync(ApplyScript, payload, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Invalidate();
        }
    }

    public async Task SetAutoTuningLevelAsync(string level, CancellationToken cancellationToken = default)
    {
        var token = level.ToLowerInvariant();
        if (token is not ("normal" or "disabled" or "restricted" or "highlyrestricted" or "experimental"))
        {
            throw new ArgumentException($"无效的接收窗口自动调节级别：{level}", nameof(level));
        }

        try
        {
            var result = await tools.RunAsync("netsh.exe", $"int tcp set global autotuninglevel={token}", cancellationToken).ConfigureAwait(false);
            EnsureSuccess(result, "设置接收窗口自动调节级别");
        }
        finally
        {
            Invalidate();
        }
    }

    public async Task<LoopbackLargeMtu> GetLoopbackLargeMtuAsync(CancellationToken cancellationToken = default)
    {
        var ipv4 = await tools.RunAsync("netsh.exe", "int ipv4 show global", cancellationToken).ConfigureAwait(false);
        var ipv6 = await tools.RunAsync("netsh.exe", "int ipv6 show global", cancellationToken).ConfigureAwait(false);
        return new LoopbackLargeMtu(ParseLoopbackLargeMtu(ipv4.StdOut), ParseLoopbackLargeMtu(ipv6.StdOut));
    }

    public async Task SetLoopbackLargeMtuAsync(bool ipv6, bool enabled, CancellationToken cancellationToken = default)
    {
        var family = ipv6 ? "ipv6" : "ipv4";
        var value = enabled ? "enable" : "disable";
        var result = await tools.RunAsync("netsh.exe", $"int {family} set global loopbacklargemtu={value}", cancellationToken).ConfigureAwait(false);
        EnsureSuccess(result, $"设置 {family.ToUpperInvariant()} 回环大 MTU");
    }

    internal static NetworkState ParseState(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, CoreJsonContext.Default.NetworkState)
                ?? throw new PowerShellException("网络状态探测没有返回数据。");
        }
        catch (JsonException ex)
        {
            throw new PowerShellException($"无法解析网络状态探测结果：{ex.Message}");
        }
    }

    /// <summary>
    /// 解析 <c>netsh int ipvX show global</c> 中的回环大 MTU 开关。
    /// 正常情况下输出已被 chcp 437 回退为英文；中文标签作为兜底。
    /// </summary>
    internal static bool? ParseLoopbackLargeMtu(string output)
    {
        var match = LoopbackLargeMtuRegex().Match(output);
        if (!match.Success)
        {
            return null;
        }

        return match.Groups[1].Value.StartsWith("enable", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"(?:Loopback\s+Large\s+Mtu|环回大\s*Mtu)\s*[:：]\s*(enabled?|disabled?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LoopbackLargeMtuRegex();

    private static void EnsureSuccess(CommandResult result, string action)
    {
        if (!result.Success)
        {
            throw new CommandFailedException($"{action}失败：{result.Describe()}");
        }
    }
}
