using System.Text.Json.Serialization.Metadata;
using CrispsOptimizer.Core.Platform;

namespace CrispsOptimizer.Core.Tweaks;

public sealed record PowerPlanSnapshot
{
    public Guid ActiveScheme { get; set; }

    /// <summary>采集时生效的“电源模式”；系统不支持时为 null。</summary>
    public Guid? Overlay { get; set; }

    /// <summary>采集时是否接通交流电。“电源模式”按供电方式分别保存，还原时需要在同一种供电方式下进行。</summary>
    public bool OnAcPower { get; set; }
}

/// <summary>
/// 高性能电源策略。
/// <list type="bullet">
/// <item>系统暴露了“高性能/卓越性能”电源方案：切换到该方案；</item>
/// <item>否则（现代待机设备通常只有“平衡”）：把“电源模式”设为“最佳性能”。</item>
/// </list>
/// </summary>
public sealed class PowerPlanTweak(TweakDescriptor descriptor, Func<bool> isOnAcPower) : Tweak<PowerPlanSnapshot>(descriptor)
{
    protected override JsonTypeInfo<PowerPlanSnapshot> SnapshotType => CoreJsonContext.Default.PowerPlanSnapshot;

    private static bool IsHighPerformance(Guid scheme) =>
        scheme == PowerGuids.HighPerformance || scheme == PowerGuids.UltimatePerformance;

    public override Task<TweakStatus> GetStatusAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var power = services.Power;
        var active = power.GetActiveScheme();
        var overlay = power.GetEffectiveOverlay();
        var details = new List<StatusDetail>
        {
            new("电源方案", DescribeScheme(active), IsHighPerformance(active) ? true : null),
        };
        if (overlay is { } current)
        {
            details.Add(new StatusDetail("电源模式", DescribeOverlay(current), current == PowerGuids.OverlayBestPerformance ? true : null));
        }

        if (IsHighPerformance(active))
        {
            return Task.FromResult(new TweakStatus(TweakState.Optimized, $"当前电源方案：{DescribeScheme(active)}", details));
        }

        if (overlay == PowerGuids.OverlayBestPerformance)
        {
            return Task.FromResult(new TweakStatus(TweakState.Optimized, "电源模式：最佳性能", details));
        }

        var hasScheme = power.EnumerateSchemes().Any(IsHighPerformance);
        if (!hasScheme && overlay is null)
        {
            return Task.FromResult(TweakStatus.NotApplicable("此系统既没有高性能电源方案，也不支持“电源模式”设置。"));
        }

        if (!hasScheme && !isOnAcPower())
        {
            return Task.FromResult(TweakStatus.NotApplicable("正在使用电池供电。“电源模式”按供电方式分别保存，请接通电源后再启用。"));
        }

        return Task.FromResult(new TweakStatus(TweakState.NotOptimized, $"当前：{DescribeScheme(active)}", details));
    }

    protected override Task<PowerPlanSnapshot> CaptureCoreAsync(TweakServices services, CancellationToken cancellationToken) =>
        Task.FromResult(new PowerPlanSnapshot
        {
            ActiveScheme = services.Power.GetActiveScheme(),
            Overlay = services.Power.GetEffectiveOverlay(),
            OnAcPower = isOnAcPower(),
        });

    public override Task ApplyAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        var power = services.Power;
        var schemes = power.EnumerateSchemes();
        if (schemes.Contains(PowerGuids.HighPerformance))
        {
            power.SetActiveScheme(PowerGuids.HighPerformance);
        }
        else if (schemes.Contains(PowerGuids.UltimatePerformance))
        {
            power.SetActiveScheme(PowerGuids.UltimatePerformance);
        }
        else
        {
            if (!isOnAcPower())
            {
                throw new InvalidOperationException("正在使用电池供电，请接通电源后再启用最佳性能电源模式。");
            }

            power.SetActiveOverlay(PowerGuids.OverlayBestPerformance);
        }

        return Task.CompletedTask;
    }

    protected override Task RestoreCoreAsync(PowerPlanSnapshot snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        var power = services.Power;
        if (snapshot.Overlay is { } overlay && power.GetEffectiveOverlay() is { } current && current != overlay)
        {
            if (snapshot.OnAcPower != isOnAcPower())
            {
                throw new InvalidOperationException(snapshot.OnAcPower
                    ? "电源模式是在接通电源时修改的，请接通电源后再还原。"
                    : "电源模式是在使用电池时修改的，请拔掉电源后再还原。");
            }

            power.SetActiveOverlay(overlay);
        }

        // 原方案已被删除时保持现状，不报错。
        if (power.GetActiveScheme() != snapshot.ActiveScheme && power.EnumerateSchemes().Contains(snapshot.ActiveScheme))
        {
            power.SetActiveScheme(snapshot.ActiveScheme);
        }

        return Task.CompletedTask;
    }

    protected override Task<PowerPlanSnapshot?> GetDefaultSnapshotAsync(TweakServices services, CancellationToken cancellationToken) =>
        Task.FromResult<PowerPlanSnapshot?>(new PowerPlanSnapshot
        {
            ActiveScheme = PowerGuids.Balanced,
            Overlay = services.Power.GetEffectiveOverlay() is null ? null : Guid.Empty,
            OnAcPower = isOnAcPower(),
        });

    private static string DescribeScheme(Guid scheme)
    {
        if (scheme == PowerGuids.Balanced)
        {
            return "平衡";
        }

        if (scheme == PowerGuids.HighPerformance)
        {
            return "高性能";
        }

        return scheme == PowerGuids.UltimatePerformance ? "卓越性能" : $"自定义方案 {scheme}";
    }

    private static string DescribeOverlay(Guid overlay)
    {
        if (overlay == Guid.Empty)
        {
            return "平衡（推荐）";
        }

        return overlay == PowerGuids.OverlayBestPerformance ? "最佳性能" : "其它模式（偏节能）";
    }
}

