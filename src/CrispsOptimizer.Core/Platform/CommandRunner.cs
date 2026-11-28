using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace CrispsOptimizer.Core.Platform;

public sealed record CommandResult(int ExitCode, string StdOut, string StdErr)
{
    public bool Success => ExitCode == 0;

    /// <summary>用于日志/报错的精简输出。</summary>
    public string Describe()
    {
        var text = string.IsNullOrWhiteSpace(StdErr) ? StdOut : StdErr;
        text = text.Trim();
        return text.Length > 600 ? text[..600] + "…" : text;
    }
}

public sealed class CommandFailedException(string message) : Exception(message);

/// <summary>
/// 外部进程执行抽象（netsh / bcdedit / powershell）。
/// </summary>
public interface ICommandRunner
{
    /// <param name="fileName">可执行文件的完整路径。</param>
    /// <param name="arguments">逐个参数（由运行时负责正确转义）。</param>
    Task<CommandResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);
}

public sealed class ProcessCommandRunner : ICommandRunner
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(90);

    public async Task<CommandResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Environment.SystemDirectory,
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (environment is not null)
        {
            foreach (var (name, value) in environment)
            {
                startInfo.Environment[name] = value;
            }
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new CommandFailedException($"无法启动 {Path.GetFileName(fileName)}：{ex.Message}");
        }

        // 不向子进程提供任何输入，防止其等待交互。
        process.StandardInput.Close();

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout ?? DefaultTimeout);
        try
        {
            await process.WaitForExitAsync(timeoutSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            throw new CommandFailedException($"{Path.GetFileName(fileName)} 执行超时，已终止。");
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        return new CommandResult(process.ExitCode, stdout, stderr);
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // 进程已退出或无权终止，忽略。
        }
    }
}

/// <summary>
/// 系统自带命令行工具的统一入口。
/// <para>
/// 1. 一律使用 System32 下的完整路径，提权进程不经 PATH 搜索可执行文件；<br/>
/// 2. 通过 <c>chcp 437</c> 让 netsh / bcdedit 回退为英文 ASCII 输出，
///    使解析逻辑不依赖系统显示语言（中文系统上这些工具默认输出本地化文本）。
/// </para>
/// </summary>
public sealed class SystemTools(ICommandRunner runner)
{
    private static readonly string System32 = Environment.SystemDirectory;

    public static string PowerShellPath { get; } =
        Path.Combine(System32, "WindowsPowerShell", "v1.0", "powershell.exe");

    private static string CmdPath { get; } = Path.Combine(System32, "cmd.exe");

    /// <summary>
    /// 运行 System32 下的工具。<paramref name="argumentLine"/> 只能由程序内的常量拼成，
    /// 不接受任何来自外部（适配器名、备份文件等）的自由文本。
    /// </summary>
    public Task<CommandResult> RunAsync(string tool, string argumentLine, CancellationToken cancellationToken = default)
    {
        EnsureSafeToken(tool, allowSpaces: false);
        EnsureSafeToken(argumentLine, allowSpaces: true);

        // cmd.exe 不理解 CRT 风格的 \" 转义，所以整条命令里不能出现引号：
        // System32 路径不含空格等特殊字符时直接用完整路径；否则退回到裸文件名，
        // 此时依靠工作目录（已固定为 System32）解析，cmd 会优先在当前目录查找。
        var toolPath = Path.Combine(System32, tool);
        var toolReference = toolPath.All(IsPlainPathChar) ? toolPath : tool;
        var commandLine = $"chcp 437>nul & {toolReference} {argumentLine}";
        return runner.RunAsync(CmdPath, ["/d", "/s", "/c", commandLine], cancellationToken: cancellationToken);
    }

    private static bool IsPlainPathChar(char ch) =>
        char.IsAsciiLetterOrDigit(ch) || ch is '\\' or ':' or '.' or '_' or '-';

    /// <summary>
    /// 命令行白名单字符检查：字母、数字、空格以及 netsh / bcdedit 语法需要的少量符号。
    /// 任何 cmd 元字符（&amp; | &lt; &gt; ^ % " 等）都会被拒绝。
    /// </summary>
    internal static void EnsureSafeToken(string text, bool allowSpaces)
    {
        foreach (var ch in text)
        {
            var ok = char.IsAsciiLetterOrDigit(ch)
                || ch is '.' or '_' or '-' or '=' or '/' or '{' or '}'
                || (allowSpaces && ch == ' ');
            if (!ok)
            {
                throw new ArgumentException($"命令行包含不允许的字符：'{ch}'", nameof(text));
            }
        }
    }
}
