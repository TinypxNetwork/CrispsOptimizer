using CrispsOptimizer.Core.Network;
using CrispsOptimizer.Core.Platform;

namespace CrispsOptimizer.Core.Tweaks;

public enum TweakCategory
{
    /// <summary>显示呈现与输入。</summary>
    DisplayInput,

    /// <summary>内核调度与系统时钟。</summary>
    Kernel,

    /// <summary>网络协议栈与网卡驱动。</summary>
    Network,

    /// <summary>电源与外设供电。</summary>
    Power,
}

public enum TweakKind
{
    /// <summary>正向优化：可以开启，也可以关闭（还原）。</summary>
    Optimization,

    /// <summary>反模式修复：只有检测到负优化配置时才需要处理。</summary>
    Repair,
}

public enum TweakTier
{
    /// <summary>默认包含在“一键优化”中。</summary>
    Recommended,

    /// <summary>默认不包含，需要用户自己勾选。</summary>
    Optional,
}

/// <summary>论文表 1 中的综合评级。</summary>
public enum ImpactRating
{
    Significant,
    Moderate,
    Minor,
    Repair,
}

public enum TweakScope
{
    /// <summary>整机设置（HKLM、网卡、BCD…）。</summary>
    Machine,

    /// <summary>当前用户设置（HKCU、指针选项…）。</summary>
    User,
}

public enum TweakState
{
    /// <summary>无法判断（例如读取 BCD 需要管理员权限）。</summary>
    Unknown,

    /// <summary>这台电脑/这个系统版本不适用。</summary>
    NotApplicable,

    NotOptimized,

    /// <summary>只有一部分达到目标值（例如两块网卡里只有一块已优化）。</summary>
    Partial,

    Optimized,
}

/// <summary>状态详情里的一行：“某项设置 = 当前值”。</summary>
/// <param name="Ok">true = 已达目标，false = 未达目标，null = 仅供参考。</param>
public sealed record StatusDetail(string Label, string Value, bool? Ok = null);

public sealed record TweakStatus(TweakState State, string Summary, IReadOnlyList<StatusDetail> Details)
{
    public static TweakStatus NotApplicable(string reason) => new(TweakState.NotApplicable, reason, []);

    public static TweakStatus Unknown(string reason) => new(TweakState.Unknown, reason, []);

    /// <summary>按详情行自动归纳：全部达标 = 已优化，全部未达标 = 未优化，其余 = 部分。</summary>
    public static TweakStatus FromDetails(IReadOnlyList<StatusDetail> details, string optimized, string notOptimized, string partial)
    {
        var judged = details.Where(d => d.Ok.HasValue).ToList();
        if (judged.Count == 0 || judged.All(d => d.Ok == true))
        {
            return new TweakStatus(TweakState.Optimized, optimized, details);
        }

        return judged.All(d => d.Ok == false)
            ? new TweakStatus(TweakState.NotOptimized, notOptimized, details)
            : new TweakStatus(TweakState.Partial, partial, details);
    }
}

/// <summary>优化项的静态说明，界面直接展示这些文字。</summary>
public sealed record TweakDescriptor
{
    public required string Id { get; init; }

    public required string Title { get; init; }

    /// <summary>一句话说明。</summary>
    public required string Summary { get; init; }

    public required TweakCategory Category { get; init; }

    public TweakKind Kind { get; init; } = TweakKind.Optimization;

    public TweakTier Tier { get; init; } = TweakTier.Recommended;

    public ImpactRating Rating { get; init; } = ImpactRating.Moderate;

    /// <summary>论文给出的量化效果，例如“−3 ~ −6 ms 入站抖动”。</summary>
    public string ExpectedEffect { get; init; } = string.Empty;

    /// <summary>作用机理（一段话）。</summary>
    public required string Mechanism { get; init; }

    /// <summary>具体会改什么（逐条列出路径/命令）。</summary>
    public required IReadOnlyList<string> Changes { get; init; }

    /// <summary>对应论文的章节。</summary>
    public string Reference { get; init; } = string.Empty;

    /// <summary>需要注意的副作用或前提。</summary>
    public string? Caution { get; init; }

    public bool RequiresReboot { get; init; }

    /// <summary>应用/还原时会重启网卡，网络短暂中断。</summary>
    public bool RestartsNetwork { get; init; }

    public TweakScope Scope { get; init; } = TweakScope.Machine;

    /// <summary>仅 Windows 11 需要/可用。</summary>
    public bool Windows11Only { get; init; }
}

/// <summary>优化项访问系统所需的全部服务。</summary>
public sealed record TweakServices
{
    public required SystemInfo System { get; init; }

    public required IRegistry Registry { get; init; }

    public required INetworkConfigurator Network { get; init; }

    public required IPowerApi Power { get; init; }

    public required IMouseSettings Mouse { get; init; }

    public required IBootConfig Boot { get; init; }

    public required IGpuProfile Gpu { get; init; }
}

/// <summary>
/// 一次批量操作（一键优化 / 还原）的共享上下文。
/// 网卡类优化项都用 -NoRestart 写入，再把网卡登记到这里，整批结束后只重启一次。
/// </summary>
public sealed class OperationScope
{
    private readonly Dictionary<string, AdapterInfo> _adaptersToRestart = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _notes = [];

    public IReadOnlyCollection<AdapterInfo> AdaptersToRestart => _adaptersToRestart.Values;

    public bool RebootRequired { get; private set; }

    public void RequestAdapterRestart(AdapterInfo adapter) => _adaptersToRestart[adapter.Guid] = adapter;

    public void RequireReboot() => RebootRequired = true;

    /// <summary>
    /// 记下一条“已完成，但有一点需要说明”的备注（例如某块网卡不接受某项设置，已用别的方式达到同样效果）。
    /// 引擎会把它附在该优化项的结果说明后面。
    /// </summary>
    public void AddNote(string note) => _notes.Add(note);

    /// <summary>取走到目前为止累积的备注。</summary>
    public IReadOnlyList<string> TakeNotes()
    {
        var notes = _notes.ToArray();
        _notes.Clear();
        return notes;
    }
}