public sealed record UsbSuspendSnapshot
{
    public Guid Scheme { get; set; }

    public uint Ac { get; set; }

    public uint Dc { get; set; }
}

/// <summary>关闭当前电源方案的“USB 选择性暂停”（交流与电池两种供电方式）。</summary>
public sealed class UsbSuspendTweak(TweakDescriptor descriptor) : Tweak<UsbSuspendSnapshot>(descriptor)
{
    private const uint Disabled = 0;
    private const uint Enabled = 1;

    protected override JsonTypeInfo<UsbSuspendSnapshot> SnapshotType => CoreJsonContext.Default.UsbSuspendSnapshot;

    public override Task<TweakStatus> GetStatusAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var scheme = services.Power.GetActiveScheme();
        var ac = services.Power.ReadAcValueIndex(scheme, PowerGuids.UsbSubGroup, PowerGuids.UsbSelectiveSuspend);
        var dc = services.Power.ReadDcValueIndex(scheme, PowerGuids.UsbSubGroup, PowerGuids.UsbSelectiveSuspend);
        if (ac is null || dc is null)
        {
            return Task.FromResult(TweakStatus.NotApplicable("当前电源方案没有“USB 选择性暂停”设置。"));
        }

        var details = new[]
        {
            new StatusDetail("接通电源时", Describe(ac.Value), ac == Disabled),
            new StatusDetail("使用电池时", Describe(dc.Value), dc == Disabled),
        };
        return Task.FromResult(TweakStatus.FromDetails(details, "USB 选择性暂停已关闭", "USB 选择性暂停已启用（Windows 默认）", "仅一种供电方式下已关闭"));
    }

    protected override Task<UsbSuspendSnapshot> CaptureCoreAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var scheme = services.Power.GetActiveScheme();
        return Task.FromResult(new UsbSuspendSnapshot
        {
            Scheme = scheme,
            Ac = services.Power.ReadAcValueIndex(scheme, PowerGuids.UsbSubGroup, PowerGuids.UsbSelectiveSuspend) ?? Enabled,
            Dc = services.Power.ReadDcValueIndex(scheme, PowerGuids.UsbSubGroup, PowerGuids.UsbSelectiveSuspend) ?? Enabled,
        });
    }

    public override Task ApplyAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        Write(services.Power, services.Power.GetActiveScheme(), Disabled, Disabled);
        return Task.CompletedTask;
    }

    protected override Task RestoreCoreAsync(UsbSuspendSnapshot snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        // 原方案已被删除时无事可做。
        if (services.Power.EnumerateSchemes().Contains(snapshot.Scheme))
        {
            Write(services.Power, snapshot.Scheme, Math.Min(snapshot.Ac, Enabled), Math.Min(snapshot.Dc, Enabled));
        }

        return Task.CompletedTask;
    }

    protected override Task<UsbSuspendSnapshot?> GetDefaultSnapshotAsync(TweakServices services, CancellationToken cancellationToken) =>
        Task.FromResult<UsbSuspendSnapshot?>(new UsbSuspendSnapshot { Scheme = services.Power.GetActiveScheme(), Ac = Enabled, Dc = Enabled });

    private static void Write(IPowerApi power, Guid scheme, uint ac, uint dc)
    {
        power.WriteAcValueIndex(scheme, PowerGuids.UsbSubGroup, PowerGuids.UsbSelectiveSuspend, ac);
        power.WriteDcValueIndex(scheme, PowerGuids.UsbSubGroup, PowerGuids.UsbSelectiveSuspend, dc);

        // 对正在使用的方案，重新激活一次才会立即生效。
        if (power.GetActiveScheme() == scheme)
        {
            power.SetActiveScheme(scheme);
        }
    }

    private static string Describe(uint value) => value == Disabled ? "已关闭" : "已启用";
}
