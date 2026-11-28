using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace CrispsOptimizer.Core.Tweaks;

/// <summary>
/// 一个可逆的系统配置项。
/// <para>
/// 约定：<see cref="CaptureAsync"/> 在第一次应用之前调用，取回的快照就是“原来的配置”，
/// 由引擎持久化；<see cref="RestoreAsync"/> 用同一份快照把系统改回去。
/// 优化项自身不保存任何状态。
/// </para>
/// </summary>
public interface ITweak
{
    TweakDescriptor Descriptor { get; }

    /// <summary>读取系统现状并判断是否已处于优化后的目标状态。不做任何修改。</summary>
    Task<TweakStatus> GetStatusAsync(TweakServices services, CancellationToken cancellationToken);

    /// <summary>采集将被本项修改的全部设置的当前值。</summary>
    Task<JsonElement> CaptureAsync(TweakServices services, CancellationToken cancellationToken);

    /// <summary>
    /// 已有原始快照、又再次应用时调用：把 <paramref name="fresh"/> 中新出现的对象
    /// （例如后来才插上的网卡）补进 <paramref name="existing"/>，已有条目保持不变。
    /// </summary>
    JsonElement MergeSnapshots(JsonElement existing, JsonElement fresh);

    Task ApplyAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken);

    Task RestoreAsync(JsonElement snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken);

    /// <summary>没有备份时，是否支持直接改回 Windows 默认值。</summary>
    bool CanResetToDefault { get; }

    Task ResetToDefaultAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken);
}

public abstract class Tweak<TSnapshot>(TweakDescriptor descriptor) : ITweak
    where TSnapshot : class
{
    public TweakDescriptor Descriptor { get; } = descriptor;

    protected abstract JsonTypeInfo<TSnapshot> SnapshotType { get; }

    public abstract Task<TweakStatus> GetStatusAsync(TweakServices services, CancellationToken cancellationToken);

    public abstract Task ApplyAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken);

    protected abstract Task<TSnapshot> CaptureCoreAsync(TweakServices services, CancellationToken cancellationToken);

    protected abstract Task RestoreCoreAsync(TSnapshot snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken);

    /// <summary>默认不合并：保留最早的那份快照。</summary>
    protected virtual TSnapshot Merge(TSnapshot existing, TSnapshot fresh) => existing;

    /// <summary>返回代表“Windows 默认配置”的快照；不支持时返回 null。</summary>
    protected virtual Task<TSnapshot?> GetDefaultSnapshotAsync(TweakServices services, CancellationToken cancellationToken) =>
        Task.FromResult<TSnapshot?>(null);

    public virtual bool CanResetToDefault => true;

    public async Task<JsonElement> CaptureAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var snapshot = await CaptureCoreAsync(services, cancellationToken).ConfigureAwait(false);
        return JsonSerializer.SerializeToElement(snapshot, SnapshotType);
    }

    public JsonElement MergeSnapshots(JsonElement existing, JsonElement fresh)
    {
        var merged = Merge(Deserialize(existing), Deserialize(fresh));
        return JsonSerializer.SerializeToElement(merged, SnapshotType);
    }

    public Task RestoreAsync(JsonElement snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken) =>
        RestoreCoreAsync(Deserialize(snapshot), services, scope, cancellationToken);

    public virtual async Task ResetToDefaultAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        var defaults = await GetDefaultSnapshotAsync(services, cancellationToken).ConfigureAwait(false)
            ?? throw new NotSupportedException($"“{Descriptor.Title}”不支持恢复默认值。");
        await RestoreCoreAsync(defaults, services, scope, cancellationToken).ConfigureAwait(false);
    }

    private TSnapshot Deserialize(JsonElement element)
    {
        try
        {
            return element.Deserialize(SnapshotType)
                ?? throw new InvalidDataException($"“{Descriptor.Title}”的备份数据为空。");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"“{Descriptor.Title}”的备份数据已损坏：{ex.Message}");
        }
    }
}
