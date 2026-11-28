using System.Text.Json.Serialization.Metadata;
using CrispsOptimizer.Core.Network;
using CrispsOptimizer.Core.Platform;

namespace CrispsOptimizer.Core.Tweaks;

public sealed record AutoTuningSnapshot
{
    /// <summary>修复前的接收窗口自动调节级别（Disabled / Restricted …）。</summary>
    public string Level { get; set; } = "Normal";
}

/// <summary>
/// 反模式修复：把被“优化包”禁用/限制的接收窗口自动调节恢复为 normal。
/// 禁用后 TCP 接收窗口被锁死在 64 KB，区块大包会把同一条连接上的实体/击退包堵在后面。
/// </summary>
public sealed class AutoTuningRepair(TweakDescriptor descriptor) : Tweak<AutoTuningSnapshot>(descriptor)
{
    private const string Normal = "Normal";

    protected override JsonTypeInfo<AutoTuningSnapshot> SnapshotType => CoreJsonContext.Default.AutoTuningSnapshot;

    public override bool CanResetToDefault => false;

    public override async Task<TweakStatus> GetStatusAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        var level = state.InternetTemplate?.AutoTuning;
        if (string.IsNullOrEmpty(level))
        {
            return TweakStatus.Unknown("无法读取 TCP 接收窗口自动调节级别。");
        }

        var healthy = string.Equals(level, Normal, StringComparison.OrdinalIgnoreCase);
        return new TweakStatus(
            healthy ? TweakState.Optimized : TweakState.NotOptimized,
            healthy ? "接收窗口自动调节正常（normal）" : $"接收窗口自动调节被改为 {level.ToLowerInvariant()}",
            [new StatusDetail("autotuninglevel", level.ToLowerInvariant(), healthy)]);
    }

    protected override async Task<AutoTuningSnapshot> CaptureCoreAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        return new AutoTuningSnapshot { Level = state.InternetTemplate?.AutoTuning ?? Normal };
    }

    public override Task ApplyAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken) =>
        services.Network.SetAutoTuningLevelAsync(Normal, cancellationToken);

    protected override Task RestoreCoreAsync(AutoTuningSnapshot snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken) =>
        services.Network.SetAutoTuningLevelAsync(snapshot.Level, cancellationToken);
}

public sealed record LoopbackSnapshot
{
    public bool? IPv4Enabled { get; set; }

    public bool? IPv6Enabled { get; set; }
}

/// <summary>
/// 反模式修复（Windows 11）：系统正在使用 BBRv2 而回环大 MTU 仍开启时，
/// 127.0.0.1 上的 TCP 会停滞——Java 8（MC 1.8.9）的 Selector 唤醒管道正好走这条回环。
/// 修复方式是关闭 IPv4/IPv6 的回环大 MTU，不改动用户选择的拥塞算法。
/// </summary>
public sealed class Bbr2LoopbackRepair(TweakDescriptor descriptor) : Tweak<LoopbackSnapshot>(descriptor)
{
    protected override JsonTypeInfo<LoopbackSnapshot> SnapshotType => CoreJsonContext.Default.LoopbackSnapshot;

    public override bool CanResetToDefault => false;

    public override async Task<TweakStatus> GetStatusAsync(TweakServices services, CancellationToken cancellationToken)
    {
        if (services.System.Build < SystemInfo.Windows11_22H2Build)
        {
            return TweakStatus.NotApplicable("BBRv2 仅存在于 Windows 11 22H2 及以上版本，本系统无此风险。");
        }

        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        var congestion = state.InternetTemplate?.Congestion ?? "未知";
        if (!state.UsesBbr)
        {
            return new TweakStatus(
                TweakState.Optimized,
                $"未使用 BBRv2（当前拥塞算法：{congestion}）",
                [new StatusDetail("拥塞控制算法", congestion, true)]);
        }

        var mtu = await services.Network.GetLoopbackLargeMtuAsync(cancellationToken).ConfigureAwait(false);
        if (mtu.IPv4Enabled is null && mtu.IPv6Enabled is null)
        {
            return TweakStatus.Unknown("检测到 BBRv2，但无法读取回环大 MTU 状态。");
        }

        var details = new[]
        {
            new StatusDetail("拥塞控制算法", "BBRv2"),
            new StatusDetail("IPv4 回环大 MTU", Describe(mtu.IPv4Enabled), mtu.IPv4Enabled != true),
            new StatusDetail("IPv6 回环大 MTU", Describe(mtu.IPv6Enabled), mtu.IPv6Enabled != true),
        };
        var safe = mtu.IPv4Enabled != true && mtu.IPv6Enabled != true;
        return new TweakStatus(
            safe ? TweakState.Optimized : TweakState.NotOptimized,
            safe ? "正在使用 BBRv2，回环大 MTU 已关闭" : "正在使用 BBRv2 且回环大 MTU 开启：127.0.0.1 可能停滞",
            details);
    }

