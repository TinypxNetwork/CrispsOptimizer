using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace CrispsOptimizer.Core.Platform;

/// <summary>
/// 常驻的 PowerShell 工作进程。
/// <para>
/// 每次都新开 powershell.exe 的话，光是加载 NetAdapter / NetTCPIP / NetQos 模块就要 2～3 秒，
/// 一次“一键优化”要调用十来次。这里让一个隐藏的 PowerShell 进程常驻，模块只加载一次，
/// 之后每次调用是几十到几百毫秒。空闲一段时间后自动退出，下次调用时再拉起。
/// </para>
/// <para>
/// 协议：向 stdin 写一行 <c>Invoke-CrispsRequest '脚本的 Base64' '参数的 Base64'</c>，
/// 工作进程执行后向 stdout 写一行 <c>##CRISPS##OK …</c> 或 <c>##CRISPS##ERR …</c>（内容同样是 Base64）。
/// 两个方向都是单行 ASCII，不受控制台代码页和多行语句解析的影响。
/// 工作进程本身出问题（起不来、超时、意外退出）时，自动退回到一次性进程的方式重试。
/// </para>
/// </summary>
public sealed class PowerShellWorker : IPowerShellHost, IDisposable
{
    private const string Sentinel = "##CRISPS##";
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(30);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // 启动后发给工作进程的唯一一段引导脚本（以单行 Base64 形式发送）。
    private const string Bootstrap = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        function Invoke-CrispsRequest([string]$ScriptText, [string]$ArgumentText) {
            $utf8 = New-Object System.Text.UTF8Encoding $false
            try {
                $env:CRISPS_ARGS = $utf8.GetString([Convert]::FromBase64String($ArgumentText))
                $block = [scriptblock]::Create($utf8.GetString([Convert]::FromBase64String($ScriptText)))
                $text = (& $block | Out-String).Trim()
                [Console]::Out.WriteLine('##CRISPS##OK ' + [Convert]::ToBase64String($utf8.GetBytes($text)))
            } catch {
                [Console]::Out.WriteLine('##CRISPS##ERR ' + [Convert]::ToBase64String($utf8.GetBytes("$($_.Exception.Message)")))
            }
        }
        """;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IPowerShellHost _fallback;
    private readonly Timer _idleTimer;
    private Process? _process;
    private volatile bool _disposed;

    private readonly string _powerShellPath;

    public PowerShellWorker(IPowerShellHost fallback)
        : this(fallback, SystemTools.PowerShellPath)
    {
    }

    /// <summary>测试用：指定工作进程的可执行文件，以便模拟“工作进程起不来”。</summary>
    internal PowerShellWorker(IPowerShellHost fallback, string powerShellPath)
    {
        _powerShellPath = powerShellPath;
        _fallback = fallback;
        _idleTimer = new Timer(_ => OnIdle(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public async Task<string> RunAsync(string script, string? jsonArguments = null, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ScheduleIdleShutdown(Timeout.InfiniteTimeSpan);

            string? line;
            try
            {
                line = await ExchangeAsync(script, jsonArguments, cancellationToken).ConfigureAwait(false);
            }
            catch (WorkerUnavailableException)
            {
                StopProcess();
                if (_disposed)
                {
                    // 程序正在退出，工作进程是被我们自己结束的：不要再另起进程重试。
                    throw new OperationCanceledException();
                }

                // 工作进程不可用：改用一次性进程执行同一段脚本。
                return await _fallback.RunAsync(script, jsonArguments, cancellationToken).ConfigureAwait(false);
            }

            var separator = line.IndexOf(' ');
            var status = separator < 0 ? line : line[..separator];
            var payload = separator < 0 ? string.Empty : Decode(line[(separator + 1)..]);
            if (status == "OK")
            {
                return payload;
            }

            throw new PowerShellException(string.IsNullOrWhiteSpace(payload) ? "PowerShell 脚本执行失败。" : payload);
        }
        finally
        {
            ScheduleIdleShutdown(IdleTimeout);

            _gate.Release();
        }
    }

    /// <returns>哨兵之后的内容，形如 <c>OK xxxx</c> / <c>ERR xxxx</c>。</returns>
    private async Task<string> ExchangeAsync(string script, string? jsonArguments, CancellationToken cancellationToken)
    {
        var process = await EnsureStartedAsync(cancellationToken).ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);

        try
        {
            var request = $"Invoke-CrispsRequest '{Encode(script)}' '{Encode(jsonArguments ?? "null")}'";
            await process.StandardInput.WriteLineAsync(request.AsMemory(), timeout.Token).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(timeout.Token).ConfigureAwait(false);

            while (true)
            {
                var line = await process.StandardOutput.ReadLineAsync(timeout.Token).ConfigureAwait(false)
                    ?? throw new WorkerUnavailableException();
                var index = line.IndexOf(Sentinel, StringComparison.Ordinal);
                if (index >= 0)
                {
                    return line[(index + Sentinel.Length)..].Trim();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 脚本可能正执行到一半，工作进程状态不可知，必须丢弃。
            StopProcess();
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            throw new PowerShellException("PowerShell 执行超时，已终止。");
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            throw new WorkerUnavailableException();
        }
    }

    private async Task<Process> EnsureStartedAsync(CancellationToken cancellationToken)
    {
        if (_process is { HasExited: false })
        {
            return _process;
        }

        StopProcess();
        var startInfo = new ProcessStartInfo
        {
            FileName = _powerShellPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.ASCII,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Environment.SystemDirectory,
        };
        foreach (var argument in (string[])["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", "-"])
        {
            startInfo.ArgumentList.Add(argument);
        }

        var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
            // stderr 只需排空，避免管道写满后阻塞工作进程。
            process.ErrorDataReceived += static (_, _) => { };
            process.BeginErrorReadLine();
            process.StandardInput.NewLine = "\n";
            process.StandardInput.WriteLine($". ([scriptblock]::Create([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{Encode(Bootstrap)}'))))");

            // 握手：引导脚本真的把请求函数定义出来了才算就绪。
            // 在受限语言模式（WDAC / AppLocker 环境）下引导会失败，这里能立刻发现并改走一次性进程，
            // 而不是让后面的每个请求都干等到超时。
            process.StandardInput.WriteLine($"if (Get-Command Invoke-CrispsRequest -ErrorAction SilentlyContinue) {{ '{Sentinel}READY' }} else {{ '{Sentinel}FAILED' }}");
            process.StandardInput.Flush();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            process.Dispose();
            throw new WorkerUnavailableException();
        }

        using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startup.CancelAfter(StartupTimeout);
        try
        {
            while (true)
            {
                var line = await process.StandardOutput.ReadLineAsync(startup.Token).ConfigureAwait(false);
                if (line is null || line.Contains(Sentinel + "FAILED", StringComparison.Ordinal))
                {
                    throw new WorkerUnavailableException();
                }

                if (line.Contains(Sentinel + "READY", StringComparison.Ordinal))
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WorkerUnavailableException or IOException or InvalidOperationException)
        {
            Kill(process);
            if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            throw new WorkerUnavailableException();
        }

        _process = process;
        return process;
    }

    private void ScheduleIdleShutdown(TimeSpan dueTime)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _idleTimer.Change(dueTime, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // 恰好在此刻被释放，无需再计时。
        }
    }

    private void OnIdle()
    {
        // 正在执行请求时不打扰；下一次请求结束后会重新计时。
        if (!_gate.Wait(0))
        {
            return;
        }

        try
        {
            StopProcess();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void StopProcess()
    {
        var process = _process;
        _process = null;
        if (process is not null)
        {
            Kill(process);
        }
    }

    private static void Kill(Process process)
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
            // 已经退出。
        }
        finally
        {
            process.Dispose();
        }
    }

    public void Dispose()
    {
        // 不等待正在执行的请求：直接结束工作进程，在途的请求会立刻以“已取消”收场。
        // （程序退出时若在这里等 PowerShell 跑完，窗口会卡住几秒才消失。）
        _disposed = true;
        _idleTimer.Dispose();
        StopProcess();
    }

    private static string Encode(string text) => Convert.ToBase64String(Utf8.GetBytes(text));

    private static string Decode(string base64)
    {
        try
        {
            return Utf8.GetString(Convert.FromBase64String(base64.Trim()));
        }
        catch (FormatException)
        {
            return string.Empty;
        }
    }

    private sealed class WorkerUnavailableException : Exception;
}
