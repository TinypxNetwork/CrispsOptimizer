using System.Diagnostics;
using CrispsOptimizer.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CrispsOptimizer.Pages;

public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        ViewModel = App.Current.ViewModel;
        InitializeComponent();

        // 先选中当前主题，再让 SelectionChanged 生效，避免初始化时把设置写回一遍。
        ThemeBox.SelectedItem = ThemeBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, ViewModel.Theme, StringComparison.Ordinal))
            ?? ThemeBox.Items[0];
    }

    public MainViewModel ViewModel { get; }

    public string VersionText => $"版本 {App.Version}";

    public string SystemText => $"{ViewModel.Machine.OsDescription} · {ViewModel.CpuText}";

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeBox.SelectedItem is ComboBoxItem { Tag: string theme })
        {
            ViewModel.Theme = theme;
        }
    }

    private async void OnResetDefaultsClick(object sender, RoutedEventArgs e) => await ViewModel.ResetAllToDefaultsAsync();

    private void OnOpenBackupFolderClick(object sender, RoutedEventArgs e) => OpenFolder(ViewModel.BackupDirectory);

    private void OnOpenLogFolderClick(object sender, RoutedEventArgs e) => OpenFolder(ViewModel.LogDirectory);

    private async void OpenFolder(string path)
    {
        if (!Directory.Exists(path))
        {
            if (ViewModel.Dialogs is { } dialogs)
            {
                await dialogs.ShowMessageAsync("文件夹尚不存在", $"还没有产生任何内容：\n{path}");
            }

            return;
        }

        try
        {
            // 用完整路径启动资源管理器，路径作为单个参数传入。
            var startInfo = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
            {
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add(path);
            Process.Start(startInfo)?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            if (ViewModel.Dialogs is { } dialogs)
            {
                await dialogs.ShowMessageAsync("无法打开文件夹", ex.Message);
            }
        }
    }
}
