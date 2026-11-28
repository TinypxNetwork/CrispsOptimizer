namespace CrispsOptimizer.Core.Network;

/// <summary>一块物理网卡（已启用，状态为 Up 或 Disconnected）。</summary>
public sealed record AdapterInfo
{
    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    /// <summary>InterfaceGuid，形如 {XXXXXXXX-…}。改名后依然不变，备份里用它定位网卡。</summary>
    public string Guid { get; set; } = string.Empty;

    /// <summary>Up / Disconnected。</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>NdisPhysicalMedium：9 = 原生 802.11（Wi-Fi），14 = 802.3（以太网）。</summary>
    public int Medium { get; set; }

    public string LinkSpeed { get; set; } = string.Empty;

    public bool IsUp => string.Equals(Status, "Up", StringComparison.OrdinalIgnoreCase);

    public bool IsWireless => Medium is 1 or 8 or 9;

    public string KindLabel => IsWireless ? "Wi-Fi" : "以太网";
}

public sealed record AdapterRscState
{
    public string Adapter { get; set; } = string.Empty;

    /// <summary>网卡上配置的开关（Enable/Disable-NetAdapterRsc 修改的就是它）。</summary>
    public bool IPv4 { get; set; }

    public bool IPv6 { get; set; }

    /// <summary>
    /// RSC 此刻是否真的在工作。配置为开启并不等于生效：全局开关关闭、网卡不支持、
    /// 或存在不兼容的网络过滤驱动时，系统会自动让它停用。
    /// </summary>
    public bool IPv4Operational { get; set; }

    public bool IPv6Operational { get; set; }

    /// <summary>未生效的原因：NoFailure / NicPropertyDisabled / WFPCompatibility / NDISCompatibility / ForwardingEnabled / NetOffloadGlobalDisabled / Capability / Unknown。</summary>
    public string FailureReason { get; set; } = string.Empty;

    public bool IsConfigured => IPv4 || IPv6;

    public bool IsOperational => IPv4Operational || IPv6Operational;

    /// <summary>给人看的生效状态。</summary>
    public string DescribeOperationalState()
    {
        if (IsOperational)
        {
            return "正在生效";
        }

        return FailureReason switch
        {
            "NicPropertyDisabled" => "已在网卡上禁用",
            "NetOffloadGlobalDisabled" => "已由全局开关禁用",
            "Capability" => "网卡不支持，未生效",
            "WFPCompatibility" => "未生效（与防火墙 / 网络过滤驱动不兼容）",
            "NDISCompatibility" => "未生效（与 NDIS 过滤驱动不兼容）",
            "ForwardingEnabled" => "未生效（已开启 IP 转发）",
            _ => IsConfigured ? "已配置为开启，当前未生效" : "已禁用",
        };
    }
}

/// <summary>网卡驱动“高级”页里的一项属性。</summary>
public sealed record AdvancedProperty
{
    public string Adapter { get; set; } = string.Empty;

    /// <summary>驱动注册表关键字，如 *InterruptModeration。</summary>
    public string Keyword { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;

    public string DefaultValue { get; set; } = string.Empty;

    public string[] ValidValues { get; set; } = [];

    public string DisplayName { get; set; } = string.Empty;

    public string DisplayValue { get; set; } = string.Empty;

    /// <summary>驱动没有声明取值范围时不做限制。</summary>
    public bool Accepts(string value) => ValidValues.Length == 0 || ValidValues.Contains(value, StringComparer.Ordinal);
}

public sealed record TcpTemplate
{
    public string Name { get; set; } = string.Empty;

    /// <summary>CUBIC / CTCP / NewReno / BBR2 …</summary>
    public string Congestion { get; set; } = string.Empty;

    /// <summary>Normal / Disabled / Restricted / HighlyRestricted / Experimental。</summary>
    public string AutoTuning { get; set; } = string.Empty;
}

public sealed record QosPolicy
{
    public string Name { get; set; } = string.Empty;

    public string App { get; set; } = string.Empty;

    /// <summary>未设置时为 -1。</summary>
    public int Dscp { get; set; } = -1;

    public string Owner { get; set; } = string.Empty;
}

public sealed record PacerBinding
{
    public string Adapter { get; set; } = string.Empty;

    public bool Enabled { get; set; }
}

public sealed record VbsInfo
{
    /// <summary>0 = 未启用，1 = 已启用但未运行，2 = 正在运行。</summary>
    public int Status { get; set; }

