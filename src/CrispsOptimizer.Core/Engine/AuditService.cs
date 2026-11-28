using System.Globalization;
using System.Text;
using CrispsOptimizer.Core.Network;
using CrispsOptimizer.Core.Platform;
using CrispsOptimizer.Core.Tweaks;

namespace CrispsOptimizer.Core.Engine;

public enum AuditVerdict
{
    /// <summary>已处于推荐状态。</summary>
    Good,

    /// <summary>仅供参考，无好坏之分。</summary>
    Info,

    /// <summary>Windows 默认状态，可以通过优化改善。</summary>
    Improvable,

    /// <summary>安慰剂：改了也不起作用。</summary>
    Placebo,

    /// <summary>负优化：正在拖慢游戏。</summary>
    Harmful,

    /// <summary>无法检测。</summary>
    Unknown,
}

public sealed record AuditItem(string Name, string Value, AuditVerdict Verdict, string? Note = null);

public sealed record AuditSection(string Title, IReadOnlyList<AuditItem> Items);

public sealed record AuditReport(DateTime Time, string SystemDescription, IReadOnlyList<AuditSection> Sections)
{
    public int Count(AuditVerdict verdict) => Sections.Sum(s => s.Items.Count(i => i.Verdict == verdict));

    /// <summary>纯文本报告，用于复制或保存。</summary>
    public string ToText()
    {
        var text = new StringBuilder();
        text.AppendLine("Crisps 香酥优化器 · 环境体检报告");
        text.AppendLine(CultureInfo.InvariantCulture, $"时间：{Time:yyyy-MM-dd HH:mm:ss}");
        text.AppendLine(CultureInfo.InvariantCulture, $"系统：{SystemDescription}");
        text.AppendLine("图例：[√] 推荐状态  [!] 可优化  [×] 负优化  [~] 安慰剂  [?] 无法检测  [ ] 仅供参考");

        foreach (var section in Sections)
        {
            text.AppendLine();
            text.AppendLine(CultureInfo.InvariantCulture, $"【{section.Title}】");
            foreach (var item in section.Items)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  [{Mark(item.Verdict)}] {item.Name}：{item.Value}");
                if (!string.IsNullOrEmpty(item.Note))
                {
                    text.AppendLine(CultureInfo.InvariantCulture, $"        {item.Note}");
                }
            }
        }

        return text.ToString();
    }

    private static char Mark(AuditVerdict verdict) => verdict switch
    {
        AuditVerdict.Good => '√',
        AuditVerdict.Improvable => '!',
        AuditVerdict.Harmful => '×',
        AuditVerdict.Placebo => '~',
        AuditVerdict.Unknown => '?',
        _ => ' ',
    };
}

/// <summary>
/// 只读的环境体检：把各优化项的现状、系统基线，以及论文判定为“安慰剂”的常见配置汇总成一份报告。
/// 不修改任何系统设置。
/// </summary>
public sealed class AuditService(OptimizerEngine engine)
{
    private const string TcpipParameters = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters";

    public async Task<AuditReport> RunAsync(IReadOnlyDictionary<string, TweakStatus> statuses, CancellationToken cancellationToken = default)
    {
        var services = engine.Services;
        NetworkState? network = null;
        try
        {
            network = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is PowerShellException or CommandFailedException)
        {
            // 网络探测失败时仍然给出其余部分。
        }

        var sections = new List<AuditSection>
        {
            new("系统基线", BuildBaseline(services.System, network)),
            new("显示与输入", BuildFromTweaks(TweakCategory.DisplayInput, statuses)),
            new("内核调度与时钟", [.. BuildTimerItems(), .. BuildFromTweaks(TweakCategory.Kernel, statuses)]),
            new("网络协议栈与网卡", [.. BuildNetworkItems(network), .. BuildFromTweaks(TweakCategory.Network, statuses)]),
            new("电源", BuildFromTweaks(TweakCategory.Power, statuses)),
            new("安慰剂配置检测", BuildPlaceboItems(services.Registry)),
        };

        return new AuditReport(DateTime.Now, services.System.OsDescription, [.. sections.Where(s => s.Items.Count > 0)]);
    }

