using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CrispsOptimizer.Core;
using CrispsOptimizer.Core.Engine;
using CrispsOptimizer.Core.Network;
using CrispsOptimizer.Core.Platform;
using CrispsOptimizer.Core.Tweaks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace CrispsOptimizer.ViewModels;

/// <summary>界面需要弹出的对话框，由主窗口实现。</summary>
public interface IDialogService
{
    Task ShowElevationRequiredAsync();

    /// <returns>用户是否确认。</returns>
    Task<bool> ConfirmOptimizeAsync(IReadOnlyList<TweakItemViewModel> plan);

    /// <returns>null = 取消；否则返回是否同时撤销反模式修复。</returns>
    Task<bool?> ConfirmRestoreAsync(IReadOnlyList<TweakItemViewModel> optimizations, IReadOnlyList<TweakItemViewModel> repairs);

    Task<bool> ConfirmAsync(string title, string message, string primaryText, bool destructive = false);

    Task ShowMessageAsync(string title, string message);

    Task ShowReportAsync(OperationReport report);
}

/// <summary>
/// 全应用共享的状态：各优化项的现状、总体进度、正在进行的操作。
/// 所有成员都只在界面线程上访问；耗时工作通过引擎在后台线程完成。
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly CrispsRuntime _runtime;
    private readonly DispatcherQueueTimer _timerTicker;
    private readonly TimerResolutionHolder _timerHolder = new();
    private UserSettings _settings;

    public MainViewModel(CrispsRuntime runtime, DispatcherQueue dispatcher)
    {
        _runtime = runtime;
        _settings = runtime.Settings.Load();

        Items = [.. runtime.Engine.Tweaks.Select(t => new TweakItemViewModel(this, t, _settings.IsIncluded(t.Descriptor)))];
        Groups =
        [
            Group("显示与输入", "消除窗口合成延迟与非线性指针曲线。", TweakCategory.DisplayInput),
            Group("内核与调度", "让 50 ms 游戏刻的唤醒更准，网络包不被多媒体任务限流。", TweakCategory.Kernel),
            Group("网络", "让每个小包立即收发，并在 Wi-Fi 上优先发射。", TweakCategory.Network),
            Group("电源", "避免处理器与 USB 外设为省电而增加唤醒延迟。", TweakCategory.Power),
            new TweakGroupViewModel(
                "反模式修复",
                "检测其它“优化包”留下的负优化配置。只有发现问题时才需要处理。",
                Items.Where(i => i.IsRepair).ToList()),
        ];
        Categories =
        [
            new CategorySummaryViewModel("显示与输入", "\uE7F4"),
            new CategorySummaryViewModel("内核与调度", "\uE950"),
            new CategorySummaryViewModel("网络", "\uE774"),
            new CategorySummaryViewModel("电源", "\uE945"),
            new CategorySummaryViewModel("反模式检测", "\uEA18"),
        ];

        var machine = runtime.System;
        var gpu = machine.Gpus.FirstOrDefault(g => g.IsNvidia) ?? machine.Gpus.FirstOrDefault();
        Tiles =
        [
            new SummaryTileViewModel("操作系统", "\uE770")
            {
                Title = machine.OsName + (string.IsNullOrEmpty(machine.DisplayVersion) ? string.Empty : " " + machine.DisplayVersion),
                Subtitle = $"内部版本 {machine.Build}.{machine.Revision}",
            },
            new SummaryTileViewModel("当前网络", "\uE774") { Title = "正在检测…" },
            new SummaryTileViewModel("显卡", "\uE7F4")
            {
                Title = gpu?.Name ?? "未识别到显卡",
                Subtitle = machine.HasNvidiaGpu ? "支持 OpenGL 挂接 DXGI 交换链" : "建议游戏内按 F11 使用独占全屏",
            },
            new SummaryTileViewModel("系统时钟分辨率", "\uE916"),
        ];

        _holdTimerResolution = _settings.HoldTimerResolution;
        if (_holdTimerResolution && !IsDemo)
        {
            _timerHolder.Acquire();
        }

        _timerTicker = dispatcher.CreateTimer();
        _timerTicker.Interval = TimeSpan.FromSeconds(1);
        _timerTicker.Tick += (_, _) => UpdateTimerText();
        _timerTicker.Start();
        UpdateTimerText();
        UpdateHero();
    }

    public IDialogService? Dialogs { get; set; }

    public CrispsRuntime Runtime => _runtime;

    /// <summary>本机的系统信息。（不叫 System，以免在类内部遮蔽 System 命名空间。）</summary>
    public SystemInfo Machine => _runtime.System;

    public bool IsElevated => _runtime.System.IsElevated;

    public bool IsReadOnly => !_runtime.System.IsElevated;

    /// <summary>演示模式：所有操作都作用在模拟的电脑上。</summary>
    public bool IsDemo => _runtime.IsDemo;

    public ObservableCollection<TweakItemViewModel> Items { get; }

    public List<TweakGroupViewModel> Groups { get; }

    public List<CategorySummaryViewModel> Categories { get; }

    /// <summary>最近一次检测到的各项状态（体检页复用）。</summary>
    public IReadOnlyDictionary<string, TweakStatus> Statuses { get; private set; } = new Dictionary<string, TweakStatus>();

    public UserSettings Settings => _settings;

    public event EventHandler? StatusesChanged;

    // ------------------------------------------------------------------ 状态

    /// <summary>首次检测尚未完成。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(ShowProgress))]
    public partial bool IsLoading { get; set; } = true;

    /// <summary>正在执行优化 / 还原。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(ShowProgress))]
    public partial bool IsBusy { get; set; }

    public bool IsIdle => !IsLoading && !IsBusy;

    public bool ShowProgress => IsLoading || IsBusy;

    [ObservableProperty]
    public partial double ProgressValue { get; set; }

    [ObservableProperty]
    public partial bool ProgressIndeterminate { get; set; } = true;

    [ObservableProperty]
    public partial string ProgressText { get; set; } = "正在检测系统状态…";

    [ObservableProperty]
    public partial string HeroTitle { get; set; } = "正在检测";

    [ObservableProperty]
    public partial string HeroSubtitle { get; set; } = "正在读取当前的系统配置…";

    [ObservableProperty]
    public partial string HeroGlyph { get; set; } = "\uE9D9";

    [ObservableProperty]
    public partial BadgeKind HeroKind { get; set; } = BadgeKind.Neutral;

    [ObservableProperty]
    public partial bool CanOptimize { get; set; }

    [ObservableProperty]
    public partial string OptimizeButtonText { get; set; } = "一键优化";

    [ObservableProperty]
    public partial bool CanRestore { get; set; }

    [ObservableProperty]
    public partial bool IsRebootPending { get; set; }

    /// <summary>检测到的负优化配置数量。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIssues), nameof(IssuesText))]
    public partial int IssueCount { get; set; }

    public bool HasIssues => IssueCount > 0;

    public string IssuesText => $"检测到 {IssueCount} 项负优化配置。它们很可能来自其它“优化包”，正在拖慢游戏；一键优化时会一并修复。";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoadError))]
    public partial string? LoadError { get; set; }

    public bool HasLoadError => !string.IsNullOrEmpty(LoadError);

    // -------------------------------------------------------- 最近一次操作结果

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastReport))]
    public partial OperationReport? LastReport { get; set; }

    public bool HasLastReport => LastReport is not null;

    [ObservableProperty]
    public partial string LastReportTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LastReportMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial InfoBarSeverity LastReportSeverity { get; set; } = InfoBarSeverity.Success;

    // ------------------------------------------------------------ 系统摘要卡片

    /// <summary>主页上的四张摘要卡片：系统、网络、显卡、时钟分辨率。</summary>
    public List<SummaryTileViewModel> Tiles { get; }

    private SummaryTileViewModel NetworkTile => Tiles[1];

    private SummaryTileViewModel TimerTile => Tiles[3];

    /// <summary>“保持最高时钟分辨率”卡片上的实时读数。</summary>
    [ObservableProperty]
    public partial string TimerDescription { get; set; } = string.Empty;

    public string CpuText => $"{_runtime.System.CpuName}（{_runtime.System.PhysicalCores} 核 {_runtime.System.LogicalProcessors} 线程{(_runtime.System.IsHybridCpu ? "，大小核" : string.Empty)}）";

    [ObservableProperty]
    public partial IReadOnlyList<ResearchFigure> ResearchFigures { get; set; } = ResearchFigure.For(isWindows11: true, wireless: false);

    [ObservableProperty]
    public partial string ResearchCaption { get; set; } = string.Empty;

    // -------------------------------------------------------------- 时钟保持

    private bool _holdTimerResolution;

    /// <summary>程序运行期间保持系统最高时钟分辨率。</summary>
    public bool HoldTimerResolution
    {
        get => _holdTimerResolution;
        set
        {
            if (!SetProperty(ref _holdTimerResolution, value))
            {
                return;
            }

            // 演示模式下开关只是摆设：连时钟分辨率这种随进程结束自动撤销的请求也不发出。
            if (value && !IsDemo)
            {
                _timerHolder.Acquire();
            }
            else
            {
                _timerHolder.Release();
            }

            SaveSettings(_settings with { HoldTimerResolution = value });
            UpdateTimerText();
        }
    }

    // ----------------------------------------------------------------- 设置项

    public bool CreateRestorePoint
    {
        get => _settings.CreateRestorePoint;
        set
        {
            if (_settings.CreateRestorePoint != value)
            {
                SaveSettings(_settings with { CreateRestorePoint = value });
                OnPropertyChanged();
            }
        }
    }

    public string Theme
    {
        get => _settings.Theme;
        set
        {
            if (!string.Equals(_settings.Theme, value, StringComparison.Ordinal))
            {
                SaveSettings(_settings with { Theme = value });
                OnPropertyChanged();
                ThemeChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public event EventHandler? ThemeChanged;

    public string BackupSummary
    {
        get
        {
            var store = _runtime.Engine.Store;
            if (store.Count == 0)
            {
                return "目前没有备份。应用优化时会自动保存每一项的原始配置。";
            }

            var captured = store.EarliestCaptureUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "未知时间";
            return $"已保存 {store.Count} 项原始配置（最早采集于 {captured}）。";
        }
    }

    public string BackupDirectory => _runtime.Engine.Store.DirectoryPath;

    public string LogDirectory => _runtime.Log.DirectoryPath;

    // ----------------------------------------------------------------- 操作

    /// <summary>重新检测所有项的状态。</summary>
    public async Task RefreshAsync(bool force = true)
    {
        if (IsBusy)
        {
            return;
        }

        var first = IsLoading;
        if (!first)
        {
            IsBusy = true;
            SetItemsEnabled(false);
            ProgressIndeterminate = true;
            ProgressText = "正在重新检测…";
        }

        try
        {
            var statuses = await Task.Run(() => _runtime.Engine.GetStatusesAsync(force));
            LoadError = null;
            ApplyStatuses(statuses);
            await UpdateNetworkSummaryAsync();
        }
        catch (Exception ex)
        {
            LoadError = $"检测系统状态时出错：{ex.Message}";
            _runtime.Log.Error(LoadError);
        }
        finally
        {
            IsLoading = false;
            IsBusy = false;
            SetItemsEnabled(true);
            UpdateHero();
        }
    }

    /// <summary>一键优化：应用所有勾选的优化项，并修复检测到的负优化配置。</summary>
    public async Task OptimizeAllAsync()
    {
        if (!await EnsureCanModifyAsync())
        {
            return;
        }

        var plan = Items.Where(i => i.NeedsWork && (i.IsRepair || i.IsIncluded)).ToList();
        if (plan.Count == 0)
        {
            await ShowMessageAsync("已是最佳状态", "所有勾选的优化项都已生效，没有需要处理的项目。");
            return;
        }

        if (Dialogs is not null && !await Dialogs.ConfirmOptimizeAsync(plan))
        {
            return;
        }

        string? restorePointNote = null;
        if (_settings.CreateRestorePoint)
        {
            BeginOperation("正在创建系统还原点…");
            var result = await Task.Run(() => _runtime.RestorePoints.CreateAsync());
            _runtime.Log.Info(result.Message);
            restorePointNote = result.Created ? null : result.Message;
        }

        var report = await RunAsync("正在优化…", progress => _runtime.Engine.OptimizeAsync(plan.Select(i => i.Tweak).ToList(), progress));
        if (report is not null)
        {
            Publish(report, "优化完成", restorePointNote);
        }
    }

    /// <summary>关闭优化：把本程序改动过的设置还原为原始配置。</summary>
    public async Task RestoreAllAsync()
    {
        if (!await EnsureCanModifyAsync())
        {
            return;
        }

        var withBackup = Items.Where(i => i.HasBackup).ToList();
        if (withBackup.Count == 0)
        {
            await ShowMessageAsync(
                "没有可还原的备份",
                "本程序还没有修改过这台电脑的设置，或者已经全部还原。\n\n如果某些优化在使用本程序之前就已存在，可以在“优化项目”里逐项关闭，或在“设置”里把所有项目恢复为 Windows 默认值。");
            return;
        }

        var optimizations = withBackup.Where(i => !i.IsRepair).ToList();
        var repairs = withBackup.Where(i => i.IsRepair).ToList();
        var includeRepairs = Dialogs is null ? true : await Dialogs.ConfirmRestoreAsync(optimizations, repairs);
        if (includeRepairs is null)
        {
            return;
        }

        var selection = (includeRepairs.Value ? withBackup : optimizations).Select(i => i.Tweak).ToList();
        if (selection.Count == 0)
        {
            return;
        }

        var report = await RunAsync("正在还原…", progress => _runtime.Engine.RestoreAsync(selection, progress));
        if (report is not null)
        {
            Publish(report, "已关闭优化", null);
        }
    }

    /// <summary>把所有优化项改回 Windows 默认值（不依赖备份）。</summary>
    public async Task ResetAllToDefaultsAsync()
    {
        if (!await EnsureCanModifyAsync())
        {
            return;
        }

        var confirmed = Dialogs is null || await Dialogs.ConfirmAsync(
            "恢复 Windows 默认值",
            "将把本程序涉及的所有优化项改回 Windows 的出厂默认值，并丢弃已保存的原始配置备份。\n\n这与“关闭优化”不同：“关闭优化”还原的是你优化之前的配置；这里是无条件回到 Windows 默认值，适用于备份丢失或系统曾被其它工具修改的情况。\n\n过程中网卡会重启，网络将短暂中断。",
            "恢复默认值",
            destructive: true);
        if (!confirmed)
        {
            return;
        }

        var selection = Items.Where(i => !i.IsRepair && i.IsApplicable).Select(i => i.Tweak).ToList();
        var report = await RunAsync("正在恢复默认值…", progress => _runtime.Engine.ResetToDefaultsAsync(selection, progress));
        if (report is not null)
        {
            Publish(report, "已恢复 Windows 默认值", null);
        }
    }

    /// <summary>修复单个负优化配置。</summary>
    public async Task RepairAsync(TweakItemViewModel item)
    {
        if (!await EnsureCanModifyAsync())
        {
            return;
        }

        var report = await RunAsync($"正在修复：{item.Title}", progress => _runtime.Engine.OptimizeAsync(new List<ITweak> { item.Tweak }, progress));
        await ReportSingleAsync(report);
    }

    /// <summary>撤销对单个负优化配置的修复。</summary>
    public async Task UndoRepairAsync(TweakItemViewModel item)
    {
        if (!await EnsureCanModifyAsync())
        {
            return;
        }

        var confirmed = Dialogs is null || await Dialogs.ConfirmAsync(
            "撤销修复",
            $"将把“{item.Title}”恢复成修复之前的状态，也就是重新启用这项负优化配置。确定要这样做吗？",
            "撤销修复",
            destructive: true);
        if (!confirmed)
        {
            return;
        }

        var report = await RunAsync($"正在撤销：{item.Title}", progress => _runtime.Engine.RestoreAsync(new List<ITweak> { item.Tweak }, progress));
        await ReportSingleAsync(report);
    }

    /// <summary>用户拨动了某一项的开关。</summary>
    internal async void OnToggleRequested(TweakItemViewModel item, bool on)
    {
        try
        {
            if (!await EnsureCanModifyAsync())
            {
                item.RevertToggle();
                return;
            }

            var report = on
                ? await RunAsync($"正在应用：{item.Title}", progress => _runtime.Engine.OptimizeAsync(new List<ITweak> { item.Tweak }, progress))
                : await RunAsync($"正在关闭：{item.Title}", progress => _runtime.Engine.TurnOffAsync(item.Tweak, progress));
            if (report is null)
            {
                item.RevertToggle();
                return;
            }

            await ReportSingleAsync(report);
        }
        catch (Exception ex)
        {
            item.RevertToggle();
            _runtime.Log.Error($"切换“{item.Title}”时出错：{ex.Message}");
        }
    }

    internal void OnIncludedChanged(TweakItemViewModel item, bool included)
    {
        SaveSettings(_settings.WithIncluded(item.Descriptor, included));
        UpdateHero();
    }

    /// <summary>重启 Windows（由“需要重启”提示条触发，调用前已确认）。</summary>
    public async Task RestartWindowsAsync()
    {
        if (IsDemo)
        {
            // 演示模式绝不重启真实电脑：只把模拟电脑的“待重启”标记清掉。
            _runtime.Engine.Store.ClearPendingReboot();
            await RefreshAsync();
            await ShowMessageAsync("演示模式", "这里本应重启 Windows。演示模式不会重启你的电脑，已当作“重启完成”处理。");
            return;
        }

        _runtime.Log.Info("用户选择立即重启 Windows。");
        var startInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("/r");
        startInfo.ArgumentList.Add("/t");
        startInfo.ArgumentList.Add("0");
        Process.Start(startInfo)?.Dispose();
    }

    public void Shutdown()
    {
        _timerTicker.Stop();
        _timerHolder.Dispose();
    }

    // --------------------------------------------------------------- 内部实现

    private TweakGroupViewModel Group(string title, string description, TweakCategory category) =>
        new(title, description, Items.Where(i => !i.IsRepair && i.Descriptor.Category == category).ToList());

    private async Task<bool> EnsureCanModifyAsync()
    {
        if (IsBusy || IsLoading)
        {
            return false;
        }

        if (IsElevated)
        {
            return true;
        }

        if (Dialogs is not null)
        {
            await Dialogs.ShowElevationRequiredAsync();
        }

        return false;
    }

    private void BeginOperation(string text)
    {
        IsBusy = true;
        SetItemsEnabled(false);
        ProgressIndeterminate = true;
        ProgressValue = 0;
        ProgressText = text;
        UpdateHero();
    }

    private async Task<OperationReport?> RunAsync(string text, Func<IProgress<OperationProgress>, Task<OperationReport>> operation)
    {
        BeginOperation(text);
        var progress = new Progress<OperationProgress>(p =>
        {
            ProgressIndeterminate = false;
            ProgressValue = p.Total == 0 ? 0 : 100.0 * p.Completed / p.Total;
            ProgressText = p.Message;
        });

        try
        {
            var report = await Task.Run(() => operation(progress));
            ApplyStatuses(report.Statuses);
            return report;
        }
        catch (NotElevatedException)
        {
            if (Dialogs is not null)
            {
                await Dialogs.ShowElevationRequiredAsync();
            }

            return null;
        }
        catch (Exception ex)
        {
            _runtime.Log.Error($"操作失败：{ex.Message}");
            await ShowMessageAsync("操作失败", ex.Message);
            return null;
        }
        finally
        {
            IsBusy = false;
            SetItemsEnabled(true);
            UpdateHero();
        }
    }

    private void ApplyStatuses(IReadOnlyDictionary<string, TweakStatus> statuses)
    {
        Statuses = statuses;
        IsRebootPending = _runtime.Engine.IsRebootPending;
        foreach (var item in Items)
        {
            if (statuses.TryGetValue(item.Descriptor.Id, out var status))
            {
                item.Sync(status, _runtime.Engine.HasBackup(item.Tweak), IsRebootPending);
            }
        }

        OnPropertyChanged(nameof(BackupSummary));
        UpdateHero();
        StatusesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetItemsEnabled(bool enabled)
    {
        foreach (var item in Items)
        {
            item.IsEnabled = enabled;
        }
    }

    /// <summary>把一次批量操作的结果整理成主页上的提示条。</summary>
    private void Publish(OperationReport report, string title, string? extraNote)
    {
        var parts = new List<string>();
        var applied = report.Results.Count(r => r.Outcome == TweakOutcome.Applied);
        var restored = report.Results.Count(r => r.Outcome is TweakOutcome.Restored or TweakOutcome.ResetToDefault);
        var failed = report.FailedCount;

        if (applied > 0)
        {
            parts.Add($"已应用 {applied} 项");
        }

        if (restored > 0)
        {
            parts.Add($"已还原 {restored} 项");
        }

        if (failed > 0)
        {
            parts.Add($"{failed} 项失败");
        }

        if (report.Cancelled)
        {
            parts.Add("操作被取消");
        }

        if (parts.Count == 0)
        {
            parts.Add("没有需要改动的项目");
        }

        var message = string.Join("，", parts) + "。";
        if (report.RestartedAdapters.Count > 0)
        {
            message += $"已重启网卡：{string.Join("、", report.RestartedAdapters)}。";
        }

        if (report.RebootRequired)
        {
            message += "部分设置需要重启 Windows 后生效。";
        }

        if (!string.IsNullOrEmpty(extraNote))
        {
            message += extraNote;
        }

        LastReportTitle = failed > 0 ? $"{title}，但有项目失败" : title;
        LastReportMessage = message;
        LastReportSeverity = failed > 0
            ? InfoBarSeverity.Error
            : report.Warnings.Count > 0 || report.Cancelled ? InfoBarSeverity.Warning : InfoBarSeverity.Success;
        LastReport = report;
    }

    /// <summary>单项操作：成功时安静地更新界面，失败时把原因告诉用户。</summary>
    private async Task ReportSingleAsync(OperationReport? report)
    {
        if (report is null)
        {
            return;
        }

        var failure = report.Results.FirstOrDefault(r => r.Outcome == TweakOutcome.Failed);
        if (failure is not null)
        {
            await ShowMessageAsync($"“{failure.Title}”未能完成", failure.Message);
        }
        else if (report.Warnings.Count > 0)
        {
            await ShowMessageAsync("已完成，但请留意", string.Join("\n", report.Warnings));
        }
    }

    private Task ShowMessageAsync(string title, string message) =>
        Dialogs is null ? Task.CompletedTask : Dialogs.ShowMessageAsync(title, message);

    private void SaveSettings(UserSettings settings)
    {
        _settings = settings;
        _runtime.Settings.Save(settings);
    }

    private void UpdateHero()
    {
        var targets = Items.Where(i => i.IsOptimization && i.IsIncluded && i.State != TweakState.NotApplicable).ToList();
        var done = targets.Count(i => i.State == TweakState.Optimized);
        var pending = targets.Count(i => i.NeedsWork);
        IssueCount = Items.Count(i => i.IsRepair && i.NeedsWork);

        UpdateCategories();

        var hasWork = pending > 0 || IssueCount > 0;
        CanOptimize = IsIdle && hasWork;
        CanRestore = IsIdle && Items.Any(i => i.HasBackup);
        OptimizeButtonText = !IsLoading && !hasWork && targets.Count > 0 ? "已全部优化" : "一键优化";

        if (IsLoading)
        {
            (HeroTitle, HeroSubtitle, HeroGlyph, HeroKind) = ("正在检测", "正在读取当前的系统配置…", "\uE9D9", BadgeKind.Neutral);
            return;
        }

        if (targets.Count == 0)
        {
            (HeroTitle, HeroSubtitle, HeroGlyph, HeroKind) = ("没有选中的优化项", "在“优化项目”里勾选想要包含在一键优化中的项目。", "\uE946", BadgeKind.Neutral);
            return;
        }

        if (pending == 0 && IssueCount == 0)
        {
            var subtitle = IsRebootPending
                ? $"{done} 项优化已全部写入，其中部分需要重启 Windows 后才生效。"
                : $"{done} 项优化全部生效。可以随时关闭优化，还原为原来的配置。";
            (HeroTitle, HeroSubtitle, HeroGlyph, HeroKind) = ("已优化", subtitle, "\uE930", BadgeKind.Success);
            return;
        }

        if (done == 0)
        {
            var subtitle = IssueCount > 0
                ? $"{pending} 项推荐优化尚未应用，另有 {IssueCount} 项负优化配置需要修复。"
                : $"{pending} 项推荐优化尚未应用。一键应用经论文验证的调优基线，随时可以还原。";
            (HeroTitle, HeroSubtitle, HeroGlyph, HeroKind) = ("尚未优化", subtitle, "\uE945", BadgeKind.Attention);
            return;
        }

        var remaining = pending > 0 ? $"还有 {pending} 项可以应用" : "所有优化都已生效";
        var issues = IssueCount > 0 ? $"，另有 {IssueCount} 项负优化配置需要修复" : string.Empty;
        (HeroTitle, HeroSubtitle, HeroGlyph, HeroKind) = ($"已优化 {done} / {targets.Count} 项", $"{remaining}{issues}。", "\uE945", BadgeKind.Caution);
    }

    private void UpdateCategories()
    {
        var categories = new[] { TweakCategory.DisplayInput, TweakCategory.Kernel, TweakCategory.Network, TweakCategory.Power };
        for (var index = 0; index < categories.Length; index++)
        {
            var summary = Categories[index];
            // 与主页的总数口径一致：只统计纳入一键优化的项；没纳入但已经开着的可选项也算进来。
            var applicable = Items
                .Where(i => i.IsOptimization
                    && i.Descriptor.Category == categories[index]
                    && i.IsApplicable
                    && (i.IsIncluded || i.State == TweakState.Optimized))
                .ToList();
            var done = applicable.Count(i => i.State == TweakState.Optimized);
            if (IsLoading)
            {
                (summary.Text, summary.Fraction, summary.Kind) = ("检测中…", 0, BadgeKind.Neutral);
            }
            else if (applicable.Count == 0)
            {
                (summary.Text, summary.Fraction, summary.Kind) = ("本机不适用", 0, BadgeKind.Neutral);
            }
            else
            {
                summary.Text = $"{done} / {applicable.Count} 项已优化";
                summary.Fraction = 100.0 * done / applicable.Count;
                summary.Kind = done == applicable.Count ? BadgeKind.Success : BadgeKind.Neutral;
            }
        }

        var repairs = Categories[^1];
        var unknown = Items.Count(i => i.IsRepair && i.State == TweakState.Unknown);
        if (IsLoading)
        {
            (repairs.Text, repairs.Fraction, repairs.Kind) = ("检测中…", 0, BadgeKind.Neutral);
        }
        else if (IssueCount > 0)
        {
            // 有问题时进度条清空：满格的蓝条读起来像“一切正常”。
            (repairs.Text, repairs.Fraction, repairs.Kind) = ($"发现 {IssueCount} 项负优化", 0, BadgeKind.Critical);
        }
        else if (unknown > 0)
        {
            (repairs.Text, repairs.Fraction, repairs.Kind) = ($"未发现问题（{unknown} 项需管理员权限才能检测）", 100, BadgeKind.Neutral);
        }
        else
        {
            (repairs.Text, repairs.Fraction, repairs.Kind) = ("未发现负优化配置", 100, BadgeKind.Success);
        }
    }

    private async Task UpdateNetworkSummaryAsync()
    {
        NetworkState state;
        try
        {
            state = await Task.Run(() => _runtime.Engine.Services.Network.GetStateAsync());
        }
        catch (Exception)
        {
            (NetworkTile.Title, NetworkTile.Subtitle) = ("无法检测网络", "网络状态探测失败");
            return;
        }

        var active = state.Adapters.FirstOrDefault(a => a.IsUp) ?? state.Adapters.FirstOrDefault();
        if (active is null)
        {
            (NetworkTile.Title, NetworkTile.Subtitle, NetworkTile.Glyph) = ("未发现网卡", "没有已启用的物理网卡","\uE774");
        }
        else
        {
            NetworkTile.Glyph = active.IsWireless ?"\uE701" : "\uE839";
            // 网卡名本身就叫“以太网”时不再重复前缀。
            var label = string.Equals(active.Name, active.KindLabel, StringComparison.OrdinalIgnoreCase)
                ? active.Name
                : $"{active.KindLabel} · {active.Name}";
            NetworkTile.Title = active.IsUp ? label : $"{label}（未连接）";
            NetworkTile.Subtitle = active.IsWireless
                ? "无线连接，优先标记收益最大"
                : "有线连接，延迟最稳定";
        }

        var wireless = active?.IsWireless ?? false;
        ResearchFigures = ResearchFigure.For(_runtime.System.IsWindows11, wireless);
        ResearchCaption =
            $"以上为论文在“{_runtime.System.OsName} · {(wireless ? "拥塞 Wi-Fi" : "有线以太网")} · MC 1.8.9”条件下的离散事件蒙特卡洛仿真结果（N = 100,000），"
            + "对比的是系统默认配置与完整的科学调优基线（保留 VBS）。这是模型推算，不是本机实测，实际效果取决于你的硬件与网络。";
    }

    private void UpdateTimerText()
    {
        if (TimerResolution.Query() is not { } info)
        {
            (TimerTile.Title, TimerTile.Subtitle, TimerDescription) = ("不可用", "无法读取时钟分辨率", "无法读取系统时钟分辨率。");
            return;
        }

        TimerTile.Title = string.Create(CultureInfo.InvariantCulture, $"{info.CurrentMs:0.000} ms");
        TimerTile.Subtitle = _timerHolder.IsActive
            ? string.Create(CultureInfo.InvariantCulture, $"本程序正在保持 {info.FinestMs:0.###} ms")
            : string.Create(CultureInfo.InvariantCulture, $"系统当前值，最高可达 {info.FinestMs:0.###} ms");
        TimerDescription = string.Create(
            CultureInfo.InvariantCulture,
            $"系统当前时钟分辨率：{info.CurrentMs:0.000} ms（硬件最高 {info.FinestMs:0.###} ms，默认 {info.CoarsestMs:0.###} ms）");
    }
}

/// <summary>论文表 2 中的一项指标（默认配置 → 科学调优）。</summary>
public sealed partial class ResearchFigure(string name, string before, string after, string note)
{
    public string Name { get; } = name;

    public string Before { get; } = before;

    public string After { get; } = after;

    public string Note { get; } = note;

    /// <summary>
    /// 论文表 2（MC 1.8.9）。Windows 10 取 P1 → P3；Windows 11 取 P4 → P6b（保留 VBS/HVCI）。
    /// </summary>
    public static List<ResearchFigure> For(bool isWindows11, bool wireless) => (isWindows11, wireless) switch
    {
        (false, false) =>
        [
            new("本地平均延迟", "24.10 ms", "8.73 ms", "点击到发包"),
            new("本地 P99 延迟", "35.45 ms", "12.02 ms", "最差 1% 的情况"),
            new("横移吞刀率", "5.80%", "0.70%", "打出粒子却不掉血"),
            new("对刀先手率", "49.8%", "67.7%", "对阵默认配置的对手"),
        ],
        (true, false) =>
        [
            new("本地平均延迟", "26.16 ms", "8.90 ms", "点击到发包"),
            new("本地 P99 延迟", "42.49 ms", "11.84 ms", "最差 1% 的情况"),
            new("横移吞刀率", "6.86%", "0.71%", "打出粒子却不掉血"),
            new("对刀先手率", "47.6%", "67.4%", "对阵默认配置的对手"),
        ],
        (false, true) =>
        [
            new("本地平均延迟", "33.54 ms", "10.03 ms", "点击到发包"),
            new("本地 P99 延迟", "70.84 ms", "14.89 ms", "最差 1% 的情况"),
            new("横移吞刀率", "8.35%", "1.22%", "打出粒子却不掉血"),
            new("对刀先手率", "49.9%", "75.1%", "对阵默认配置的对手"),
        ],
        _ =>
        [
            new("本地平均延迟", "35.61 ms", "10.20 ms", "点击到发包"),
            new("本地 P99 延迟", "73.90 ms", "14.61 ms", "最差 1% 的情况"),
            new("横移吞刀率", "9.58%", "1.24%", "打出粒子却不掉血"),
            new("对刀先手率", "47.7%", "74.9%", "对阵默认配置的对手"),
        ],
    };
}
