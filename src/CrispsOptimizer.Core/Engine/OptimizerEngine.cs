using CrispsOptimizer.Core.Network;
using CrispsOptimizer.Core.Platform;
using CrispsOptimizer.Core.Tweaks;

namespace CrispsOptimizer.Core.Engine;

public enum OperationKind
{
    Optimize,
    Restore,
    ResetToDefaults,
}

public enum TweakOutcome
{
    /// <summary>已写入优化值。</summary>
    Applied,

    /// <summary>本来就处于优化状态，没有改动（因此也没有备份）。</summary>
    AlreadyOptimized,

    /// <summary>已按备份还原为原始配置。</summary>
    Restored,

    /// <summary>已改回 Windows 默认值。</summary>
    ResetToDefault,

    /// <summary>这台电脑不适用。</summary>
    NotApplicable,

    /// <summary>未处理（状态无法判断、无需处理或操作被取消）。</summary>
    Skipped,

    Failed,
}

public sealed record TweakResult(string TweakId, string Title, TweakOutcome Outcome, string Message)
{
    public bool IsChange => Outcome is TweakOutcome.Applied or TweakOutcome.Restored or TweakOutcome.ResetToDefault;
}

public sealed record OperationProgress(int Completed, int Total, string Message);

public sealed record OperationReport
{
    public required OperationKind Kind { get; init; }

    public required IReadOnlyList<TweakResult> Results { get; init; }

    /// <summary>本次操作后各项的最新状态。</summary>
    public required IReadOnlyDictionary<string, TweakStatus> Statuses { get; init; }

    /// <summary>本次改动中有需要重启 Windows 才生效的项。</summary>
    public bool RebootRequired { get; init; }

    /// <summary>为使设置生效而重启过的网卡。</summary>
    public IReadOnlyList<string> RestartedAdapters { get; init; } = [];

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public bool Cancelled { get; init; }

    public int ChangedCount => Results.Count(r => r.IsChange);

    public int FailedCount => Results.Count(r => r.Outcome == TweakOutcome.Failed);
}

public sealed class NotElevatedException() : Exception("此操作需要管理员权限。");

/// <summary>
/// 优化 / 还原的总调度：决定顺序、在修改前落盘原始配置、隔离单项失败、批量重启网卡、事后复查。
/// </summary>
public sealed class OptimizerEngine
{
    private static readonly TimeSpan SameBootTolerance = TimeSpan.FromMinutes(2);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TweakServices _services;
    private readonly BackupStore _store;
    private readonly IActivityLog _log;
    private readonly Func<DateTime> _bootTimeUtc;

    public OptimizerEngine(
        TweakServices services,
        IReadOnlyList<ITweak> tweaks,
        BackupStore store,
        IActivityLog log,
        Func<DateTime>? bootTimeUtc = null)
    {
        _services = services;
        _store = store;
        _log = log;
        _bootTimeUtc = bootTimeUtc ?? SystemInfo.GetBootTimeUtc;
        Tweaks = tweaks;
    }

    /// <summary>按目录顺序排列的全部优化项。</summary>
    public IReadOnlyList<ITweak> Tweaks { get; }

    public SystemInfo System => _services.System;

    public TweakServices Services => _services;

    public BackupStore Store => _store;

    /// <summary>
    /// 备份键。用户级设置（指针、图形偏好）按用户 SID 分开存放：
    /// 同一台电脑上的不同账户各有各的原始配置，不能互相覆盖。
    /// </summary>
    public string BackupKey(ITweak tweak) =>
        tweak.Descriptor.Scope == TweakScope.User
            ? $"{tweak.Descriptor.Id}@{_services.System.UserSid}"
            : tweak.Descriptor.Id;

    public bool HasBackup(ITweak tweak) => _store.Contains(BackupKey(tweak));

    /// <summary>有备份（即被本程序修改过）的优化项。</summary>
    public IReadOnlyList<ITweak> TweaksWithBackup => [.. Tweaks.Where(HasBackup)];

    /// <summary>有“需要重启才生效”的修改尚未经过一次真正的重启。</summary>
    public bool IsRebootPending
    {
        get
        {
            var pending = _store.PendingRebootBootTimeUtc;
            return pending is { } bootTime && (_bootTimeUtc() - bootTime).Duration() < SameBootTolerance;
        }
    }

