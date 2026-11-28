using System.Text.Json.Serialization.Metadata;
using CrispsOptimizer.Core.Network;
using CrispsOptimizer.Core.Platform;

namespace CrispsOptimizer.Core.Tweaks;

public sealed record RscAdapterSnapshot
{
    public string Name { get; set; } = string.Empty;

    public string Guid { get; set; } = string.Empty;

    public bool IPv4 { get; set; }

    public bool IPv6 { get; set; }
}

public sealed record RscSnapshot
{
    /// <summary>全局 RSC 原本是否启用。</summary>
    public bool GlobalEnabled { get; set; }

    public RscAdapterSnapshot[] Adapters { get; set; } = [];
}

/// <summary>
/// 禁用接收段合并（RSC）：全局 <c>rsc=disabled</c> + 逐网卡 <c>Disable-NetAdapterRsc</c>。
/// <para>
/// 决定性的是全局开关：它一关，所有网卡上的 RSC 都不再工作。逐网卡的开关只是把意图写得更彻底，
/// 而且并非每块网卡都接受——有的驱动把这项设置锁死（实测 Realtek Wi-Fi 7 网卡如此），
/// 修改会报错。因此全局开关必须成功，逐网卡部分是尽力而为：网卡拒绝时不算失败，只在结果里注明。
/// </para>
/// </summary>
public sealed class NicRscTweak(TweakDescriptor descriptor) : Tweak<RscSnapshot>(descriptor)
{
    protected override JsonTypeInfo<RscSnapshot> SnapshotType => CoreJsonContext.Default.RscSnapshot;

    public override async Task<TweakStatus> GetStatusAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        var globalEnabled = state.GlobalRscEnabled;
        var details = new List<StatusDetail>
        {
            new("全局接收段合并", globalEnabled ? "已启用" : "已禁用", !globalEnabled),
        };

        foreach (var rsc in state.Rsc)
        {
            // 全局已关：各网卡一律不生效，仅作说明。全局未关：正在生效的网卡标为未达标。
            bool? ok = globalEnabled && rsc.IsOperational ? false : null;
            var text = globalEnabled ? rsc.DescribeOperationalState() : "已由全局开关禁用";
            details.Add(new StatusDetail($"{rsc.Adapter}（网卡 RSC）", text, ok));
        }

        return globalEnabled
            ? new TweakStatus(TweakState.NotOptimized, "RSC 处于启用状态（Windows 默认）", details)
            : new TweakStatus(TweakState.Optimized, "RSC 已全局禁用", details);
    }

    protected override async Task<RscSnapshot> CaptureCoreAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        return new RscSnapshot
        {
            GlobalEnabled = state.GlobalRscEnabled,
            Adapters = [.. state.Rsc.Select(r => new RscAdapterSnapshot
            {
                Name = r.Adapter,
                Guid = state.FindAdapterByName(r.Adapter)?.Guid ?? string.Empty,
                IPv4 = r.IPv4,
                IPv6 = r.IPv6,
            })],
        };
    }

    protected override RscSnapshot Merge(RscSnapshot existing, RscSnapshot fresh)
    {
        var known = existing.Adapters.Select(a => a.Guid).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return existing with { Adapters = [.. existing.Adapters, .. fresh.Adapters.Where(a => !known.Contains(a.Guid))] };
    }

    public override async Task ApplyAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);

        // 先关全局开关：这一步失败就是整项失败。
        if (state.GlobalRscEnabled)
        {
            await services.Network.ApplyAsync([NetOp.SetGlobalRsc(false)], cancellationToken).ConfigureAwait(false);
        }

        foreach (var rsc in state.Rsc.Where(r => r.IsConfigured))
        {
            if (state.FindAdapterByName(rsc.Adapter) is { } adapter)
            {
                await TrySetAdapterAsync(services, scope, adapter, ipv4: false, ipv6: false, "已由全局开关统一禁用，效果相同", cancellationToken).ConfigureAwait(false);
            }
        }
    }

    protected override async Task RestoreCoreAsync(RscSnapshot snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        foreach (var saved in snapshot.Adapters)
        {
            // 网卡已被拔出/移除时跳过；它不在场，也就没有需要还原的东西。
            var adapter = state.FindAdapter(saved.Guid, saved.Name);
            var current = adapter is null ? null : state.Rsc.FirstOrDefault(r => string.Equals(r.Adapter, adapter.Name, StringComparison.OrdinalIgnoreCase));
            if (adapter is null || current is null || (current.IPv4 == saved.IPv4 && current.IPv6 == saved.IPv6))
            {
                continue;
            }

            await TrySetAdapterAsync(services, scope, adapter, saved.IPv4, saved.IPv6, "它的设置保持现状", cancellationToken).ConfigureAwait(false);
        }

        // 最后恢复全局开关：这一步失败就是整项失败，备份会被保留以便重试。
        if (state.GlobalRscEnabled != snapshot.GlobalEnabled)
        {
            await services.Network.ApplyAsync([NetOp.SetGlobalRsc(snapshot.GlobalEnabled)], cancellationToken).ConfigureAwait(false);
        }
    }

    protected override async Task<RscSnapshot?> GetDefaultSnapshotAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        return new RscSnapshot
        {
            GlobalEnabled = true,
            Adapters = [.. state.Rsc.Select(r => new RscAdapterSnapshot
            {
                Name = r.Adapter,
                Guid = state.FindAdapterByName(r.Adapter)?.Guid ?? string.Empty,
                IPv4 = true,
                IPv6 = true,
            })],
        };
    }

    /// <summary>修改单块网卡的 RSC 开关。成功才登记重启；网卡拒绝时记一条备注，不抛出。</summary>
    private static async Task TrySetAdapterAsync(
        TweakServices services,
        OperationScope scope,
        AdapterInfo adapter,
        bool ipv4,
        bool ipv6,
        string consequence,
        CancellationToken cancellationToken)
    {
        try
        {
            await services.Network.ApplyAsync([NetOp.SetRsc(adapter, ipv4, ipv6)], cancellationToken).ConfigureAwait(false);
            scope.RequestAdapterRestart(adapter);
        }
        catch (PowerShellException)
        {
            scope.AddNote($"网卡“{adapter.Name}”的驱动不接受单独修改 RSC，{consequence}。");
        }
    }
}

