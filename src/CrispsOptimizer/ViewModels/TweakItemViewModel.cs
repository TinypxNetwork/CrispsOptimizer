using CommunityToolkit.Mvvm.ComponentModel;
using CrispsOptimizer.Core.Tweaks;

namespace CrispsOptimizer.ViewModels;

/// <summary>状态徽标的配色种类。</summary>
public enum BadgeKind
{
    Neutral,
    Success,
    Caution,
    Critical,
    Attention,
}

/// <summary>状态详情中的一行。</summary>
public sealed partial class DetailRow(string label, string value, bool? ok)
{
    public string Label { get; } = label;

    public string Value { get; } = value;

    /// <summary>√ / × / ·（仅供参考）。</summary>
    public string Glyph { get; } = ok switch { true => "\uE73E", false => "\uE711", _ => "\uE915" };

    public BadgeKind Kind { get; } = ok switch { true => BadgeKind.Success, false => BadgeKind.Caution, _ => BadgeKind.Neutral };
}

/// <summary>
/// “优化项目”页中的一项。开关直接代表系统的真实状态：打开 = 应用优化，关闭 = 还原。
/// </summary>
public sealed partial class TweakItemViewModel : ObservableObject
{
    private readonly MainViewModel _owner;
    private bool _syncing;
    private bool _isOn;
    private bool _isIncluded;

    public TweakItemViewModel(MainViewModel owner, ITweak tweak, bool isIncluded)
    {
        _owner = owner;
        Tweak = tweak;
        _isIncluded = isIncluded;
        Changes = tweak.Descriptor.Changes.ToList();
    }

    public ITweak Tweak { get; }

    public TweakDescriptor Descriptor => Tweak.Descriptor;

    public string Title => Descriptor.Title;

    public string Summary => Descriptor.Summary;

    public string Mechanism => Descriptor.Mechanism;

    public string Reference => Descriptor.Reference;

    public IReadOnlyList<string> Changes { get; }

    public string? Caution => Descriptor.Caution;

    public bool HasCaution => !string.IsNullOrEmpty(Descriptor.Caution);

    public bool IsRepair => Descriptor.Kind == TweakKind.Repair;

    public bool IsOptimization => !IsRepair;

    public bool RequiresReboot => Descriptor.RequiresReboot;

    public bool RestartsNetwork => Descriptor.RestartsNetwork;

    public bool IsWindows11Only => Descriptor.Windows11Only;

    public bool IsOptional => IsOptimization && Descriptor.Tier == TweakTier.Optional;

    public string Glyph => Descriptor.Id switch
    {
        TweakCatalog.Ids.OpenGlDxgi => "\uE7F4",
        TweakCatalog.Ids.WindowedOptimizations => "\uE737",
        TweakCatalog.Ids.MouseAcceleration => "\uE962",
        TweakCatalog.Ids.GlobalTimerResolution => "\uE916",
        TweakCatalog.Ids.NetworkThrottling => "\uE9E9",
        TweakCatalog.Ids.SystemResponsiveness => "\uE950",
        TweakCatalog.Ids.DynamicTick => "\uE823",
        TweakCatalog.Ids.Rsc => "\uE896",
        TweakCatalog.Ids.InterruptModeration => "\uE945",
        TweakCatalog.Ids.Eee => "\uE839",
        TweakCatalog.Ids.QosDscp => "\uE701",
        TweakCatalog.Ids.PowerPlan => "\uEC4A",
        TweakCatalog.Ids.UsbSuspend => "\uE88E",
        TweakCatalog.Ids.RepairHpet => "\uE916",
        TweakCatalog.Ids.RepairAutoTuning => "\uE774",
        TweakCatalog.Ids.RepairBbr2Loopback => "\uE8AB",
        TweakCatalog.Ids.RepairRss => "\uE9D2",
        TweakCatalog.Ids.RepairMouseQueue => "\uE962",
        _ => "\uE713",
    };

    /// <summary>论文评级，如“显著正向”。</summary>
    public string RatingText => Descriptor.Rating switch
    {
        ImpactRating.Significant => "显著正向",
        ImpactRating.Moderate => "温和正向",
        ImpactRating.Minor => "微弱正向",
        _ => "负优化修复",
    };

