using CrispsOptimizer.Core.Engine;
using CrispsOptimizer.Pages;
using CrispsOptimizer.ViewModels;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;

namespace CrispsOptimizer;

public sealed partial class MainWindow : Window, IDialogService
{
    private readonly MainViewModel _viewModel;
    private readonly SemaphoreSlim _dialogGate = new(1, 1);

    public MainWindow(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        if (_viewModel.IsDemo)
        {
            AppTitleBar.Subtitle = "演示模式 · 不会修改系统";
        }
        else if (_viewModel.IsReadOnly)
        {
            AppTitleBar.Subtitle = "Minecraft Java 版 · 只读模式";
        }

        // 正在修改系统时不允许关窗：中途退出会把设置停在半途（原始配置已备份，但需要再还原一次）。
        AppWindow.Closing += OnWindowClosing;

        ApplyBackdrop();
        ApplyTheme();
        _viewModel.ThemeChanged += (_, _) => ApplyTheme();
        PlaceWindow();

        NavigateTo(Program.GetArgumentValue("--page") ?? "home");
    }

    /// <summary>切换到指定页面（home / tweaks / audit / settings），并同步导航栏的选中项。</summary>
    public void NavigateTo(string tag)
    {
        if (string.Equals(tag, "settings", StringComparison.OrdinalIgnoreCase))
        {
            Navigation.SelectedItem = Navigation.SettingsItem;
            return;
        }

        var item = Navigation.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            ?? Navigation.MenuItems.OfType<NavigationViewItem>().First();
        Navigation.SelectedItem = item;
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var page = args.IsSettingsSelected
            ? typeof(SettingsPage)
            : (args.SelectedItem as NavigationViewItem)?.Tag switch
            {
                "tweaks" => typeof(TweaksPage),
                "audit" => typeof(AuditPage),
                _ => typeof(HomePage),
            };

        if (ContentFrame.CurrentSourcePageType != page)
        {
            ContentFrame.Navigate(page, null, new EntranceNavigationTransitionInfo());
        }
    }

    private void OnPaneToggleRequested(TitleBar sender, object args) =>
        Navigation.IsPaneOpen = !Navigation.IsPaneOpen;

