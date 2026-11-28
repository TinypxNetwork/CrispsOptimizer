using System.Globalization;
using System.Text;
using CrispsOptimizer.Core.Network;
using CrispsOptimizer.Core.Platform;

namespace CrispsOptimizer.Core.Simulation;

/// <summary>内存注册表。</summary>
public sealed class SimulatedRegistry : IRegistry
{
    private readonly Dictionary<string, RegValue> _values = new(StringComparer.OrdinalIgnoreCase);

    public int WriteCount { get; private set; }

    private static string Key(RegHive hive, string keyPath, string valueName) => $"{hive}\\{keyPath}\\\\{valueName}";

    public RegValue? GetValue(RegHive hive, string keyPath, string valueName) =>
        _values.GetValueOrDefault(Key(hive, keyPath, valueName));

    public void SetValue(RegHive hive, string keyPath, string valueName, RegValue value)
    {
        WriteCount++;
        _values[Key(hive, keyPath, valueName)] = value;
    }

    public void DeleteValue(RegHive hive, string keyPath, string valueName)
    {
        WriteCount++;
        _values.Remove(Key(hive, keyPath, valueName));
    }

    public bool KeyExists(RegHive hive, string keyPath) =>
        _values.Keys.Any(k => k.StartsWith($"{hive}\\{keyPath}\\", StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<string> GetSubKeyNames(RegHive hive, string keyPath)
    {
        var prefix = $"{hive}\\{keyPath}\\";
        return [.. _values.Keys
            .Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(k => k[prefix.Length..])
            .Where(rest => rest.Contains("\\\\", StringComparison.Ordinal) && !rest.StartsWith('\\'))
            .Select(rest => rest[..rest.IndexOf('\\')])
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    public string Fingerprint() =>
        string.Join("\n", _values.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => $"{p.Key}={p.Value.Kind}:{p.Value.Number}:{p.Value.Text}"));
}

/// <summary>内存网络栈：按真实 cmdlet 的语义执行 <see cref="NetOp"/>。</summary>
public sealed class SimulatedNetwork : INetworkConfigurator
{
    public List<AdapterInfo> Adapters { get; } = [];

    public Dictionary<string, (bool IPv4, bool IPv6)> Rsc { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<AdvancedProperty> Advanced { get; } = [];

    public bool GlobalRsc { get; set; } = true;

    public bool GlobalRss { get; set; } = true;

    public string AutoTuning { get; set; } = "Normal";

    public string Congestion { get; set; } = "CUBIC";

    public List<QosPolicy> Qos { get; } = [];

    public Dictionary<string, bool> Pacer { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool? LoopbackV4 { get; set; } = true;

    public bool? LoopbackV6 { get; set; } = true;

    public List<NetOp> AppliedOps { get; } = [];

    public List<string> Restarted { get; } = [];

    public int ProbeCount { get; private set; }

    /// <summary>返回非 null 时，该操作抛出此异常（模拟 cmdlet 失败）。</summary>
    public Func<NetOp, Exception?>? FailOn { get; set; }

    /// <summary>每条变更的模拟耗时。演示模式下设为几百毫秒，让进度条有东西可看；测试中保持为零。</summary>
    public TimeSpan Latency { get; set; }

    /// <summary>
    /// 驱动把 RSC 开关锁死的网卡：修改会报错（实测 Realtek Wi-Fi 7 网卡如此）。
    /// </summary>
    public HashSet<string> RscLocked { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// RSC 虽配置为开启但因故未生效的网卡及原因（如 WFPCompatibility：与网络过滤驱动不兼容）。
    /// </summary>
    public Dictionary<string, string> RscInoperative { get; } = new(StringComparer.OrdinalIgnoreCase);

    private bool _dirty = true;
    private NetworkState? _cached;

    public AdapterInfo AddAdapter(string name, bool wireless = false, bool up = true, bool rsc = true, string? guid = null, string? description = null)
    {
        var adapter = new AdapterInfo
        {
            Name = name,
            Description = description ?? $"{name} 模拟网卡",
            Guid = guid ?? $"{{{Guid.NewGuid().ToString().ToUpperInvariant()}}}",
            Status = up ? "Up" : "Disconnected",
            Medium = wireless ? 9 : 14,
            LinkSpeed = "1 Gbps",
        };
        Adapters.Add(adapter);
        Pacer[name] = true;
        if (rsc)
        {
            Rsc[name] = (true, true);
        }

        _dirty = true;
        return adapter;
    }

    public void AddProperty(string adapter, string keyword, string value, string defaultValue = "1", string[]? valid = null)
    {
        Advanced.Add(new AdvancedProperty
        {
            Adapter = adapter,
            Keyword = keyword,
            Value = value,
            DefaultValue = defaultValue,
            ValidValues = valid ?? ["0", "1"],
            DisplayName = keyword.TrimStart('*'),
            DisplayValue = value == "0" ? "关闭" : "开启",
        });
        _dirty = true;
    }

    public string PropertyValue(string adapter, string keyword) =>
        Advanced.Single(p => p.Adapter == adapter && p.Keyword == keyword).Value;

    public Task<NetworkState> GetStateAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        if (_cached is null || _dirty || forceRefresh)
        {
            ProbeCount++;
            _dirty = false;
            _cached = new NetworkState
            {
                Adapters = [.. Adapters],
                Rsc = [.. Rsc.Select(p => DescribeRsc(p.Key, p.Value.IPv4, p.Value.IPv6))],
                Advanced = [.. Advanced],
                GlobalRsc = GlobalRsc ? "Enabled" : "Disabled",
                GlobalRss = GlobalRss ? "Enabled" : "Disabled",
                Tcp = [new TcpTemplate { Name = "Internet", Congestion = Congestion, AutoTuning = AutoTuning }],
                Qos = [.. Qos],
                Pacer = [.. Pacer.Select(p => new PacerBinding { Adapter = p.Key, Enabled = p.Value })],
            };
        }

        return Task.FromResult(_cached);
    }

    public void Invalidate() => _dirty = true;

    /// <summary>按真实系统的规则推导“是否生效”：全局开关、网卡开关、兼容性三者都满足才生效。</summary>
    private AdapterRscState DescribeRsc(string adapter, bool ipv4, bool ipv6)
    {
        var reason = !GlobalRsc
            ? "NetOffloadGlobalDisabled"
            : RscInoperative.TryGetValue(adapter, out var blocked)
                ? blocked
                : !(ipv4 || ipv6) ? "NicPropertyDisabled" : "NoFailure";
        var operational = reason == "NoFailure";
        return new AdapterRscState
        {
            Adapter = adapter,
            IPv4 = ipv4,
            IPv6 = ipv6,
            IPv4Operational = operational && ipv4,
            IPv6Operational = operational && ipv6,
            FailureReason = reason,
        };
    }

    public async Task ApplyAsync(IReadOnlyList<NetOp> operations, CancellationToken cancellationToken = default)
    {
        foreach (var op in operations)
        {
            if (Latency > TimeSpan.Zero)
            {
                await Task.Delay(Latency, cancellationToken).ConfigureAwait(false);
            }

            if (FailOn?.Invoke(op) is { } failure)
            {
                _dirty = true;
                throw failure;
            }

            AppliedOps.Add(op);
            var adapter = op.Guid is null ? null : Adapters.FirstOrDefault(a => a.Guid == op.Guid);
            switch (op.Op)
            {
                case NetOp.Rsc:
                    var target = Require(adapter, op).Name;
                    if (RscLocked.Contains(target))
                    {
                        _dirty = true;
                        throw new PowerShellException($"Failed to set 'RSCIPv4' of 'RSC' configuration of adapter '{target}'");
                    }

                    Rsc[target] = (op.IPv4, op.IPv6);
                    break;
                case NetOp.Advanced:
                    var index = Advanced.FindIndex(p => p.Adapter == Require(adapter, op).Name && p.Keyword == op.Keyword);
                    if (index < 0)
                    {
                        throw new PowerShellException($"Advanced property not found: {op.Adapter} / {op.Keyword}");
                    }

                    Advanced[index] = Advanced[index] with { Value = op.Value!, DisplayValue = op.Value == "0" ? "关闭" : "开启" };
                    break;
                case NetOp.GlobalRsc:
                    GlobalRsc = op.Enabled;
                    break;
                case NetOp.GlobalRss:
                    GlobalRss = op.Enabled;
                    break;
                case NetOp.QosCreate:
                    if (Qos.Any(p => p.Name == op.Name))
                    {
                        throw new PowerShellException("策略已存在");
                    }

                    Qos.Add(new QosPolicy { Name = op.Name!, App = op.App!, Dscp = op.Dscp, Owner = "Group Policy (Machine)" });
                    break;
                case NetOp.QosRemove:
                    Qos.RemoveAll(p => p.Name == op.Name);
                    break;
                case NetOp.Pacer:
                    Pacer[Require(adapter, op).Name] = op.Enabled;
                    break;
                case NetOp.Restart:
                    Restarted.Add(Require(adapter, op).Name);
                    break;
                default:
                    throw new PowerShellException($"Unknown operation: {op.Op}");
            }
        }

        _dirty = true;
    }

    public Task SetAutoTuningLevelAsync(string level, CancellationToken cancellationToken = default)
    {
        AutoTuning = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(level.ToLowerInvariant());
        _dirty = true;
        return Task.CompletedTask;
    }

    public Task<LoopbackLargeMtu> GetLoopbackLargeMtuAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new LoopbackLargeMtu(LoopbackV4, LoopbackV6));

    public Task SetLoopbackLargeMtuAsync(bool ipv6, bool enabled, CancellationToken cancellationToken = default)
    {
        if (ipv6)
        {
            LoopbackV6 = enabled;
        }
        else
        {
            LoopbackV4 = enabled;
        }

        return Task.CompletedTask;
    }

    private static AdapterInfo Require(AdapterInfo? adapter, NetOp op) =>
        adapter ?? throw new PowerShellException($"Network adapter not found: {op.Adapter}");

    public string Fingerprint()
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"global rsc={GlobalRsc} rss={GlobalRss} autotuning={AutoTuning} congestion={Congestion} loop={LoopbackV4}/{LoopbackV6}");
        foreach (var (name, value) in Rsc.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"rsc {name}={value.IPv4}/{value.IPv6}");
        }

        foreach (var property in Advanced.OrderBy(p => p.Adapter, StringComparer.Ordinal).ThenBy(p => p.Keyword, StringComparer.Ordinal))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"adv {property.Adapter}/{property.Keyword}={property.Value}");
        }

