using CrispsOptimizer.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CrispsOptimizer.Pages;

public sealed partial class TweaksPage : Page
{
    public TweaksPage()
    {
        ViewModel = App.Current.ViewModel;
        InitializeComponent();
    }

    public MainViewModel ViewModel { get; }

    /// <summary>关于全屏模式的建议，取决于显卡能否把 OpenGL 桥接到 DXGI。</summary>
    public string FullscreenAdvice => ViewModel.Machine.HasNvidiaGpu
        ? "显示模式：开启“OpenGL 呈现挂接 DXGI 交换链”后，窗口化和无边框模式也能获得接近独占全屏的显示延迟；没有开启时，请在游戏内按 F11 使用独占全屏。"
        : "显示模式：本机没有 NVIDIA 显卡，无法把 OpenGL 桥接到 DXGI 交换链。请在游戏内按 F11 使用独占全屏，否则窗口化画面会被桌面合成多延迟 1～3 帧。";

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private async void OnElevateClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Dialogs is { } dialogs)
        {
            await dialogs.ShowElevationRequiredAsync();
        }
    }

    private async void OnRepairClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is TweakItemViewModel item)
        {
            await ViewModel.RepairAsync(item);
        }
    }

    private async void OnUndoRepairClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is TweakItemViewModel item)
        {
            await ViewModel.UndoRepairAsync(item);
        }
    }
}
