using System.ComponentModel;
using CrispsOptimizer.Core.Engine;
using CrispsOptimizer.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;

namespace CrispsOptimizer.Pages;

/// <summary>体检报告里的一行。</summary>
public sealed partial class AuditRowViewModel(AuditItem item)
{
    public string Name { get; } = item.Name;

    public string Value { get; } = item.Value;

    public string? Note { get; } = item.Note;

    public bool HasNote { get; } = !string.IsNullOrEmpty(item.Note);

    /// <summary>纯参考信息不挂徽标，让需要注意的行更显眼。</summary>
    public bool ShowBadge { get; } = item.Verdict != AuditVerdict.Info;

    public string Glyph { get; } = item.Verdict switch
    {
        AuditVerdict.Good => "\uE73E",
        AuditVerdict.Improvable => "\uE74A",
        AuditVerdict.Harmful => "\uE7BA",
        AuditVerdict.Placebo => "\uE738",
        AuditVerdict.Unknown => "\uE897",
        _ => "\uE946",
    };

    public BadgeKind Kind { get; } = item.Verdict switch
    {
        AuditVerdict.Good => BadgeKind.Success,
        AuditVerdict.Improvable => BadgeKind.Caution,
        AuditVerdict.Harmful => BadgeKind.Critical,
        _ => BadgeKind.Neutral,
    };

    public string VerdictText { get; } = item.Verdict switch
    {
        AuditVerdict.Good => "推荐状态",
        AuditVerdict.Improvable => "可优化",
        AuditVerdict.Harmful => "负优化",
        AuditVerdict.Placebo => "安慰剂",
        AuditVerdict.Unknown => "无法检测",
        _ => "参考信息",
    };
}

public sealed partial class AuditSectionViewModel(AuditSection section)
{
    public string Title { get; } = section.Title;

    public IReadOnlyList<AuditRowViewModel> Rows { get; } = section.Items.Select(i => new AuditRowViewModel(i)).ToList();
}

public sealed partial class AuditPage : Page, INotifyPropertyChanged
{
    private AuditReport? _report;
    private bool _isWorking;
    private IReadOnlyList<AuditSectionViewModel> _sections = new List<AuditSectionViewModel>();

    public AuditPage()
    {
        ViewModel = App.Current.ViewModel;
        InitializeComponent();

        // 其它页面改动了系统（或重新检测）之后，下次进入本页时重新生成报告。
        ViewModel.StatusesChanged += (_, _) => _report = null;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public MainViewModel ViewModel { get; }

    public IReadOnlyList<AuditSectionViewModel> Sections
    {
        get => _sections;
        private set
        {
            _sections = value;
            Raise(nameof(Sections));
        }
    }

    public bool IsWorking
    {
        get => _isWorking;
        private set
        {
            _isWorking = value;
            Raise(nameof(IsWorking));
        }
    }

    public bool HasReport => _report is not null && !_isWorking;

    public string Headline
    {
        get
        {
            if (_report is null)
            {
                return string.Empty;
            }

            var harmful = _report.Count(AuditVerdict.Harmful);
            var improvable = _report.Count(AuditVerdict.Improvable);
            if (harmful > 0)
            {
                return $"发现 {harmful} 项负优化配置，建议在“优化项目”里修复。";
            }

            return improvable > 0
                ? $"没有发现负优化配置；有 {improvable} 处设置仍是 Windows 默认值，可以通过优化改善。"
                : "没有发现负优化配置，各项推荐设置均已生效。";
        }
    }

    public string GoodText => $"推荐状态 {_report?.Count(AuditVerdict.Good) ?? 0}";

    public string ImprovableText => $"可优化 {_report?.Count(AuditVerdict.Improvable) ?? 0}";

    public string HarmfulText => $"负优化 {_report?.Count(AuditVerdict.Harmful) ?? 0}";

    public string PlaceboText => $"安慰剂 {_report?.Count(AuditVerdict.Placebo) ?? 0}";

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (_report is null)
        {
            await BuildAsync(refresh: false);
        }
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await BuildAsync(refresh: true);

    private async void OnCopyClick(object sender, RoutedEventArgs e)
    {
        if (_report is null)
        {
            return;
        }

        var package = new DataPackage();
        package.SetText(_report.ToText());
        Clipboard.SetContent(package);

        CopyLabel.Text = "已复制";
        await Task.Delay(1500);
        CopyLabel.Text = "复制报告";
    }

    private async Task BuildAsync(bool refresh)
    {
        if (IsWorking)
        {
            return;
        }

        IsWorking = true;
        RaiseSummary();
        try
        {
            // 首次检测还没结束时，等它完成再生成报告。
            while (ViewModel.IsLoading)
            {
                await Task.Delay(150);
            }

            if (refresh)
            {
                await ViewModel.RefreshAsync();
            }

            var statuses = ViewModel.Statuses;
            var report = await Task.Run(() => ViewModel.Runtime.Audit.RunAsync(statuses));
            Sections = report.Sections.Select(s => new AuditSectionViewModel(s)).ToList();
            _report = report;
        }
        catch (Exception ex)
        {
            ViewModel.Runtime.Log.Write(LogLevel.Error, $"生成体检报告失败：{ex.Message}");
        }
        finally
        {
            IsWorking = false;
            RaiseSummary();
        }
    }

    private void RaiseSummary()
    {
        Raise(nameof(HasReport));
        Raise(nameof(Headline));
        Raise(nameof(GoodText));
        Raise(nameof(ImprovableText));
        Raise(nameof(HarmfulText));
        Raise(nameof(PlaceboText));
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