        foreach (var policy in Qos.OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"qos {policy.Name}={policy.App}/{policy.Dscp}");
        }

        foreach (var (name, enabled) in Pacer.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"pacer {name}={enabled}");
        }

        return text.ToString();
    }
}

public sealed class SimulatedPower : IPowerApi
{
    private readonly Dictionary<(Guid Scheme, Guid Setting), (uint Ac, uint Dc)> _values = [];

    public Guid Active { get; set; } = PowerGuids.Balanced;

    public List<Guid> Schemes { get; } = [PowerGuids.Balanced];

    /// <summary>null = 系统不支持“电源模式”。</summary>
    public Guid? Overlay { get; set; } = Guid.Empty;

    public void DefineUsbSuspend(Guid scheme, uint ac = 1, uint dc = 1) =>
        _values[(scheme, PowerGuids.UsbSelectiveSuspend)] = (ac, dc);

    public Guid GetActiveScheme() => Active;

    public void SetActiveScheme(Guid scheme)
    {
        if (!Schemes.Contains(scheme))
        {
            throw new InvalidOperationException("电源方案不存在");
        }

        Active = scheme;
    }

    public IReadOnlyList<Guid> EnumerateSchemes() => Schemes;

    public uint? ReadAcValueIndex(Guid scheme, Guid subGroup, Guid setting) =>
        _values.TryGetValue((scheme, setting), out var value) ? value.Ac : null;