public sealed record AdvancedPropertySnapshot
{
    public string Adapter { get; set; } = string.Empty;

    public string Guid { get; set; } = string.Empty;

    public string Keyword { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;
}

public sealed record AdvancedSnapshot
{
    public AdvancedPropertySnapshot[] Items { get; set; } = [];
}

/// <summary>
/// 把网卡驱动的一组“高级属性”改为目标值（中断节流、节能以太网等）。
/// 只处理驱动确实提供、且取值范围允许目标值的属性；没有任何网卡提供时判为“不适用”。
/// </summary>
public sealed class NicAdvancedPropertyTweak(
    TweakDescriptor descriptor,
    IReadOnlyList<string> keywords,
    string targetValue,
    string notApplicableReason) : Tweak<AdvancedSnapshot>(descriptor)
{
    protected override JsonTypeInfo<AdvancedSnapshot> SnapshotType => CoreJsonContext.Default.AdvancedSnapshot;

    public override async Task<TweakStatus> GetStatusAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        var properties = Select(state);
        if (properties.Count == 0)
        {
            return TweakStatus.NotApplicable(notApplicableReason);
        }

        var details = properties
            .Select(p => new StatusDetail(
                $"{p.Adapter} · {Label(p)}",
                string.IsNullOrEmpty(p.DisplayValue) ? p.Value : p.DisplayValue,
                p.Value == targetValue))
            .ToList();
        return TweakStatus.FromDetails(details, "已全部关闭", "处于开启状态", "部分已关闭");
    }