    private async void OnWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_viewModel.IsBusy)
        {
            return;
        }

        args.Cancel = true;
        await ShowMessageAsync("操作还在进行", "正在应用或还原设置，请等它完成后再关闭窗口。");
    }

    private void ApplyBackdrop()
    {
        // Windows 11 用 Mica；Windows 10 不支持 Mica，退回到纯色的页面背景。
        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop();
        }
        else
        {
            RootGrid.Background = (Brush)Application.Current.Resources["ApplicationPageBackgroundThemeBrush"];
        }
    }

    private void ApplyTheme()
    {
        // --theme light|dark：只对本次运行生效的覆盖（不写入设置），便于截图与排查主题问题。
        var selected = Program.GetArgumentValue("--theme") is { Length: > 0 } overrideTheme
            ? char.ToUpperInvariant(overrideTheme[0]) + overrideTheme[1..].ToLowerInvariant()
            : _viewModel.Theme;
        var theme = selected switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        RootGrid.RequestedTheme = theme;
        AppWindow.TitleBar.PreferredTheme = theme switch
        {
            ElementTheme.Light => TitleBarTheme.Light,
            ElementTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
    }

    private void PlaceWindow()
    {
        var scale = WindowNative.GetScale(WinRT.Interop.WindowNative.GetWindowHandle(this));
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        var width = Math.Min((int)(1180 * scale), area.Width);
        var height = Math.Min((int)(820 * scale), area.Height);
        AppWindow.MoveAndResize(new RectInt32(
            area.X + ((area.Width - width) / 2),
            area.Y + ((area.Height - height) / 2),
            width,
            height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(720 * scale);
            presenter.PreferredMinimumHeight = (int)(540 * scale);
        }
    }

    // ------------------------------------------------------------------ 对话框

    public Task ShowElevationRequiredAsync() => ShowAsync(async () =>
    {
        var dialog = CreateDialog("需要管理员权限");
        dialog.Content = Paragraph("修改网卡、注册表和启动配置需要管理员权限。当前是只读模式，只能查看检测结果。\n\n以管理员身份重新启动后即可应用或还原优化。");
        dialog.PrimaryButtonText = "以管理员身份重新启动";
        dialog.CloseButtonText = "取消";
        dialog.DefaultButton = ContentDialogButton.Primary;

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && Program.TryRestartElevated())
        {
            Close();
        }
    });

    public async Task<bool> ConfirmOptimizeAsync(IReadOnlyList<TweakItemViewModel> plan)
    {
        var confirmed = false;
        await ShowAsync(async () =>
        {
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(Paragraph($"将应用下列 {plan.Count} 项设置。每一项的原始配置都会先保存，之后可以用“关闭优化”精确还原。"));
            panel.Children.Add(ScrollList(BulletList(plan.Select(i => i.IsRepair ? $"修复：{i.Title}" : i.Title))));

            var notes = new List<string>();
            if (plan.Any(i => i.RestartsNetwork))
            {
                notes.Add("过程中网卡会重启，网络将中断几秒钟。请先退出正在联机的游戏。");
            }

            var reboot = plan.Count(i => i.RequiresReboot);
            if (reboot > 0)
            {
                notes.Add($"其中 {reboot} 项需要重启 Windows 后才生效。");
            }

            if (plan.Any(i => i.Descriptor.Id == Core.Tweaks.TweakCatalog.Ids.MouseAcceleration))
            {
                notes.Add("关闭鼠标加速后，桌面上的光标手感会有变化。");
            }

            if (notes.Count > 0)
            {
                panel.Children.Add(Notes(notes));
            }

            var dialog = CreateDialog("开始一键优化？");
            dialog.Content = panel;
            dialog.PrimaryButtonText = "开始优化";
            dialog.CloseButtonText = "取消";
            dialog.DefaultButton = ContentDialogButton.Primary;
            confirmed = await dialog.ShowAsync() == ContentDialogResult.Primary;
        });
        return confirmed;
    }

    public async Task<bool?> ConfirmRestoreAsync(IReadOnlyList<TweakItemViewModel> optimizations, IReadOnlyList<TweakItemViewModel> repairs)
    {
        bool? result = null;
        await ShowAsync(async () =>
        {
            var panel = new StackPanel { Spacing = 12 };
            var all = optimizations.Concat(repairs).ToList();
            panel.Children.Add(Paragraph(optimizations.Count > 0
                ? $"将把下列 {optimizations.Count} 项设置还原为优化之前的原始配置。"
                : "没有需要还原的优化项。"));
            if (optimizations.Count > 0)
            {
                panel.Children.Add(ScrollList(BulletList(optimizations.Select(i => i.Title))));
            }

            CheckBox? includeRepairs = null;
            if (repairs.Count > 0)
            {
                includeRepairs = new CheckBox
                {
                    IsChecked = true,
                    Content = new TextBlock
                    {
                        Text = $"同时撤销 {repairs.Count} 项负优化修复（{string.Join("、", repairs.Select(r => r.Title))}），恢复到完全原始的状态",
                        TextWrapping = TextWrapping.Wrap,
                    },
                };
                panel.Children.Add(includeRepairs);
                panel.Children.Add(Caption("取消勾选可以保留这些修复：它们只是把被改坏的设置改回 Windows 默认值。"));
            }

            var notes = new List<string>();
            if (all.Any(i => i.RestartsNetwork))
            {
                notes.Add("过程中网卡会重启，网络将中断几秒钟。");
            }

            if (all.Any(i => i.RequiresReboot))
            {
                notes.Add("部分设置需要重启 Windows 后才完全还原。");
            }

            if (notes.Count > 0)
            {
                panel.Children.Add(Notes(notes));
            }

            var dialog = CreateDialog("关闭优化并还原？");
            dialog.Content = panel;
            dialog.PrimaryButtonText = "还原";
            dialog.CloseButtonText = "取消";
            dialog.DefaultButton = ContentDialogButton.Primary;
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                result = includeRepairs?.IsChecked ?? true;
            }
        });
        return result;
    }

    public async Task<bool> ConfirmAsync(string title, string message, string primaryText, bool destructive = false)
    {
        var confirmed = false;
        await ShowAsync(async () =>
        {
            var dialog = CreateDialog(title);
            dialog.Content = Scroll(Paragraph(message));
            dialog.PrimaryButtonText = primaryText;
            dialog.CloseButtonText = "取消";

            // 有破坏性的操作把“取消”设为默认按钮，避免一路回车误触。
            dialog.DefaultButton = destructive ? ContentDialogButton.Close : ContentDialogButton.Primary;
            confirmed = await dialog.ShowAsync() == ContentDialogResult.Primary;
        });
        return confirmed;
    }

    public Task ShowMessageAsync(string title, string message) => ShowAsync(async () =>
    {
        var dialog = CreateDialog(title);
        dialog.Content = Scroll(Paragraph(message));
        dialog.CloseButtonText = "知道了";
        dialog.DefaultButton = ContentDialogButton.Close;
        await dialog.ShowAsync();
    });

    public Task ShowReportAsync(OperationReport report) => ShowAsync(async () =>
    {
        var panel = new StackPanel { Spacing = 10 };
        foreach (var result in report.Results)
        {
            var (glyph, brushKey) = result.Outcome switch
            {
                TweakOutcome.Applied or TweakOutcome.Restored or TweakOutcome.ResetToDefault => ("\uE73E", "SystemFillColorSuccessBrush"),
                TweakOutcome.Failed => ("\uEA39", "SystemFillColorCriticalBrush"),
                _ => ("\uE915", "TextFillColorTertiaryBrush"),
            };

            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new FontIcon
            {
                Glyph = glyph,
                FontSize = 14,
                Margin = new Thickness(0, 3, 0, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Foreground = ThemeBrush(brushKey),
            });

            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = result.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            text.Children.Add(Caption(result.Message));
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            panel.Children.Add(row);
        }

        if (report.Warnings.Count > 0)
        {
            panel.Children.Add(Notes(report.Warnings));
        }

        var dialog = CreateDialog("操作详情");
        dialog.Content = Scroll(panel);
        dialog.CloseButtonText = "关闭";
        dialog.DefaultButton = ContentDialogButton.Close;
        await dialog.ShowAsync();
    });

    /// <summary>同一时刻只能有一个 ContentDialog 打开，这里把所有对话框排成队。</summary>
    private async Task ShowAsync(Func<Task> show)
    {
        await _dialogGate.WaitAsync();
        try
        {
            await show();
        }
        finally
        {
            _dialogGate.Release();
        }
    }

    private ContentDialog CreateDialog(string title) => new()
    {
        Title = title,
        XamlRoot = RootGrid.XamlRoot,
        RequestedTheme = RootGrid.ActualTheme,
    };

    private Brush ThemeBrush(string key)
    {
        // 按窗口当前实际主题取色，保证对话框里的图标颜色与主题一致。
        var themeKey = RootGrid.ActualTheme == ElementTheme.Light ? "Light" : "Dark";
        if (Application.Current.Resources.ThemeDictionaries.TryGetValue(themeKey, out var dictionary)
            && dictionary is ResourceDictionary themed
            && themed.TryGetValue(key, out var brush)
            && brush is Brush themedBrush)
        {
            return themedBrush;
        }

        return (Brush)Application.Current.Resources[key];
    }

    private static TextBlock Paragraph(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
    };

    private static TextBlock Caption(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Style = (Style)Application.Current.Resources["SecondaryTextStyle"],
    };

    private static StackPanel BulletList(IEnumerable<string> lines)
    {
        var list = new StackPanel { Spacing = 4, Margin = new Thickness(4, 0, 0, 0) };
        foreach (var line in lines)
        {
            list.Children.Add(new TextBlock { Text = "•  " + line, TextWrapping = TextWrapping.Wrap });
        }

        return list;
    }

    private static InfoBar Notes(IEnumerable<string> lines) => new()
    {
        IsOpen = true,
        IsClosable = false,
        Severity = InfoBarSeverity.Informational,
        Message = string.Join("\n", lines),
    };

    /// <summary>
    /// 只让项目清单滚动：清单再长，下面的勾选项和注意事项也始终留在对话框里看得见。
    /// </summary>
    private static ScrollViewer ScrollList(UIElement list) => new()
    {
        Content = list,
        MaxHeight = 236,
        MinWidth = 380,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Padding = new Thickness(0, 0, 12, 0),
    };

    private static ScrollViewer Scroll(UIElement content) => new()
    {
        Content = content,
        MaxHeight = 420,
        MinWidth = 380,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Padding = new Thickness(0, 0, 12, 0),
    };
}