    public uint? ReadDcValueIndex(Guid scheme, Guid subGroup, Guid setting) =>
        _values.TryGetValue((scheme, setting), out var value) ? value.Dc : null;

    public void WriteAcValueIndex(Guid scheme, Guid subGroup, Guid setting, uint value) =>
        _values[(scheme, setting)] = (value, _values.GetValueOrDefault((scheme, setting)).Dc);

    public void WriteDcValueIndex(Guid scheme, Guid subGroup, Guid setting, uint value) =>
        _values[(scheme, setting)] = (_values.GetValueOrDefault((scheme, setting)).Ac, value);

    public Guid? GetEffectiveOverlay() => Overlay;

    public void SetActiveOverlay(Guid overlay)
    {
        if (Overlay is null)
        {
            throw new NotSupportedException();
        }

        Overlay = overlay;
    }

    public string Fingerprint() =>
        $"active={Active} overlay={Overlay} " + string.Join(",", _values.OrderBy(p => p.Key.Scheme).Select(p => $"{p.Key.Scheme}:{p.Value.Ac}/{p.Value.Dc}"));
}

public sealed class SimulatedMouse : IMouseSettings
{
    public MouseParameters Current { get; set; } = MouseParameters.WindowsDefault;

    public MouseParameters Get() => Current;