    private static List<AuditItem> BuildBaseline(SystemInfo system, NetworkState? network)
    {
        var items = new List<AuditItem>
        {
            new("操作系统", system.OsDescription, AuditVerdict.Info),
            new(
                "处理器",
                $"{system.CpuName}（{system.PhysicalCores} 核 {system.LogicalProcessors} 线程）",
                AuditVerdict.Info,
                system.IsHybridCpu ? "大小核混合架构：建议启用“高性能电源策略”，防止游戏网络线程被调度到能效核。" : null),
            new("运行权限", system.IsElevated ? "管理员" : "标准用户（只读模式）", AuditVerdict.Info),
        };

        foreach (var gpu in system.Gpus)
        {
            items.Add(new AuditItem("显卡", gpu.Name, AuditVerdict.Info));
        }

        if (network is not null)
        {
            if (network.Vbs is { } vbs)
            {
                var running = vbs.Status == 2;
                items.Add(new AuditItem(
                    "基于虚拟化的安全性（VBS）",
                    vbs.Status switch { 0 => "未启用", 1 => "已启用但未运行", 2 => "正在运行", _ => $"未知（{vbs.Status}）" },
                    AuditVerdict.Info,
                    running ? "会带来约 1～2.5 ms 的中断虚拟化开销。论文结论：保留 VBS 仍可获得 93% 以上的优化收益，本程序不会关闭它。" : null));
                items.Add(new AuditItem("内存完整性（HVCI）", vbs.Hvci ? "正在运行" : "未运行", AuditVerdict.Info));
            }
        }

        if (system.HasBattery)
        {
            items.Add(new AuditItem("供电方式", SystemInfo.IsOnAcPower() ? "已接通电源" : "正在使用电池", AuditVerdict.Info));
        }

        return items;
    }

    private static List<AuditItem> BuildTimerItems()
    {
        var items = new List<AuditItem>();
        if (TimerResolution.Query() is { } timer)
        {
            items.Add(new AuditItem(
                "系统时钟分辨率",
                string.Create(CultureInfo.InvariantCulture, $"当前 {timer.CurrentMs:0.###} ms（可达 {timer.FinestMs:0.###} ms，默认 {timer.CoarsestMs:0.###} ms）"),
                AuditVerdict.Info,
                "游戏运行时通常会请求 1 ms；数值越小，50 ms 游戏刻的唤醒越准。"));
        }

        return items;
    }

    private static List<AuditItem> BuildNetworkItems(NetworkState? network)
    {
        var items = new List<AuditItem>();
        if (network is null)
        {
            items.Add(new AuditItem("网络状态", "探测失败", AuditVerdict.Unknown));
            return items;
        }

        if (network.Adapters.Length == 0)
        {
            items.Add(new AuditItem("物理网卡", "未发现已启用的物理网卡", AuditVerdict.Unknown));
        }

        foreach (var adapter in network.Adapters)
        {
            var link = adapter.IsUp
                ? (string.IsNullOrEmpty(adapter.LinkSpeed) ? "已连接" : $"已连接，{adapter.LinkSpeed}")
                : "未连接";
            items.Add(new AuditItem($"{(adapter.IsWireless ? "无线网卡" : "有线网卡")}：{adapter.Name}", $"{adapter.Description} · {link}", AuditVerdict.Info));
        }

        return items;
    }

    private List<AuditItem> BuildFromTweaks(TweakCategory category, IReadOnlyDictionary<string, TweakStatus> statuses)
    {
        var items = new List<AuditItem>();
        foreach (var tweak in engine.Tweaks.Where(t => t.Descriptor.Category == category))
        {
            var descriptor = tweak.Descriptor;
            if (!statuses.TryGetValue(descriptor.Id, out var status))
            {
                continue;
            }

            // 未达目标时怎么定性：修复项 = 负优化；推荐项 = 可优化；
            // 可选项只是“没有开启”，属于个人取舍，按参考信息列出，不催促用户。
            var shortfall = descriptor.Kind == TweakKind.Repair
                ? AuditVerdict.Harmful
                : descriptor.Tier == TweakTier.Optional ? AuditVerdict.Info : AuditVerdict.Improvable;

            var judged = status.Details.Where(d => d.Ok.HasValue).ToList();
            if (judged.Count == 0)
            {
                // 不适用 / 无法检测 / 没有可判定的明细：整项给一行。
                items.Add(new AuditItem(descriptor.Title, status.Summary, ToVerdict(status.State, shortfall), descriptor.Reference));
                continue;
            }

            foreach (var detail in status.Details)
            {
                var verdict = detail.Ok switch
                {
                    true => AuditVerdict.Good,
                    false => shortfall,
                    _ => AuditVerdict.Info,
                };
                items.Add(new AuditItem(detail.Label, detail.Value, verdict, $"{descriptor.Title} · {descriptor.Reference}"));
            }
        }

        return items;
    }

