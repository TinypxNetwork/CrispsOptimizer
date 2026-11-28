using System.Runtime.InteropServices;

namespace CrispsOptimizer;

internal static partial class WindowNative
{
    private const int SW_RESTORE = 9;

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindow(string? className, string? windowName);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint window);

    private const uint MB_ICONERROR = 0x10;

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBox(nint owner, string text, string caption, uint type);

    /// <summary>界面框架本身起不来时的最后手段：用系统消息框把错误告诉用户。</summary>
    public static void ShowFatalError(string text) => MessageBox(0, text, App.WindowTitle, MB_ICONERROR);

    /// <summary>窗口所在显示器的缩放比例（1.0 = 100%）。</summary>
    public static double GetScale(nint window)
    {
        var dpi = GetDpiForWindow(window);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    /// <summary>尽力把已在运行的实例窗口带到前台（对方是提权进程时可能被系统拒绝，忽略即可）。</summary>
    public static void ActivateExistingWindow(string title)
    {
        var window = FindWindow(null, title);
        if (window == 0)
        {
            return;
        }

        if (IsIconic(window))
        {
            ShowWindow(window, SW_RESTORE);
        }

        SetForegroundWindow(window);
    }
}