    protected override async Task<LoopbackSnapshot> CaptureCoreAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var mtu = await services.Network.GetLoopbackLargeMtuAsync(cancellationToken).ConfigureAwait(false);
        return new LoopbackSnapshot { IPv4Enabled = mtu.IPv4Enabled, IPv6Enabled = mtu.IPv6Enabled };
    }

    public override async Task ApplyAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        var mtu = await services.Network.GetLoopbackLargeMtuAsync(cancellationToken).ConfigureAwait(false);
        if (mtu.IPv4Enabled != false)
        {
            await services.Network.SetLoopbackLargeMtuAsync(ipv6: false, enabled: false, cancellationToken).ConfigureAwait(false);
        }

        if (mtu.IPv6Enabled != false)
        {
            await services.Network.SetLoopbackLargeMtuAsync(ipv6: true, enabled: false, cancellationToken).ConfigureAwait(false);
        }
    }

    protected override async Task RestoreCoreAsync(LoopbackSnapshot snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        if (snapshot.IPv4Enabled == true)
        {
            await services.Network.SetLoopbackLargeMtuAsync(ipv6: false, enabled: true, cancellationToken).ConfigureAwait(false);
        }

        if (snapshot.IPv6Enabled == true)
        {
            await services.Network.SetLoopbackLargeMtuAsync(ipv6: true, enabled: true, cancellationToken).ConfigureAwait(false);
        }
    }

    private static string Describe(bool? enabled) => enabled switch
    {
        true => "开启",
        false => "关闭",
        _ => "未知",
    };
}

public sealed record RssSnapshot
{
    public bool GlobalEnabled { get; set; }

    public AdvancedPropertySnapshot[] Adapters { get; set; } = [];
}

/// <summary>
/// 反模式修复：重新启用被关闭的接收端缩放（RSS）。
/// 关闭 RSS 会让所有入站包的协议处理挤在同一个核心上，与中断/DPC 争抢。
/// </summary>
public sealed class RssRepair(TweakDescriptor descriptor) : Tweak<RssSnapshot>(descriptor)
{
    private const string Keyword = "*RSS";
    private const string On = "1";

    protected override JsonTypeInfo<RssSnapshot> SnapshotType => CoreJsonContext.Default.RssSnapshot;

    public override bool CanResetToDefault => false;

    public override async Task<TweakStatus> GetStatusAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        var details = new List<StatusDetail>
        {
            new("全局接收端缩放", state.GlobalRssEnabled ? "已启用" : "已禁用", state.GlobalRssEnabled),
        };
        details.AddRange(Select(state).Select(p => new StatusDetail($"{p.Adapter} · {Keyword}", p.Value == On ? "已启用" : "已禁用", p.Value == On)));

        var healthy = details.All(d => d.Ok != false);
        return new TweakStatus(
            healthy ? TweakState.Optimized : TweakState.NotOptimized,
            healthy ? "接收端缩放（RSS）保持开启" : "接收端缩放（RSS）被关闭",
            details);
    }

    protected override async Task<RssSnapshot> CaptureCoreAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        return new RssSnapshot
        {
            GlobalEnabled = state.GlobalRssEnabled,
            Adapters = [.. Select(state).Select(p => new AdvancedPropertySnapshot
            {
                Adapter = p.Adapter,
                Guid = state.FindAdapterByName(p.Adapter)?.Guid ?? string.Empty,
                Keyword = p.Keyword,
                Value = p.Value,
            })],
        };
    }

    public override async Task ApplyAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        if (!state.GlobalRssEnabled)
        {
            await services.Network.ApplyAsync([NetOp.SetGlobalRss(true)], cancellationToken).ConfigureAwait(false);
        }

        foreach (var property in Select(state).Where(p => p.Value != On && p.Accepts(On)))
        {
            if (state.FindAdapterByName(property.Adapter) is { } adapter)
            {
                await SetAdapterAsync(services, scope, adapter, On, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>逐块网卡写入；写成功了才登记重启。</summary>
    private static async Task SetAdapterAsync(TweakServices services, OperationScope scope, AdapterInfo adapter, string value, CancellationToken cancellationToken)
    {
        await services.Network.ApplyAsync([NetOp.SetAdvanced(adapter, Keyword, value)], cancellationToken).ConfigureAwait(false);
        scope.RequestAdapterRestart(adapter);
    }

    protected override async Task RestoreCoreAsync(RssSnapshot snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        var state = await services.Network.GetStateAsync(false, cancellationToken).ConfigureAwait(false);
        if (state.GlobalRssEnabled != snapshot.GlobalEnabled)
        {
            await services.Network.ApplyAsync([NetOp.SetGlobalRss(snapshot.GlobalEnabled)], cancellationToken).ConfigureAwait(false);
        }

        foreach (var saved in snapshot.Adapters)
        {
            var adapter = state.FindAdapter(saved.Guid, saved.Adapter);
            var current = adapter is null
                ? null
                : Select(state).FirstOrDefault(p => string.Equals(p.Adapter, adapter.Name, StringComparison.OrdinalIgnoreCase));
            if (adapter is null || current is null || current.Value == saved.Value || !current.Accepts(saved.Value))
            {
                continue;
            }

            await SetAdapterAsync(services, scope, adapter, saved.Value, cancellationToken).ConfigureAwait(false);
        }
    }

    private static IEnumerable<AdvancedProperty> Select(NetworkState state) =>
        state.Advanced.Where(p => string.Equals(p.Keyword, Keyword, StringComparison.OrdinalIgnoreCase));
}
