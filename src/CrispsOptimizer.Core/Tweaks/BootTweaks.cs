using System.Text.Json.Serialization.Metadata;
using CrispsOptimizer.Core.Platform;

namespace CrispsOptimizer.Core.Tweaks;

public sealed record BcdSnapshot
{
    /// <summary>优化前该 BCD 元素的值（Yes / No）；元素不存在时为 null。</summary>
    public string? Value { get; set; }
}

/// <summary>
/// 把当前启动项的一个布尔 BCD 元素调整到期望状态，并可原样还原。
/// <para>
/// <paramref name="desired"/> 为 true：期望元素 = Yes（如 disabledynamictick）；<br/>
/// 为 false：期望元素“不为 Yes”，做法是删除该元素回到系统默认（如 useplatformclock）。
/// </para>
/// </summary>
public sealed class BcdBooleanTweak(
    TweakDescriptor descriptor,
    string element,
    bool desired,
    string optimizedText,
    string notOptimizedText) : Tweak<BcdSnapshot>(descriptor)
{
    protected override JsonTypeInfo<BcdSnapshot> SnapshotType => CoreJsonContext.Default.BcdSnapshot;

    public override async Task<TweakStatus> GetStatusAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var entry = await services.Boot.GetCurrentEntryAsync(false, cancellationToken).ConfigureAwait(false);
        if (entry is null)
        {
            return TweakStatus.Unknown("需要管理员权限才能读取启动配置（BCD）。");
        }

        entry.TryGetValue(element, out var value);
        var isYes = BcdElements.IsYes(value);
        var optimized = isYes == desired;
        var detail = new StatusDetail(element, value ?? "未设置（系统默认）", optimized);
        return new TweakStatus(
            optimized ? TweakState.Optimized : TweakState.NotOptimized,
            optimized ? optimizedText : notOptimizedText,
            [detail]);
    }

    protected override async Task<BcdSnapshot> CaptureCoreAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var entry = await ReadAsync(services, cancellationToken).ConfigureAwait(false);
        return new BcdSnapshot { Value = entry.TryGetValue(element, out var value) ? value : null };
    }

    public override async Task ApplyAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        if (desired)
        {
            await services.Boot.SetAsync(element, true, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var entry = await ReadAsync(services, cancellationToken).ConfigureAwait(false);
            if (entry.ContainsKey(element))
            {
                await services.Boot.DeleteAsync(element, cancellationToken).ConfigureAwait(false);
            }
        }

        scope.RequireReboot();
    }

    protected override async Task RestoreCoreAsync(BcdSnapshot snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        if (snapshot.Value is null)
        {
            var entry = await ReadAsync(services, cancellationToken).ConfigureAwait(false);
            if (entry.ContainsKey(element))
            {
                await services.Boot.DeleteAsync(element, cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            await services.Boot.SetAsync(element, BcdElements.IsYes(snapshot.Value), cancellationToken).ConfigureAwait(false);
        }

        scope.RequireReboot();
    }

    /// <summary>这两个元素在 Windows 默认配置中都不存在。</summary>
    protected override Task<BcdSnapshot?> GetDefaultSnapshotAsync(TweakServices services, CancellationToken cancellationToken) =>
        Task.FromResult<BcdSnapshot?>(new BcdSnapshot { Value = null });

    private static async Task<IReadOnlyDictionary<string, string>> ReadAsync(TweakServices services, CancellationToken cancellationToken) =>
        await services.Boot.GetCurrentEntryAsync(true, cancellationToken).ConfigureAwait(false)
        ?? throw new UnauthorizedAccessException("无法读取启动配置（BCD），请以管理员身份运行。");
}
