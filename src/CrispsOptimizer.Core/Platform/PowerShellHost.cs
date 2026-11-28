namespace CrispsOptimizer.Core.Platform;

/// <summary>
/// 运行一段 Windows PowerShell 5.1 脚本并取回标准输出（约定为 UTF-8 JSON）。
/// </summary>
public interface IPowerShellHost
{
    /// <param name="script">脚本正文（程序内常量）。</param>
    /// <param name="jsonArguments">
    /// 传给脚本的数据。通过环境变量 <c>CRISPS_ARGS</c> 传入，脚本用 ConvertFrom-Json 读取，
    /// 数据永远不会被拼进脚本文本，因此适配器名等外部字符串不存在注入问题。
    /// </param>
    Task<string> RunAsync(string script, string? jsonArguments = null, CancellationToken cancellationToken = default);
}

public sealed class PowerShellException(string message) : Exception(message);

public sealed class PowerShellHost(ICommandRunner runner) : IPowerShellHost
{
    public const string ArgumentsVariable = "CRISPS_ARGS";

    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);

    // 统一的脚本外壳：
    //  - 输出强制为无 BOM 的 UTF-8，中文适配器名（如“以太网”）可以无损往返；
    //  - 任何错误都变成终止性错误，写到 stderr 并以退出码 1 结束，调用方据此判定失败；
    //  - 关闭进度流，避免 CLIXML 进度记录污染 stderr。
    private const string Prelude = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false
        try {
        """;

    private const string Epilogue = """

        } catch {
            [Console]::Error.WriteLine($_.Exception.Message)
            exit 1
        }
        """;

    public async Task<string> RunAsync(string script, string? jsonArguments = null, CancellationToken cancellationToken = default)
    {
        var environment = new Dictionary<string, string>
        {
            [ArgumentsVariable] = jsonArguments ?? "null",
        };

        var result = await runner.RunAsync(
            SystemTools.PowerShellPath,
            ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", Prelude + script + Epilogue],
            environment,
            Timeout,
            cancellationToken).ConfigureAwait(false);

        if (!result.Success)
        {
            var detail = result.Describe();
            throw new PowerShellException(string.IsNullOrEmpty(detail)
                ? $"PowerShell 以退出码 {result.ExitCode} 结束。"
                : detail);
        }

        return result.StdOut.Trim();
    }
}