    /// <summary>内存完整性（HVCI）是否正在运行。</summary>
    public bool Hvci { get; set; }
}

/// <summary>
/// 一次 PowerShell 探测取回的完整快照：网络栈 + VBS 状态。
/// </summary>
public sealed record NetworkState
{
    public AdapterInfo[] Adapters { get; set; } = [];

    public AdapterRscState[] Rsc { get; set; } = [];

    public AdvancedProperty[] Advanced { get; set; } = [];

    /// <summary>Enabled / Disabled。</summary>
    public string GlobalRsc { get; set; } = string.Empty;

    public string GlobalRss { get; set; } = string.Empty;

    public TcpTemplate[] Tcp { get; set; } = [];

    public QosPolicy[] Qos { get; set; } = [];

    public PacerBinding[] Pacer { get; set; } = [];

    public VbsInfo? Vbs { get; set; }

    public bool GlobalRscEnabled => !string.Equals(GlobalRsc, "Disabled", StringComparison.OrdinalIgnoreCase);

    public bool GlobalRssEnabled => !string.Equals(GlobalRss, "Disabled", StringComparison.OrdinalIgnoreCase);

    /// <summary>按 InterfaceGuid 查找（网卡改名后仍然有效），找不到时退回按名称查找。</summary>
    public AdapterInfo? FindAdapter(string guid, string? fallbackName = null) =>
        (string.IsNullOrEmpty(guid)
            ? null
            : Adapters.FirstOrDefault(a => string.Equals(a.Guid, guid, StringComparison.OrdinalIgnoreCase)))
        ?? (fallbackName is null ? null : FindAdapterByName(fallbackName));

    public AdapterInfo? FindAdapterByName(string name) =>
        Adapters.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>“Internet”模板是普通联网连接实际使用的 TCP 参数集。</summary>
    public TcpTemplate? InternetTemplate =>
        Tcp.FirstOrDefault(t => string.Equals(t.Name, "Internet", StringComparison.OrdinalIgnoreCase))
        ?? Tcp.FirstOrDefault();

    public bool UsesBbr => Tcp.Any(t => t.Congestion.Contains("BBR", StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// 一条网络配置变更。用扁平结构是为了能原样序列化成 JSON 交给 PowerShell 脚本逐条执行。
/// </summary>
public sealed record NetOp
{
    public const string Rsc = "rsc";
    public const string Advanced = "adv";
    public const string GlobalRsc = "globalRsc";
    public const string GlobalRss = "globalRss";
    public const string QosCreate = "qosCreate";
    public const string QosRemove = "qosRemove";
    public const string Pacer = "pacer";
    public const string Restart = "restart";

    public string Op { get; set; } = string.Empty;

    public string? Adapter { get; set; }

    public string? Guid { get; set; }

    public string? Keyword { get; set; }

    public string? Value { get; set; }

    public bool IPv4 { get; set; }

    public bool IPv6 { get; set; }

    public bool Enabled { get; set; }

    public string? Name { get; set; }

    public string? App { get; set; }

    public int Dscp { get; set; }

    public static NetOp SetRsc(AdapterInfo adapter, bool ipv4, bool ipv6) =>
        new() { Op = Rsc, Adapter = adapter.Name, Guid = adapter.Guid, IPv4 = ipv4, IPv6 = ipv6 };

    public static NetOp SetAdvanced(AdapterInfo adapter, string keyword, string value) =>
        new() { Op = Advanced, Adapter = adapter.Name, Guid = adapter.Guid, Keyword = keyword, Value = value };

    public static NetOp SetGlobalRsc(bool enabled) => new() { Op = GlobalRsc, Enabled = enabled };

    public static NetOp SetGlobalRss(bool enabled) => new() { Op = GlobalRss, Enabled = enabled };

    public static NetOp CreateQos(string name, string app, int dscp) =>
        new() { Op = QosCreate, Name = name, App = app, Dscp = dscp };

    public static NetOp RemoveQos(string name) => new() { Op = QosRemove, Name = name };

    public static NetOp SetPacer(AdapterInfo adapter, bool enabled) =>
        new() { Op = Pacer, Adapter = adapter.Name, Guid = adapter.Guid, Enabled = enabled };

    public static NetOp RestartAdapter(AdapterInfo adapter) =>
        new() { Op = Restart, Adapter = adapter.Name, Guid = adapter.Guid };
}

public sealed record NetOpBatch
{
    public NetOp[] Ops { get; set; } = [];
}

/// <summary>回环接口的大 MTU 开关（Windows 11 上与 BBRv2 组合会导致 127.0.0.1 停滞）。</summary>
public sealed record LoopbackLargeMtu(bool? IPv4Enabled, bool? IPv6Enabled);