    public async Task<IReadOnlyDictionary<string, TweakStatus>> GetStatusesAsync(bool forceRefresh, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await GetStatusesCoreAsync(forceRefresh, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 应用指定的优化项。已处于优化状态的项不做任何改动、也不产生备份；
    /// 其余项先采集并保存原始配置，再写入优化值。
    /// </summary>
    public Task<OperationReport> OptimizeAsync(
        IReadOnlyCollection<ITweak> selection,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        RunAsync(OperationKind.Optimize, InCatalogOrder(selection), progress, cancellationToken);

    /// <summary>
    /// 把指定的优化项还原为原始配置（只处理有备份的项），按与应用相反的顺序进行。
    /// 还原成功的项会从备份中移除；失败的项保留备份以便重试。
    /// </summary>
    public Task<OperationReport> RestoreAsync(
        IReadOnlyCollection<ITweak> selection,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        RunAsync(OperationKind.Restore, [.. InCatalogOrder(selection).Where(HasBackup).Reverse()], progress, cancellationToken);

    /// <summary>
    /// 不依赖备份，直接把指定的优化项改回 Windows 默认值，并丢弃它们的备份。
    /// 用于备份丢失，或系统此前被其它工具修改过的情况。
    /// </summary>
    public Task<OperationReport> ResetToDefaultsAsync(
        IReadOnlyCollection<ITweak> selection,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        RunAsync(OperationKind.ResetToDefaults, [.. InCatalogOrder(selection).Where(t => t.CanResetToDefault).Reverse()], progress, cancellationToken);

    /// <summary>
    /// 关闭单个优化项：有备份就还原为原始配置；没有备份（它在使用本程序之前就是优化状态）
    /// 则改回 Windows 默认值。
    /// </summary>
    public Task<OperationReport> TurnOffAsync(
        ITweak tweak,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        HasBackup(tweak)
            ? RestoreAsync([tweak], progress, cancellationToken)
            : ResetToDefaultsAsync([tweak], progress, cancellationToken);

    private List<ITweak> InCatalogOrder(IReadOnlyCollection<ITweak> selection)
    {
        var ids = selection.Select(t => t.Descriptor.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. Tweaks.Where(t => ids.Contains(t.Descriptor.Id))];
    }

    private async Task<OperationReport> RunAsync(
        OperationKind kind,
        IReadOnlyList<ITweak> ordered,
        IProgress<OperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!_services.System.IsElevated)
        {
            throw new NotElevatedException();
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var total = ordered.Count + 2;
            progress?.Report(new OperationProgress(0, total, "正在读取当前配置…"));
            var before = await GetStatusesCoreAsync(forceRefresh: true, cancellationToken).ConfigureAwait(false);

            if (kind == OperationKind.Restore)
            {
                _store.Archive();
            }

            _log.Info($"开始{Describe(kind)}，共 {ordered.Count} 项。");
            var scope = new OperationScope();
            var results = new List<TweakResult>();
            var cancelled = false;

            for (var index = 0; index < ordered.Count; index++)
            {
                var tweak = ordered[index];
                if (cancellationToken.IsCancellationRequested)
                {
                    cancelled = true;
                    results.Add(Result(tweak, TweakOutcome.Skipped, "操作已取消，未处理。"));
                    continue;
                }

                progress?.Report(new OperationProgress(index + 1, total, $"{Verb(kind)}：{tweak.Descriptor.Title}"));
                var result = await RunOneAsync(kind, tweak, before, scope, cancellationToken).ConfigureAwait(false);
                results.Add(result);
                Log(result);
            }

            progress?.Report(new OperationProgress(ordered.Count + 1, total, scope.AdaptersToRestart.Count > 0 ? "正在重启网卡使设置生效…" : "正在复查…"));
            var warnings = new List<string>();
            var restarted = await RestartAdaptersAsync(scope, warnings).ConfigureAwait(false);

            // 复查用不可取消的令牌：即使用户点了取消，也要把真实的最终状态报告出来。
            var after = await GetStatusesCoreAsync(forceRefresh: true, CancellationToken.None).ConfigureAwait(false);
            if (kind == OperationKind.Optimize)
            {
                foreach (var result in results.Where(r => r.Outcome == TweakOutcome.Applied))
                {
                    if (after.TryGetValue(result.TweakId, out var status) && status.State is not (TweakState.Optimized or TweakState.Unknown))
                    {
                        warnings.Add($"“{result.Title}”已写入，但复查结果为：{status.Summary}");
                    }
                }
            }

            if (scope.RebootRequired)
            {
                _store.SetPendingReboot(_bootTimeUtc());
            }

            foreach (var warning in warnings)
            {
                _log.Warn(warning);
            }

            var report = new OperationReport
            {
                Kind = kind,
                Results = results,
                Statuses = after,
                RebootRequired = scope.RebootRequired,
                RestartedAdapters = restarted,
                Warnings = warnings,
                Cancelled = cancelled,
            };
            _log.Info($"{Describe(kind)}结束：改动 {report.ChangedCount} 项，失败 {report.FailedCount} 项{(report.RebootRequired ? "，需要重启 Windows" : string.Empty)}。");
            progress?.Report(new OperationProgress(total, total, "完成"));
            return report;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<TweakResult> RunOneAsync(
        OperationKind kind,
        ITweak tweak,
        IReadOnlyDictionary<string, TweakStatus> before,
        OperationScope scope,
        CancellationToken cancellationToken)
    {
        TweakResult result;
        try
        {
            result = kind switch
            {
                OperationKind.Optimize => await ApplyOneAsync(tweak, before, scope, cancellationToken).ConfigureAwait(false),
                OperationKind.Restore => await RestoreOneAsync(tweak, scope, cancellationToken).ConfigureAwait(false),
                _ => await ResetOneAsync(tweak, before, scope, cancellationToken).ConfigureAwait(false),
            };
        }
        catch (OperationCanceledException)
        {
            result = Result(tweak, TweakOutcome.Skipped, "操作已取消，未处理。");
        }
        catch (Exception ex)
        {
            // 单项失败不影响其它项；它的备份（如果有）原样保留。
            result = Result(tweak, TweakOutcome.Failed, ex.Message);
        }

        // 把该项执行过程中留下的备注（例如“某块网卡不接受此设置”）附在它的结果说明后面。
        var notes = scope.TakeNotes();
        return notes.Count == 0 ? result : result with { Message = $"{result.Message} {string.Join(" ", notes)}" };
    }

    private async Task<TweakResult> ApplyOneAsync(
        ITweak tweak,
        IReadOnlyDictionary<string, TweakStatus> before,
        OperationScope scope,
        CancellationToken cancellationToken)
    {
        var status = before.GetValueOrDefault(tweak.Descriptor.Id) ?? TweakStatus.Unknown("状态未知");
        switch (status.State)
        {
            case TweakState.NotApplicable:
                return Result(tweak, TweakOutcome.NotApplicable, status.Summary);
            case TweakState.Unknown:
                return Result(tweak, TweakOutcome.Skipped, status.Summary);
            case TweakState.Optimized:
                return Result(tweak, TweakOutcome.AlreadyOptimized, tweak.Descriptor.Kind == TweakKind.Repair ? "未检测到问题，无需处理。" : "已处于优化状态，未做改动。");
        }

        // 先保存原始配置，再动系统。
        var key = BackupKey(tweak);
        var snapshot = await tweak.CaptureAsync(_services, cancellationToken).ConfigureAwait(false);
        var existing = _store.Get(key);
        if (existing is null)
        {
            _store.Set(key, new BackupEntry { CapturedUtc = DateTime.UtcNow, Title = tweak.Descriptor.Title, Data = snapshot });
        }
        else
        {
            // 已有原始快照：绝不覆盖，只把后来新增的对象（如新插的网卡）补进去。
            var merged = tweak.MergeSnapshots(existing.Data, snapshot);
            if (merged.GetRawText() != existing.Data.GetRawText())
            {
                _store.Set(key, existing with { Data = merged });
            }
        }

        await tweak.ApplyAsync(_services, scope, cancellationToken).ConfigureAwait(false);
        return Result(tweak, TweakOutcome.Applied, tweak.Descriptor.RequiresReboot ? "已应用，重启 Windows 后生效。" : "已应用。");
    }

    private async Task<TweakResult> RestoreOneAsync(ITweak tweak, OperationScope scope, CancellationToken cancellationToken)
    {
        var key = BackupKey(tweak);
        var entry = _store.Get(key);
        if (entry is null)
        {
            return Result(tweak, TweakOutcome.Skipped, "没有备份，无需还原。");
        }

        await tweak.RestoreAsync(entry.Data, _services, scope, cancellationToken).ConfigureAwait(false);
        _store.Remove(key);
        return Result(tweak, TweakOutcome.Restored, tweak.Descriptor.RequiresReboot ? "已还原，重启 Windows 后生效。" : "已还原为原始配置。");
    }

    private async Task<TweakResult> ResetOneAsync(
        ITweak tweak,
        IReadOnlyDictionary<string, TweakStatus> before,
        OperationScope scope,
        CancellationToken cancellationToken)
    {
        var status = before.GetValueOrDefault(tweak.Descriptor.Id);
        if (status?.State == TweakState.NotApplicable)
        {
            return Result(tweak, TweakOutcome.NotApplicable, status.Summary);
        }

        await tweak.ResetToDefaultAsync(_services, scope, cancellationToken).ConfigureAwait(false);
        _store.Remove(BackupKey(tweak));
        return Result(tweak, TweakOutcome.ResetToDefault, tweak.Descriptor.RequiresReboot ? "已恢复 Windows 默认值，重启后生效。" : "已恢复 Windows 默认值。");
    }

    private async Task<IReadOnlyList<string>> RestartAdaptersAsync(OperationScope scope, List<string> warnings)
    {
        if (scope.AdaptersToRestart.Count == 0)
        {
            return [];
        }

        var restarted = new List<string>();
        foreach (var adapter in scope.AdaptersToRestart)
        {
            try
            {
                // 一块一块地重启：某块失败不影响其它网卡。
                await _services.Network.ApplyAsync([NetOp.RestartAdapter(adapter)], CancellationToken.None).ConfigureAwait(false);
                restarted.Add(adapter.Name);
                _log.Info($"已重启网卡：{adapter.Name}");
            }
            catch (Exception ex)
            {
                warnings.Add($"网卡“{adapter.Name}”未能自动重启（{ex.Message}），新设置将在下次重新连接或重启电脑后生效。");
            }
        }

        return restarted;
    }

    private async Task<IReadOnlyDictionary<string, TweakStatus>> GetStatusesCoreAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        if (forceRefresh)
        {
            _services.Network.Invalidate();
            _services.Boot.Invalidate();
        }

        // 已经重启过，就清掉“待重启”标记（未提权时没有写权限，下次提权运行时再清）。
        if (_store.PendingRebootBootTimeUtc is not null && !IsRebootPending && _services.System.IsElevated)
        {
            TryClearPendingReboot();
        }

        var statuses = new Dictionary<string, TweakStatus>(StringComparer.OrdinalIgnoreCase);
        foreach (var tweak in Tweaks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                statuses[tweak.Descriptor.Id] = await tweak.GetStatusAsync(_services, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                statuses[tweak.Descriptor.Id] = TweakStatus.Unknown($"检测失败：{ex.Message}");
            }
        }

        return statuses;
    }

    private void TryClearPendingReboot()
    {
        try
        {
            _store.ClearPendingReboot();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"无法更新备份文件：{ex.Message}");
        }
    }

    private void Log(TweakResult result)
    {
        var line = $"[{result.Outcome}] {result.Title}：{result.Message}";
        if (result.Outcome == TweakOutcome.Failed)
        {
            _log.Error(line);
        }
        else
        {
            _log.Info(line);
        }
    }

    private static TweakResult Result(ITweak tweak, TweakOutcome outcome, string message) =>
        new(tweak.Descriptor.Id, tweak.Descriptor.Title, outcome, message);

    private static string Describe(OperationKind kind) => kind switch
    {
        OperationKind.Optimize => "优化",
        OperationKind.Restore => "还原",
        _ => "恢复默认值",
    };

    private static string Verb(OperationKind kind) => kind switch
    {
        OperationKind.Optimize => "正在应用",
        OperationKind.Restore => "正在还原",
        _ => "正在恢复默认",
    };
}