    public string EffectText => Descriptor.ExpectedEffect;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsApplicable), nameof(CanToggle), nameof(ShowRepairButton), nameof(ShowHealthy), nameof(ShowUndoRepair), nameof(NeedsWork))]
    public partial TweakState State { get; set; } = TweakState.Unknown;

    [ObservableProperty]
    public partial string StatusText { get; set; } = "正在检测…";

    [ObservableProperty]
    public partial string BadgeText { get; set; } = "检测中";

    [ObservableProperty]
    public partial BadgeKind Badge { get; set; } = BadgeKind.Neutral;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUndoRepair), nameof(BackupText))]
    public partial bool HasBackup { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<DetailRow> Details { get; set; } = new List<DetailRow>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggle), nameof(CanAct))]
    public partial bool IsEnabled { get; set; }

    public bool IsApplicable => State is not (TweakState.NotApplicable or TweakState.Unknown);

    /// <summary>尚未达到优化状态（用于统计待处理项）。</summary>
    public bool NeedsWork => State is TweakState.NotOptimized or TweakState.Partial;

    public bool CanToggle => IsEnabled && IsApplicable;

    public bool CanAct => IsEnabled;

    /// <summary>修复项：检测到问题时显示“修复”按钮。</summary>
    public bool ShowRepairButton => IsRepair && NeedsWork;

    /// <summary>修复项：没有问题且不是本程序修过的，显示“未发现问题”。</summary>
    public bool ShowHealthy => IsRepair && State == TweakState.Optimized;

    /// <summary>修复项：本程序修过，可以撤销。</summary>
    public bool ShowUndoRepair => IsRepair && HasBackup;

    public string BackupText => HasBackup
        ? "已保存原始配置，关闭后将精确还原。"
        : "没有本项的备份：关闭时将改回 Windows 默认值。";

    /// <summary>开关状态。用户拨动时触发应用 / 还原；程序同步状态时不触发。</summary>
    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value)
            {
                return;
            }

            _isOn = value;
            OnPropertyChanged();
            if (!_syncing)
            {
                _owner.OnToggleRequested(this, value);
            }
        }
    }

    /// <summary>是否包含在“一键优化”中。</summary>
    public bool IsIncluded
    {
        get => _isIncluded;
        set
        {
            if (SetProperty(ref _isIncluded, value) && !_syncing)
            {
                _owner.OnIncludedChanged(this, value);
            }
        }
    }

    /// <summary>用检测结果刷新显示（不会触发任何系统修改）。</summary>
    public void Sync(TweakStatus status, bool hasBackup, bool rebootPending)
    {
        _syncing = true;
        try
        {
            State = status.State;
            StatusText = status.Summary;
            HasBackup = hasBackup;
            Details = status.Details.Select(d => new DetailRow(d.Label, d.Value, d.Ok)).ToList();

            // 只有完全达标才显示为“开”。“部分优化”显示为“关”：拨到“开”即补齐剩余部分。
            IsOn = status.State == TweakState.Optimized;
            (BadgeText, Badge) = Describe(status.State, hasBackup, rebootPending);
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>操作失败或被取消后，把开关拨回系统的真实状态。</summary>
    public void RevertToggle()
    {
        _syncing = true;
        try
        {
            IsOn = State == TweakState.Optimized;
        }
        finally
        {
            _syncing = false;
        }
    }

    private (string Text, BadgeKind Kind) Describe(TweakState state, bool hasBackup, bool rebootPending)
    {
        // 需要重启的项刚被改过：值已写入，但要等下次重启才真正生效。
        var awaitingReboot = rebootPending && Descriptor.RequiresReboot && hasBackup;

        if (IsRepair)
        {
            return state switch
            {
                TweakState.Optimized when awaitingReboot => ("已修复 · 待重启", BadgeKind.Attention),
                TweakState.Optimized when hasBackup => ("已修复", BadgeKind.Success),
                TweakState.Optimized => ("未发现问题", BadgeKind.Success),
                TweakState.NotOptimized or TweakState.Partial => ("发现问题", BadgeKind.Critical),
                TweakState.NotApplicable => ("不适用", BadgeKind.Neutral),
                _ => ("无法检测", BadgeKind.Neutral),
            };
        }

        return state switch
        {
            TweakState.Optimized when awaitingReboot => ("待重启生效", BadgeKind.Attention),
            TweakState.Optimized => ("已优化", BadgeKind.Success),
            TweakState.Partial => ("部分优化", BadgeKind.Caution),
            TweakState.NotOptimized => ("未优化", BadgeKind.Neutral),
            TweakState.NotApplicable => ("不适用", BadgeKind.Neutral),
            _ => ("无法检测", BadgeKind.Neutral),
        };
    }
}

/// <summary>“优化项目”页中的一个分组。</summary>
public sealed partial class TweakGroupViewModel(string title, string description, IReadOnlyList<TweakItemViewModel> items)
{
    public string Title { get; } = title;

    public string Description { get; } = description;

    public IReadOnlyList<TweakItemViewModel> Items { get; } = items;
}

/// <summary>主页上的一张系统摘要卡片。</summary>
public sealed partial class SummaryTileViewModel(string caption, string glyph) : ObservableObject
{
    public string Caption { get; } = caption;

    [ObservableProperty]
    public partial string Glyph { get; set; } = glyph;

    [ObservableProperty]
    public partial string Title { get; set; } = "—";

    [ObservableProperty]
    public partial string Subtitle { get; set; } = string.Empty;
}

/// <summary>主页上某一类优化的进度。</summary>
public sealed partial class CategorySummaryViewModel(string title, string glyph) : ObservableObject
{
    public string Title { get; } = title;

    public string Glyph { get; } = glyph;

    [ObservableProperty]
    public partial string Text { get; set; } = "—";

    [ObservableProperty]
    public partial double Fraction { get; set; }

    [ObservableProperty]
    public partial BadgeKind Kind { get; set; } = BadgeKind.Neutral;
}
