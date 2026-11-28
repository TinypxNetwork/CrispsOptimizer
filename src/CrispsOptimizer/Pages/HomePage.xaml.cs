using CrispsOptimizer.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CrispsOptimizer.Pages;

public sealed partial class HomePage : Page
{
    public HomePage()
    {
        ViewModel = App.Current.ViewModel;
        InitializeComponent();
    }

    public MainViewModel ViewModel { get; }

    private async void OnOptimizeClick(object sender, RoutedEventArgs e) => await ViewModel.OptimizeAllAsync();

    private async void OnRestoreClick(object sender, RoutedEventArgs e) => await ViewModel.RestoreAllAsync();

    private async void OnElevateClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Dialogs is { } dialogs)
        {
            await dialogs.ShowElevationRequiredAsync();
        }
    }

    private async void OnRestartClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Dialogs is not { } dialogs)
        {
            return;
        }

        var confirmed = await dialogs.ConfirmAsync(
            "立即重启 Windows？",
            "请先保存其它程序里未保存的工作。电脑将立即重新启动。",
            "立即重启",
            destructive: true);
        if (confirmed)
        {
            await ViewModel.RestartWindowsAsync();
        }
    }

    private void OnViewTweaksClick(object sender, RoutedEventArgs e) => App.Current.Window.NavigateTo("tweaks");

    private async void OnReportDetailsClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.LastReport is { } report && ViewModel.Dialogs is { } dialogs)
        {
            await dialogs.ShowReportAsync(report);
        }
    }

    private void OnReportBarClosed(InfoBar sender, InfoBarClosedEventArgs args) => ViewModel.LastReport = null;
}