    protected override async Task<AdvancedSnapshot> CaptureCoreAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        return new AdvancedSnapshot
        {
            Items = [.. Select(state).Select(p => new AdvancedPropertySnapshot
            {
                Adapter = p.Adapter,
                Guid = state.FindAdapterByName(p.Adapter)?.Guid ?? string.Empty,
                Keyword = p.Keyword,
                Value = p.Value,
            })],
        };
    }

    protected override AdvancedSnapshot Merge(AdvancedSnapshot existing, AdvancedSnapshot fresh)
    {
        var known = existing.Items.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new AdvancedSnapshot { Items = [.. existing.Items, .. fresh.Items.Where(i => !known.Contains(Key(i)))] };
    }

    public override async Task ApplyAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        var changes = new List<(AdapterInfo Adapter, string Keyword, string Value)>();
        foreach (var property in Select(state).Where(p => p.Value != targetValue))
        {
            if (state.FindAdapterByName(property.Adapter) is { } adapter)
            {
                changes.Add((adapter, property.Keyword, targetValue));
            }
        }

        await SetEachAsync(services, scope, changes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 逐条写入，互不牵连：某块网卡的某个属性写不进去，不妨碍其它属性照常生效。
    /// 全部尝试完之后，如果有失败的再一并报告（该项记为失败，已成功的部分保持生效，备份保留）。
    /// 只有确实改动成功的网卡才登记重启。
    /// </summary>
    private static async Task SetEachAsync(
        TweakServices services,
        OperationScope scope,
        IReadOnlyList<(AdapterInfo Adapter, string Keyword, string Value)> changes,
        CancellationToken cancellationToken)
    {
        var failures = new List<string>();
        foreach (var (adapter, keyword, value) in changes)
        {
            try
            {
                await services.Network.ApplyAsync([NetOp.SetAdvanced(adapter, keyword, value)], cancellationToken).ConfigureAwait(false);
                scope.RequestAdapterRestart(adapter);
            }
            catch (PowerShellException ex)
            {
                failures.Add($"{adapter.Name} 的 {keyword}：{ex.Message}");
            }
        }

        if (failures.Count > 0)
        {
            throw new PowerShellException("部分网卡属性未能写入——" + string.Join("；", failures));
        }
    }

    protected override async Task RestoreCoreAsync(AdvancedSnapshot snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        var changes = new List<(AdapterInfo Adapter, string Keyword, string Value)>();
        foreach (var saved in snapshot.Items)
        {
            // 备份文件是外部输入：只还原本项负责的关键字，且值必须在驱动声明的取值范围内。
            if (!keywords.Contains(saved.Keyword, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var adapter = state.FindAdapter(saved.Guid, saved.Adapter);
            var current = adapter is null
                ? null
                : state.Advanced.FirstOrDefault(p =>
                    string.Equals(p.Adapter, adapter.Name, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(p.Keyword, saved.Keyword, StringComparison.OrdinalIgnoreCase));
            if (adapter is null || current is null || current.Value == saved.Value || !current.Accepts(saved.Value))
            {
                continue;
            }

            changes.Add((adapter, current.Keyword, saved.Value));
        }

        await SetEachAsync(services, scope, changes, cancellationToken).ConfigureAwait(false);
    }

    protected override async Task<AdvancedSnapshot?> GetDefaultSnapshotAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        return new AdvancedSnapshot
        {
            Items = [.. Select(state)
                .Where(p => !string.IsNullOrEmpty(p.DefaultValue))
                .Select(p => new AdvancedPropertySnapshot
                {
                    Adapter = p.Adapter,
                    Guid = state.FindAdapterByName(p.Adapter)?.Guid ?? string.Empty,
                    Keyword = p.Keyword,
                    Value = p.DefaultValue,
                })],
        };
    }

    private List<AdvancedProperty> Select(NetworkState state) =>
        [.. state.Advanced.Where(p => keywords.Contains(p.Keyword, StringComparer.OrdinalIgnoreCase) && p.Accepts(targetValue))];

    private static string Label(AdvancedProperty property) =>
        string.IsNullOrEmpty(property.DisplayName) ? property.Keyword : $"{property.DisplayName}（{property.Keyword}）";

    private static string Key(AdvancedPropertySnapshot item) => $"{item.Guid}|{item.Keyword}";
}

public sealed record PacerSnapshot
{
    public string Adapter { get; set; } = string.Empty;

    public string Guid { get; set; } = string.Empty;

    public bool Enabled { get; set; }
}

public sealed record QosSnapshot
{
    /// <summary>优化前是否已存在本程序同名的策略（存在则还原时不删除）。</summary>
    public bool OwnPolicyExisted { get; set; }

    public RegistrySnapshot Nla { get; set; } = new();

    public PacerSnapshot[] Pacer { get; set; } = [];
}

/// <summary>
/// 为 javaw.exe 的 TCP 出站包打上 DSCP 46（EF）。Wi-Fi 下映射到 WMM 语音队列 AC_VO。
/// </summary>
public sealed class QosDscpTweak(TweakDescriptor descriptor) : Tweak<QosSnapshot>(descriptor)
{
    public const string PolicyName = "Crisps_Minecraft_Java_DSCP46";
    public const string Executable = "javaw.exe";
    public const int Dscp = 46;

    // 基于策略的 QoS 默认只在域网络上打标记；此值让它在家庭/公用网络上同样生效。
    public const string NlaKey = @"SYSTEM\CurrentControlSet\Services\Tcpip\QoS";
    public const string NlaValue = "Do not use NLA";

    protected override JsonTypeInfo<QosSnapshot> SnapshotType => CoreJsonContext.Default.QosSnapshot;

    public static bool IsEquivalent(QosPolicy policy) =>
        policy.Dscp == Dscp && string.Equals(policy.App.Trim(), Executable, StringComparison.OrdinalIgnoreCase);

    public override async Task<TweakStatus> GetStatusAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        var policy = state.Qos.FirstOrDefault(IsEquivalent);
        var details = new List<StatusDetail>
        {
            new($"{Executable} → DSCP {Dscp} 策略", policy is null ? "未配置" : $"已配置（{policy.Name}）", policy is not null),
        };

        var pacerOff = state.Pacer.Where(p => !p.Enabled).ToList();
        foreach (var pacer in state.Pacer)
        {
            details.Add(new StatusDetail($"{pacer.Adapter} · QoS 数据包计划程序", pacer.Enabled ? "已绑定" : "未绑定（策略不会生效）", pacer.Enabled));
        }

        var nla = services.Registry.GetValue(RegHive.LocalMachine, NlaKey, NlaValue)?.Text;
        details.Add(new StatusDetail("非域网络标记（Do not use NLA）", nla == "1" ? "已开启" : "未设置"));

        if (policy is null)
        {
            return new TweakStatus(TweakState.NotOptimized, "尚未配置 DSCP 46 策略", details);
        }

        return pacerOff.Count == 0
            ? new TweakStatus(TweakState.Optimized, $"已配置：{policy.Name}", details)
            : new TweakStatus(TweakState.Partial, "策略已配置，但部分网卡未绑定 QoS 数据包计划程序", details);
    }

    protected override async Task<QosSnapshot> CaptureCoreAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        return new QosSnapshot
        {
            OwnPolicyExisted = state.Qos.Any(p => string.Equals(p.Name, PolicyName, StringComparison.OrdinalIgnoreCase)),
            Nla = RegistrySnapshot.Capture(services.Registry, RegHive.LocalMachine, NlaKey, NlaValue),
            Pacer = [.. state.Pacer.Select(p => new PacerSnapshot
            {
                Adapter = p.Adapter,
                Guid = state.FindAdapterByName(p.Adapter)?.Guid ?? string.Empty,
                Enabled = p.Enabled,
            })],
        };
    }

    protected override QosSnapshot Merge(QosSnapshot existing, QosSnapshot fresh)
    {
        var known = existing.Pacer.Select(p => p.Guid).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return existing with { Pacer = [.. existing.Pacer, .. fresh.Pacer.Where(p => !known.Contains(p.Guid))] };
    }

    public override async Task ApplyAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);

        // 策略本身必须建成，否则整项失败。
        if (!state.Qos.Any(IsEquivalent))
        {
            await services.Network.ApplyAsync([NetOp.CreateQos(PolicyName, Executable, Dscp)], cancellationToken).ConfigureAwait(false);
        }

        services.Registry.SetValue(RegHive.LocalMachine, NlaKey, NlaValue, RegValue.Str("1"));

        // 重新绑定“QoS 数据包计划程序”逐块网卡进行：某一块绑不上不影响其它网卡上的标记。
        foreach (var pacer in state.Pacer.Where(p => !p.Enabled))
        {
            if (state.FindAdapterByName(pacer.Adapter) is { } adapter)
            {
                await TrySetPacerAsync(services, scope, adapter, enabled: true, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async Task TrySetPacerAsync(TweakServices services, OperationScope scope, AdapterInfo adapter, bool enabled, CancellationToken cancellationToken)
    {
        try
        {
            await services.Network.ApplyAsync([NetOp.SetPacer(adapter, enabled)], cancellationToken).ConfigureAwait(false);
        }
        catch (PowerShellException ex)
        {
            scope.AddNote($"网卡“{adapter.Name}”的 QoS 数据包计划程序绑定未能{(enabled ? "启用" : "还原")}（{ex.Message}）。");
        }
    }

    protected override async Task RestoreCoreAsync(QosSnapshot snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        // 先校验备份再动手：类型不对的数据一个字节都不写。
        if (snapshot.Nla is { Existed: true, Value: not null } && snapshot.Nla.Value.Kind != RegKind.String)
        {
            throw new InvalidDataException($"“{Descriptor.Title}”的备份数据类型不符，已拒绝写入。");
        }

        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        if (!snapshot.OwnPolicyExisted && state.Qos.Any(p => string.Equals(p.Name, PolicyName, StringComparison.OrdinalIgnoreCase)))
        {
            await services.Network.ApplyAsync([NetOp.RemoveQos(PolicyName)], cancellationToken).ConfigureAwait(false);
        }

        snapshot.Nla.Restore(services.Registry, RegHive.LocalMachine, NlaKey, NlaValue);

        foreach (var saved in snapshot.Pacer)
        {
            var adapter = state.FindAdapter(saved.Guid, saved.Adapter);
            var current = adapter is null ? null : state.Pacer.FirstOrDefault(p => string.Equals(p.Adapter, adapter.Name, StringComparison.OrdinalIgnoreCase));
            if (adapter is not null && current is not null && current.Enabled != saved.Enabled)
            {
                await TrySetPacerAsync(services, scope, adapter, saved.Enabled, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>没有备份时的“关闭”：删除所有 javaw.exe → DSCP 46 的策略，并去掉非域网络标记项。</summary>
    public override async Task ResetToDefaultAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        var operations = state.Qos.Where(IsEquivalent).Select(p => NetOp.RemoveQos(p.Name)).ToList();
        await services.Network.ApplyAsync(operations, cancellationToken).ConfigureAwait(false);
        services.Registry.DeleteValue(RegHive.LocalMachine, NlaKey, NlaValue);
    }
}
