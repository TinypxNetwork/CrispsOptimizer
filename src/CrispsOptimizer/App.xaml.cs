using System.Reflection;
using CrispsOptimizer.Core;
using CrispsOptimizer.Core.Engine;
using CrispsOptimizer.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace CrispsOptimizer;

public partial class App : Application
{
    public const string WindowTitle = "Crisps 香酥优化器";

    private CrispsRuntime? _runtime;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    public static new App Current => (App)Application.Current;

    /// <summary>全应用共享的视图模型（窗口创建后可用）。</summary>
    public MainViewModel ViewModel { get; private set; } = null!;

    public MainWindow Window { get; private set; } = null!;

    public static string Version
    {
        get
        {
            var version = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.0.0";
            var plus = version.IndexOf('+');
            return plus > 0 ? version[..plus] : version;
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _runtime = Program.IsDemo
                ? CrispsRuntime.CreateDemo(Version, withAntiPatterns: string.Equals(Program.GetArgumentValue(Program.DemoArgument), "toxic", StringComparison.OrdinalIgnoreCase))
                : CrispsRuntime.Create(Version);
            ViewModel = new MainViewModel(_runtime, DispatcherQueue.GetForCurrentThread());
            Window = new MainWindow(ViewModel);
        }
        catch (Exception ex)
        {
            // 初始化阶段还没有任何系统改动，直接说明原因并退出。
            _runtime?.Log.Error($"启动失败：{ex}");
            WindowNative.ShowFatalError($"程序无法启动。\n\n{ex.Message}");
            _runtime?.Dispose();
            Exit();
            return;
        }

        ViewModel.Dialogs = Window;
        Window.Closed += (_, _) =>
        {
            ViewModel.Shutdown();
            _runtime.Dispose();
        };
        Window.Activate();

        // 首次检测要启动 PowerShell 并加载网络模块，耗时几秒；窗口先显示出来，状态随后填入。
        _ = ViewModel.RefreshAsync();
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        // 记录下来再让它崩溃：带着未知状态继续运行一个会修改系统的程序更危险。
        _runtime?.Log.Error($"未处理的异常：{e.Exception}");
    }
}
