using CrispsOptimizer.Core.Platform;

namespace CrispsOptimizer.Core.Tests;

/// <summary>
/// 与真实 powershell.exe 的通信协议。这里的脚本只做计算和回显，不读取也不修改任何系统设置。
/// </summary>
public sealed class PowerShellTests
{
    private const string EchoName = "(ConvertFrom-Json -InputObject $env:CRISPS_ARGS).name";

    private static PowerShellHost OneShot() => new(new ProcessCommandRunner());

    // ------------------------------------------------------------- 常驻工作进程

    [Fact]
    public async Task 工作进程_返回脚本输出()
    {
        using var worker = new PowerShellWorker(OneShot());

        Assert.Equal("42", await worker.RunAsync("6 * 7"));
    }

    [Fact]
    public async Task 工作进程_中文参数与中文输出无损往返()
    {
        using var worker = new PowerShellWorker(OneShot());

        var output = await worker.RunAsync(EchoName, """{"name":"以太网 2（有线）"}""");

        Assert.Equal("以太网 2（有线）", output);
    }

    [Fact]
    public async Task 工作进程_脚本抛错时带回错误信息_且之后仍可继续使用()
    {
        using var worker = new PowerShellWorker(OneShot());

        var error = await Assert.ThrowsAsync<PowerShellException>(() => worker.RunAsync("throw '网卡忙，稍后再试'"));
        Assert.Contains("网卡忙", error.Message);

        Assert.Equal("ok", await worker.RunAsync("'ok'"));
    }

    [Fact]
    public async Task 工作进程_非终止性错误同样视为失败()
    {
        using var worker = new PowerShellWorker(OneShot());

        // Get-Item 找不到路径默认只是“非终止性错误”；引导脚本把它提升为失败，绝不能当作成功。
        await Assert.ThrowsAsync<PowerShellException>(() => worker.RunAsync("Get-Item 'Z:\\crisps\\definitely-not-here'; 'still running'"));
    }

    [Fact]
    public async Task 工作进程_多行脚本与函数定义正常执行_请求之间互不污染()
    {
        using var worker = new PowerShellWorker(OneShot());
        const string script = """
            function Add-Numbers($a, $b) {
                $a + $b
            }

            $total = 0
            foreach ($n in 1..4) {
                $total = Add-Numbers $total $n
            }
            $total
            """;

        Assert.Equal("10", await worker.RunAsync(script));

        // 上一个请求里定义的函数和变量不会泄漏到下一个请求。
        Assert.Equal("clean", await worker.RunAsync("if ((Get-Command Add-Numbers -ErrorAction SilentlyContinue) -or $total) { 'leaked' } else { 'clean' }"));
    }

    [Fact]
    public async Task 工作进程_连续请求复用同一个进程()
    {
        using var worker = new PowerShellWorker(OneShot());

        var first = await worker.RunAsync("$PID");
        var second = await worker.RunAsync("$PID");

        Assert.Equal(first, second);
        Assert.True(int.TryParse(first, out _));
    }

    [Fact]
    public async Task 工作进程_释放后拒绝新的请求()
    {
        var worker = new PowerShellWorker(OneShot());
        await worker.RunAsync("1");
        worker.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => worker.RunAsync("1"));
    }

    [Fact]
    public async Task 工作进程_调用方取消时及时中止()
    {
        using var worker = new PowerShellWorker(OneShot());
        await worker.RunAsync("1");
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker.RunAsync("Start-Sleep -Seconds 30", null, cancel.Token));

        // 被取消的请求所在的进程已被丢弃；下一次请求会换一个新的进程。
        Assert.Equal("alive", await worker.RunAsync("'alive'"));
    }

    // --------------------------------------------------------------- 一次性进程

    [Fact]
    public async Task 一次性进程_返回脚本输出并支持中文参数()
    {
        var output = await OneShot().RunAsync(EchoName, """{"name":"WLAN · 无线"}""");

        Assert.Equal("WLAN · 无线", output);
    }

    [Fact]
    public async Task 一次性进程_脚本里的引号与多行文本原样传递()
    {
        const string script = """
            $text = "it's `"quoted`""
            $lines = @('a', 'b')
            "$text|$($lines -join ',')"
            """;

        Assert.Equal("it's \"quoted\"|a,b", await OneShot().RunAsync(script));
    }

    [Fact]
    public async Task 一次性进程_脚本抛错时以异常返回错误信息()
    {
        var error = await Assert.ThrowsAsync<PowerShellException>(() => OneShot().RunAsync("throw '拒绝访问'"));

        Assert.Contains("拒绝访问", error.Message);
    }

    [Fact]
    public async Task 工作进程正常时不使用备用实现()
    {
        var fallback = new RecordingHost("from-fallback");
        using var worker = new PowerShellWorker(fallback);

        Assert.Equal("7", await worker.RunAsync("3 + 4"));
        Assert.Equal(0, fallback.Calls);
    }

    [Fact]
    public async Task 工作进程起不来时自动改用一次性进程()
    {
        var fallback = new RecordingHost("from-fallback");
        using var worker = new PowerShellWorker(fallback, Path.Combine(Path.GetTempPath(), "crisps-no-such-powershell.exe"));

        Assert.Equal("from-fallback", await worker.RunAsync("3 + 4"));
        Assert.Equal("from-fallback", await worker.RunAsync("5 + 6"));
        Assert.Equal(2, fallback.Calls);
    }

    [Fact]
    public async Task 工作进程握手失败时自动改用一次性进程()
    {
        // whoami.exe 能正常启动，但打印完就退出，永远不会回应握手：等价于引导脚本被受限语言模式拦下的情形。
        var fallback = new RecordingHost("from-fallback");
        using var worker = new PowerShellWorker(fallback, Path.Combine(Environment.SystemDirectory, "whoami.exe"));

        Assert.Equal("from-fallback", await worker.RunAsync("3 + 4"));
        Assert.Equal(1, fallback.Calls);
    }

    private sealed class RecordingHost(string result) : IPowerShellHost
    {
        public int Calls { get; private set; }

        public Task<string> RunAsync(string script, string? jsonArguments = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(result);
        }
    }
}