    private static AuditVerdict ToVerdict(TweakState state, AuditVerdict shortfall) => state switch
    {
        TweakState.Optimized => AuditVerdict.Good,
        TweakState.NotOptimized or TweakState.Partial => shortfall,
        TweakState.NotApplicable => AuditVerdict.Info,
        _ => AuditVerdict.Unknown,
    };

    /// <summary>
    /// 论文表 1 第 10～14 项：这些配置在各类“优化包”里极为常见，但对 MC Java 版没有作用。
    /// 这里只负责指出它们的存在，不做任何修改——它们无害，也无益。
    /// </summary>
    private static List<AuditItem> BuildPlaceboItems(IRegistry registry)
    {
        var items = new List<AuditItem>();

        // 接口级 TCPNoDelay / TcpAckFrequency / TcpDelAckTicks
        var interfaces = registry.GetSubKeyNames(RegHive.LocalMachine, TcpipParameters + @"\Interfaces");
        var noDelay = 0;
        var ackFrequency = 0;
        foreach (var name in interfaces)
        {
            var key = $@"{TcpipParameters}\Interfaces\{name}";
            if (registry.GetValue(RegHive.LocalMachine, key, "TCPNoDelay") is not null)
            {
                noDelay++;
            }

            if (registry.GetValue(RegHive.LocalMachine, key, "TcpAckFrequency") is not null
                || registry.GetValue(RegHive.LocalMachine, key, "TcpDelAckTicks") is not null)
            {
                ackFrequency++;
            }
        }

        if (registry.GetValue(RegHive.LocalMachine, @"SOFTWARE\Microsoft\MSMQ\Parameters", "TCPNoDelay") is not null)
        {
            noDelay++;
        }

        items.Add(noDelay > 0
            ? new AuditItem("注册表 TCPNoDelay", $"检测到 {noDelay} 处", AuditVerdict.Placebo, "Minecraft 的网络层已在套接字上硬编码开启 TCP_NODELAY，注册表里的这一项是冗余的。")
            : new AuditItem("注册表 TCPNoDelay", "未设置", AuditVerdict.Good, "无需设置：Minecraft 自己已经禁用了 Nagle 算法。"));

        items.Add(ackFrequency > 0
            ? new AuditItem("TcpAckFrequency / TcpDelAckTicks", $"检测到 {ackFrequency} 个接口", AuditVerdict.Placebo, "游戏每 50 ms 就有出站包捎带确认，延迟确认超时也早已缩短到 40 ms，此项影响不足 0.5 ms。")
            : new AuditItem("TcpAckFrequency / TcpDelAckTicks", "未设置", AuditVerdict.Good));

        var fastSend = registry.GetValue(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\AFD\Parameters", "FastSendDatagramThreshold");
        items.Add(fastSend is not null
            ? new AuditItem("AFD FastSendDatagramThreshold", fastSend.ToDisplayString(), AuditVerdict.Placebo, "只作用于 UDP 数据报；Minecraft Java 版联机是纯 TCP，完全不经过这条路径。")
            : new AuditItem("AFD FastSendDatagramThreshold", "未设置", AuditVerdict.Good));

        var legacy = new List<string>();
        foreach (var name in new[] { "DefaultTTL", "MaxUserPort", "TcpTimedWaitDelay" })
        {
            if (registry.GetValue(RegHive.LocalMachine, TcpipParameters, name) is { } value)
            {
                legacy.Add($"{name}={value.ToDisplayString()}");
            }
        }

        items.Add(legacy.Count > 0
            ? new AuditItem("DefaultTTL / MaxUserPort 等", string.Join("，", legacy), AuditVerdict.Placebo, "只改变 IP 跳数上限和临时端口池大小；一条持久的游戏连接既不消耗端口池，也不因 TTL 变快。")
            : new AuditItem("DefaultTTL / MaxUserPort 等", "未设置", AuditVerdict.Good));

        return items;
    }
}
