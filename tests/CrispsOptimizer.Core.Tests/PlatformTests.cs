using CrispsOptimizer.Core.Engine;
using CrispsOptimizer.Core.Network;
using CrispsOptimizer.Core.Platform;
using CrispsOptimizer.Core.Tweaks;

namespace CrispsOptimizer.Core.Tests;

/// <summary>
/// 命令输出解析、命令行安全检查、备份文件与体检报告。
/// </summary>
public sealed class PlatformTests
{
    // ------------------------------------------------------------------- bcdedit

    private const string BcdEnglish = """

        Windows Boot Loader
        -------------------
        identifier              {current}
        device                  partition=C:
        path                    \WINDOWS\system32\winload.efi
        description             Windows 11
        locale                  en-US
        inherit                 {bootloadersettings}
        recoveryenabled         Yes
        allowedinmemorysettings 0x15000075
        osdevice                partition=C:
        systemroot              \WINDOWS
        nx                      OptIn
        bootmenupolicy          Standard
        useplatformclock        Yes
        disabledynamictick      No

        """;

    // 中文系统上只有“标识符”这一行的标签被本地化，元素名仍是英文。
    private const string BcdChinese = """

        Windows 启动加载器
        -------------------
        标识符                  {current}
        device                  partition=C:
        path                    \WINDOWS\system32\winload.efi
        description             Windows 11
        locale                  zh-CN
        nx                      OptIn
        disabledynamictick      Yes

        """;

    [Fact]
    public void 解析英文bcdedit输出()
    {
        var entry = BcdEditBootConfig.Parse(BcdEnglish.ReplaceLineEndings("\r\n"));

        Assert.Equal("Yes", entry[BcdElements.UsePlatformClock]);
        Assert.Equal("No", entry[BcdElements.DisableDynamicTick]);
        Assert.Equal("{current}", entry["identifier"]);
        Assert.Equal(@"\WINDOWS\system32\winload.efi", entry["path"]);
        Assert.True(BcdElements.IsYes(entry[BcdElements.UsePlatformClock]));
        Assert.False(BcdElements.IsYes(entry[BcdElements.DisableDynamicTick]));
    }

    [Fact]
    public void 解析中文bcdedit输出_不依赖被本地化的标签()
    {
        var entry = BcdEditBootConfig.Parse(BcdChinese);

        Assert.Equal("Yes", entry[BcdElements.DisableDynamicTick]);
        Assert.False(entry.ContainsKey(BcdElements.UsePlatformClock));
        Assert.Equal("OptIn", entry["nx"]);
    }

    [Fact]
    public async Task 不在白名单里的BCD元素不允许修改()
    {
        var boot = new BcdEditBootConfig(new SystemTools(new ThrowingRunner()), isElevated: true);

        await Assert.ThrowsAsync<ArgumentException>(() => boot.SetAsync("testsigning", true));
        await Assert.ThrowsAsync<ArgumentException>(() => boot.DeleteAsync("nx"));
    }

    // --------------------------------------------------------------------- netsh

    [Theory]
    [InlineData("Loopback Large Mtu                  : enabled", true)]
    [InlineData("Loopback Large Mtu                  : disabled", false)]
    [InlineData("环回大 Mtu                  : enabled", true)]
    [InlineData("环回大 Mtu                  : disabled", false)]
    public void 解析回环大MTU开关_英文与中文标签都能识别(string line, bool expected)
    {
        var output = $"General Global Parameters\r\n---------------------------------------------\r\nMinimum Mtu                         : 576\r\n{line}\r\nLoopback Worker Count               : 8\r\n";

        Assert.Equal(expected, PowerShellNetworkConfigurator.ParseLoopbackLargeMtu(output));
    }

    [Fact]
    public void 输出里没有回环大MTU一行时返回未知()
    {
        Assert.Null(PowerShellNetworkConfigurator.ParseLoopbackLargeMtu("Minimum Mtu : 576\r\n"));
    }

    [Fact]
    public async Task 自动调节级别只接受已知取值()
    {
        var network = new PowerShellNetworkConfigurator(new ThrowingPowerShell(), new SystemTools(new ThrowingRunner()));

        await Assert.ThrowsAsync<ArgumentException>(() => network.SetAutoTuningLevelAsync("normal & calc.exe"));
        await Assert.ThrowsAsync<ArgumentException>(() => network.SetAutoTuningLevelAsync("fast"));
    }

    // ------------------------------------------------------------- 命令行安全检查

    [Theory]
    [InlineData("int tcp set global autotuninglevel=normal")]
    [InlineData("/enum {current}")]
    [InlineData("/set {current} disabledynamictick yes")]
    [InlineData("int ipv6 set global loopbacklargemtu=disable")]
    public void 程序实际用到的命令行都能通过检查(string argumentLine)
    {
        SystemTools.EnsureSafeToken(argumentLine, allowSpaces: true);
    }