    public void Set(MouseParameters parameters) => Current = parameters;
}

public sealed class SimulatedBoot : IBootConfig
{
    public Dictionary<string, string> Entry { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["identifier"] = "{current}",
        ["nx"] = "OptIn",
    };

    /// <summary>false 模拟未提权时读不到 BCD。</summary>
    public bool Readable { get; set; } = true;

    public Task<IReadOnlyDictionary<string, string>?> GetCurrentEntryAsync(bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<string, string>?>(Readable ? new Dictionary<string, string>(Entry, StringComparer.OrdinalIgnoreCase) : null);

    public Task SetAsync(string element, bool value, CancellationToken cancellationToken = default)
    {
        Entry[element] = value ? "Yes" : "No";
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string element, CancellationToken cancellationToken = default)
    {
        if (!Entry.Remove(element))
        {
            throw new CommandFailedException("Element not found.");
        }

        return Task.CompletedTask;
    }

    public void Invalidate()
    {
    }

    public string Fingerprint() => string.Join(",", Entry.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"));
}

/// <summary>内存版 NVIDIA 驱动配置：程序 → 配置文件 → 设置。</summary>
public sealed class SimulatedGpu : IGpuProfile
{
    /// <summary>配置文件名 → 用户显式设置的呈现方式（null = 未设置）。</summary>
    public Dictionary<string, uint?> Profiles { get; } = new(StringComparer.Ordinal);

    /// <summary>预定义配置文件自带的值（用户清除设置后回到它）。</summary>
    public Dictionary<string, uint> Predefined { get; } = new(StringComparer.Ordinal);

    /// <summary>程序 → 所属配置文件。</summary>
    public Dictionary<string, string> Applications { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsAvailable { get; set; } = true;

    /// <summary>模拟“多个配置文件都匹配该程序”。</summary>
    public bool Ambiguous { get; set; }

    public GpuPresentState? GetPresentMethod(string executable)
    {
        if (!IsAvailable)
        {
            return null;
        }

        if (Ambiguous)
        {
            throw new GpuProfileException("驱动中有多个配置文件都匹配 javaw.exe");
        }

        if (!Applications.TryGetValue(executable, out var profile))
        {
            return new GpuPresentState(null, OpenGlPresentMethod.Auto, null);
        }

        var user = Profiles[profile];
        var effective = user ?? (Predefined.TryGetValue(profile, out var predefined) ? predefined : OpenGlPresentMethod.Auto);
        return new GpuPresentState(profile, effective, user);
    }

    public void SetPresentMethod(string executable, uint value, string profileNameIfCreated)
    {
        if (!Applications.TryGetValue(executable, out var profile))
        {
            profile = profileNameIfCreated;
            Profiles.TryAdd(profile, null);
            Applications[executable] = profile;
        }

        Profiles[profile] = value;
    }

    public void ClearPresentMethod(string executable)
    {
        if (Applications.TryGetValue(executable, out var profile))
        {
            Profiles[profile] = null;
        }
    }

    public void RemoveProfileIfEmpty(string profileName)
    {
        if (Profiles.TryGetValue(profileName, out var value) && value is null && !Predefined.ContainsKey(profileName))
        {
            Profiles.Remove(profileName);
            foreach (var application in Applications.Where(p => p.Value == profileName).Select(p => p.Key).ToList())
            {
                Applications.Remove(application);
            }
        }
    }

    public string Fingerprint() =>
        string.Join(",", Profiles.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"))
        + " | " + string.Join(",", Applications.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}->{p.Value}"));
}
