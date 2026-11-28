using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace CrispsOptimizer;

public static class Program
{
    /// <summary>启动时不自动请求提权，直接以只读模式运行（查看体检结果、界面预览）。</summary>
    public const string NoElevateArgument = "--no-elevate";

    /// <summary>
    /// 诊断用：允许与已在运行的实例并存（只在同时带 --no-elevate 时有效，
    /// 也就是说并存的只能是不会修改系统的只读实例）。
    /// </summary>
    public const string NewInstanceArgument = "--new-instance";

    /// <summary>
    /// 演示模式：所有操作作用在一台模拟的电脑上，不修改真实系统（可写作 <c>--demo toxic</c>
    /// 来模拟一台被其它优化包改坏的电脑）。不请求提权，可与正式实例并存。
    /// </summary>
    public const string DemoArgument = "--demo";

    /// <summary>由本程序自己提权重启时附带，防止提权失败后反复重启。</summary>
    private const string ElevatedArgument = "--elevated";

    private const string InstanceMutexName = @"Local\CrispsOptimizer.SingleInstance";
    private const int ErrorCancelled = 1223;

    private static Mutex? _instanceMutex;

    /// <summary>启动参数（供界面读取，例如 --page tweaks）。</summary>
    public static IReadOnlyList<string> Arguments { get; private set; } = [];

    [STAThread]
    private static int Main(string[] args)
    {
        Arguments = args;

        // 演示模式不接触真实系统；诊断用的只读实例也不会修改系统。
        // 这两种实例都可以与正式实例并存，不参与单实例登记，也不请求提权。
        if (IsDemo || (HasArgument(NewInstanceArgument) && HasArgument(NoElevateArgument) && !IsElevated()))
        {
            return RunApplication();
        }

        // 1. 已有实例在运行：把它带到前台，自己退出。放在提权之前，避免白白弹一次 UAC。
        if (IsAnotherInstanceRunning())
        {
            WindowNative.ActivateExistingWindow(App.WindowTitle);
            return 0;
        }

        // 2. 优化器的全部写操作都需要管理员权限，启动时请求一次提权。
        //    用户在 UAC 里选“否”时不退出，而是以只读模式继续（仍可查看体检结果）。
        if (!IsElevated() && !HasArgument(NoElevateArgument) && !HasArgument(ElevatedArgument) && TryRestartElevated())
        {
            return 0;
        }

        // 3. 登记为唯一实例。
        _instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            WindowNative.ActivateExistingWindow(App.WindowTitle);
            return 0;
        }

        var exitCode = RunApplication();
        GC.KeepAlive(_instanceMutex);
        return exitCode;
    }

    private static int RunApplication()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
        return 0;
    }

    public static bool IsDemo => HasArgument(DemoArgument);

    public static bool HasArgument(string name) =>
        Arguments.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>读取形如 <c>--page tweaks</c> 的参数值。</summary>
    public static string? GetArgumentValue(string name)
    {
        for (var i = 0; i < Arguments.Count - 1; i++)
        {
            if (string.Equals(Arguments[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return Arguments[i + 1];
            }
        }

        return null;
    }

    /// <summary>以管理员身份重新启动本程序。</summary>
    /// <returns>已成功拉起提权后的新进程（调用方应随即退出）；用户取消 UAC 时返回 false。</returns>
    public static bool TryRestartElevated()
    {
        var path = Environment.ProcessPath;
        if (string.IsNullOrEmpty(path) || IsDemo)
        {
            return false;
        }

        var startInfo = new ProcessStartInfo(path)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = AppContext.BaseDirectory,
        };
        startInfo.ArgumentList.Add(ElevatedArgument);
        foreach (var argument in Arguments.Where(a => !string.Equals(a, NoElevateArgument, StringComparison.OrdinalIgnoreCase)
                                                       && !string.Equals(a, ElevatedArgument, StringComparison.OrdinalIgnoreCase)))
        {
            startInfo.ArgumentList.Add(argument);
        }

        // 新进程启动后要能登记成唯一实例，所以先释放自己手里的互斥体。
        var heldMutex = _instanceMutex is not null;
        try
        {
            ReleaseInstanceMutex();
            using var process = Process.Start(startInfo);
            if (process is not null)
            {
                return true;
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            // 用户在 UAC 提示里选了“否”。
        }
        catch (Win32Exception)
        {
            // 无法启动提权进程（例如被策略禁止）。
        }

        if (heldMutex)
        {
            _instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out _);
        }

        return false;
    }

    private static void ReleaseInstanceMutex()
    {
        if (_instanceMutex is null)
        {
            return;
        }

        try
        {
            _instanceMutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // 不是由当前线程持有，直接关闭句柄即可。
        }

        _instanceMutex.Dispose();
        _instanceMutex = null;
    }

    private static bool IsAnotherInstanceRunning()
    {
        try
        {
            if (Mutex.TryOpenExisting(InstanceMutexName, out var existing))
            {
                existing.Dispose();
                return true;
            }

            return false;
        }
        catch (UnauthorizedAccessException)
        {
            // 互斥体存在，但属于提权运行的实例，当前权限打不开——同样说明已有实例。
            return true;
        }
    }

    private static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