    [Theory]
    [InlineData("int tcp show global & calc.exe")]
    [InlineData("int tcp show global | more")]
    [InlineData("int tcp show global > C:\\x.txt")]
    [InlineData("int tcp show global \"quoted\"")]
    [InlineData("%COMSPEC%")]
    [InlineData("a^b")]
    [InlineData("line1\nline2")]
    public void 含有cmd元字符的命令行一律拒绝(string argumentLine)
    {
        Assert.Throws<ArgumentException>(() => SystemTools.EnsureSafeToken(argumentLine, allowSpaces: true));
    }

    [Fact]
    public async Task 系统工具经cmd以完整路径和英文代码页启动()
    {
        var runner = new RecordingRunner();
        await new SystemTools(runner).RunAsync("netsh.exe", "int tcp show global");

        var (file, arguments) = Assert.Single(runner.Calls);
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "cmd.exe"), file, ignoreCase: true);
        Assert.Equal(["/d", "/s", "/c"], arguments.Take(3));
        Assert.StartsWith("chcp 437>nul & ", arguments[3]);
        Assert.Contains(Path.Combine(Environment.SystemDirectory, "netsh.exe"), arguments[3], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain('"', arguments[3]);
    }

    // ------------------------------------------------------------ 网络探测 JSON

    // 结构与真实探测脚本的输出一致（适配器名为中文、单元素数组、空数组、null 都出现过）。
    private const string ProbeJson = """
        {"adapters":[{"name":"WLAN","description":"Realtek 8922AE-VP WiFi 7 PCI-E NIC","guid":"{C92C69B3-0000-0000-0000-000000000001}","status":"Up","medium":9,"linkSpeed":"1.2 Gbps"},{"name":"以太网","description":"Realtek Gaming 2.5GbE Family Controller","guid":"{4CC29923-0000-0000-0000-000000000002}","status":"Disconnected","medium":14,"linkSpeed":"0 bps"}],"rsc":[{"adapter":"WLAN","ipv4":true,"ipv6":true}],"advanced":[{"adapter":"以太网","keyword":"*EEE","value":"0","defaultValue":"0","validValues":["0","1"],"displayName":"节能乙太网路","displayValue":"关闭"},{"adapter":"以太网","keyword":"*InterruptModeration","value":"1","defaultValue":"1","validValues":["0","1"],"displayName":"中断调整","displayValue":"Enabled"}],"globalRsc":"Enabled","globalRss":"Enabled","tcp":[{"name":"InternetCustom","congestion":"CUBIC","autoTuning":"Normal"},{"name":"Internet","congestion":"CUBIC","autoTuning":"Normal"}],"qos":[],"pacer":[{"adapter":"WLAN","enabled":true},{"adapter":"以太网","enabled":true}],"vbs":{"status":2,"hvci":true}}
        """;

    [Fact]
    public void 解析探测脚本的输出()
    {
        var state = PowerShellNetworkConfigurator.ParseState(ProbeJson);

        Assert.Equal(2, state.Adapters.Length);
        var wifi = state.FindAdapterByName("wlan")!;
        Assert.True(wifi.IsWireless);
        Assert.True(wifi.IsUp);
        var ethernet = state.FindAdapter("{4cc29923-0000-0000-0000-000000000002}")!;
        Assert.Equal("以太网", ethernet.Name);
        Assert.False(ethernet.IsWireless);
        Assert.False(ethernet.IsUp);

        Assert.True(state.GlobalRscEnabled);
        Assert.True(state.GlobalRssEnabled);
        Assert.Equal("Internet", state.InternetTemplate!.Name);
        Assert.False(state.UsesBbr);
        Assert.Empty(state.Qos);
        Assert.Equal(2, state.Vbs!.Status);
        Assert.True(state.Vbs.Hvci);
        Assert.True(state.Advanced[0].Accepts("0"));
        Assert.False(state.Advanced[0].Accepts("7"));
    }

    [Fact]
    public void 探测结果缺少字段或为null时取安全的默认值()
    {
        var state = PowerShellNetworkConfigurator.ParseState("""{"adapters":[],"globalRsc":"","vbs":null}""");

        Assert.Empty(state.Adapters);
        Assert.Empty(state.Rsc);
        Assert.Null(state.Vbs);
        Assert.Null(state.InternetTemplate);
    }

    [Fact]
    public void 探测结果不是合法JSON时抛出可读的错误()
    {
        var ex = Assert.Throws<PowerShellException>(() => PowerShellNetworkConfigurator.ParseState("Get-NetAdapter : 拒绝访问"));
        Assert.Contains("无法解析", ex.Message);
    }

    // ------------------------------------------------------------------ 备份文件

    [Fact]
    public void 备份写入后重新打开内容一致()
    {
        using var directory = new TempDirectory();
        var data = System.Text.Json.JsonSerializer.SerializeToElement(
            new RegistrySnapshot { Existed = true, Value = RegValue.DWord(0xFFFFFFFF) },
            CoreJsonContext.Default.RegistrySnapshot);

        var store = new BackupStore(directory.Path, "1.0.0");
        store.Set("kernel.test", new BackupEntry { CapturedUtc = new DateTime(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc), Title = "测试项", Data = data });
        store.SetPendingReboot(new DateTime(2026, 11, 27, 8, 0, 0, DateTimeKind.Utc));

        var reopened = new BackupStore(directory.Path, "1.0.0");
        var entry = reopened.Get("KERNEL.TEST")!; // 键不区分大小写
        var snapshot = System.Text.Json.JsonSerializer.Deserialize(entry.Data, CoreJsonContext.Default.RegistrySnapshot)!;

        Assert.Equal("测试项", entry.Title);
        Assert.True(snapshot.Existed);
        Assert.True(snapshot.Value!.IsDWord(0xFFFFFFFF));
        Assert.Equal(new DateTime(2026, 11, 27, 8, 0, 0, DateTimeKind.Utc), reopened.PendingRebootBootTimeUtc);
        Assert.Null(reopened.LoadWarning);
        Assert.False(File.Exists(reopened.FilePath + ".tmp"));

        // 备份文件是给人看的：中文标题原样写出，而不是 \uXXXX。
        Assert.Contains("测试项", File.ReadAllText(reopened.FilePath));
    }

    [Fact]
    public void 备份文件损坏时隔离原文件并按没有备份处理()
    {
        using var directory = new TempDirectory();
        File.WriteAllText(Path.Combine(directory.Path, BackupStore.FileName), "{ this is not json");

        var store = new BackupStore(directory.Path, "1.0.0");

        Assert.Equal(0, store.Count);
        Assert.NotNull(store.LoadWarning);
        Assert.Single(Directory.GetFiles(directory.Path, "backup.json.corrupt-*"));
    }

    [Fact]
    public void 没有备份时归档什么都不做()
    {
        using var directory = new TempDirectory();
        var store = new BackupStore(directory.Path, "1.0.0");

        Assert.Null(store.Archive());
        Assert.False(Directory.Exists(Path.Combine(directory.Path, "history")));
    }

    [Fact]
    public void 注册表值按类型比较_不同类型的同一数字不相等()
    {
        Assert.True(RegValue.DWord(10).ValueEquals(RegValue.DWord(10)));
        Assert.False(RegValue.DWord(10).ValueEquals(RegValue.Str("10")));
        Assert.False(RegValue.DWord(10).ValueEquals(null));
        Assert.Equal("4294967295 (0xFFFFFFFF)", RegValue.DWord(0xFFFFFFFF).ToDisplayString());
    }

    // ------------------------------------------------------------------ 体检报告

    [Fact]
    public async Task 体检报告区分可优化_负优化与安慰剂()
    {
        using var machine = new TestMachine();
        machine.Boot.Entry[BcdElements.UsePlatformClock] = "Yes";
        machine.Network.AutoTuning = "Disabled";
        machine.Registry.SetValue(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{11111111-1111-1111-1111-111111111111}", "TCPNoDelay", RegValue.DWord(1));
        machine.Registry.SetValue(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{11111111-1111-1111-1111-111111111111}", "TcpAckFrequency", RegValue.DWord(1));
        machine.Registry.SetValue(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\AFD\Parameters", "FastSendDatagramThreshold", RegValue.DWord(65536));
        machine.Registry.SetValue(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "DefaultTTL", RegValue.DWord(64));
        var engine = machine.CreateEngine();

        var report = await new AuditService(engine).RunAsync(await engine.GetStatusesAsync(true));

        Assert.Equal(4, report.Count(AuditVerdict.Placebo));
        Assert.Equal(2, report.Count(AuditVerdict.Harmful)); // useplatformclock + autotuninglevel
        Assert.True(report.Count(AuditVerdict.Improvable) >= 6);

        var text = report.ToText();
        Assert.Contains("[×] useplatformclock：Yes", text);
        Assert.Contains("[~] AFD FastSendDatagramThreshold", text);
        Assert.Contains("[!] 全局接收段合并：已启用", text);
        Assert.Contains("【安慰剂配置检测】", text);
    }

    [Fact]
    public async Task 优化完成后体检报告不再有可优化或负优化项()
    {
        using var machine = new TestMachine();
        var engine = machine.CreateEngine(hybridCpu: true);
        var report = await engine.OptimizeAsync([.. engine.Tweaks.Where(t => t.Descriptor.Tier == TweakTier.Recommended)]);

        var audit = await new AuditService(engine).RunAsync(report.Statuses);

        Assert.Equal(0, audit.Count(AuditVerdict.Improvable));
        Assert.Equal(0, audit.Count(AuditVerdict.Harmful));
        Assert.Equal(0, audit.Count(AuditVerdict.Placebo));
    }

    // -------------------------------------------------------------------- 替身

    private sealed class ThrowingRunner : ICommandRunner
    {
        public Task<CommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("不应启动任何进程");
    }

    private sealed class RecordingRunner : ICommandRunner
    {
        public List<(string File, IReadOnlyList<string> Arguments)> Calls { get; } = [];

        public Task<CommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            Calls.Add((fileName, arguments));
            return Task.FromResult(new CommandResult(0, "Ok.", string.Empty));
        }
    }

    private sealed class ThrowingPowerShell : IPowerShellHost
    {
        public Task<string> RunAsync(string script, string? jsonArguments = null, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("不应调用 PowerShell");
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "CrispsTests", Guid.NewGuid().ToString("N"));

        public TempDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
