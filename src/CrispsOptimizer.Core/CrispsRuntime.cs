using CrispsOptimizer.Core.Engine;
using CrispsOptimizer.Core.Network;
using CrispsOptimizer.Core.Platform;
using CrispsOptimizer.Core.Simulation;
using CrispsOptimizer.Core.Tweaks;

namespace CrispsOptimizer.Core;

/// <summary>
/// 组合根：把系统访问实现装配成一个可用的引擎。界面层只需要这一个入口。
/// </summary>
public sealed class CrispsRuntime : IDisposable
{
    private readonly IDisposable? _worker;

    private CrispsRuntime(
        SystemInfo system,
        OptimizerEngine engine,
        FileActivityLog log,
        UserSettingsStore settings,
        RestorePointService restorePoints,
        IDisposable? worker,
        bool isDemo)
    {
        System = system;
        Engine = engine;
        Audit = new AuditService(engine);
        Log = log;
        Settings = settings;
        RestorePoints = restorePoints;
        IsDemo = isDemo;
        _worker = worker;
    }

    public SystemInfo System { get; }

    public OptimizerEngine Engine { get; }

    public AuditService Audit { get; }

    public FileActivityLog Log { get; }

    public UserSettingsStore Settings { get; }

    public RestorePointService RestorePoints { get; }

    /// <summary>演示模式：所有操作作用在模拟的电脑上，不修改真实系统。</summary>
    public bool IsDemo { get; }

    /// <summary>结束常驻的 PowerShell 工作进程。</summary>
    public void Dispose() => _worker?.Dispose();

    /// <summary>连接真实系统。</summary>
    public static CrispsRuntime Create(string appVersion)
    {
        var log = new FileActivityLog(FileActivityLog.DefaultDirectory);
        var registry = new WindowsRegistry();
        var system = SystemInfo.Detect(registry);

        var runner = new ProcessCommandRunner();
        var tools = new SystemTools(runner);
        var powerShell = new PowerShellWorker(new PowerShellHost(runner));

        if (system.IsElevated)
        {
            try
            {
                BackupStore.EnsureSecuredDirectory(BackupStore.DefaultDirectory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                log.Warn($"无法加固备份目录：{ex.Message}");
            }
        }

        var store = new BackupStore(BackupStore.DefaultDirectory, appVersion);
        if (store.LoadWarning is { } warning)
        {
            log.Warn(warning);
        }

        var services = new TweakServices
        {
            System = system,
            Registry = registry,
            Network = new PowerShellNetworkConfigurator(powerShell, tools),
            Power = new WindowsPowerApi(),
            Mouse = new WindowsMouseSettings(),
            Boot = new BcdEditBootConfig(tools, system.IsElevated),
            Gpu = CreateGpuProfile(log),
        };

        var engine = new OptimizerEngine(services, TweakCatalog.Create(system), store, log);
        log.Info($"启动：{system.OsDescription}，{(system.IsElevated ? "管理员" : "标准用户（只读）")}，版本 {appVersion}。");

        return new CrispsRuntime(
            system,
            engine,
            log,
            new UserSettingsStore(UserSettingsStore.DefaultDirectory),
            new RestorePointService(powerShell),
            powerShell,
            isDemo: false);
    }

    /// <summary>
    /// 演示模式：连接一台 <see cref="SimulatedMachine"/>。备份、日志、偏好设置都写到临时目录，
    /// 与真实运行互不干扰；不启动 PowerShell，不调用任何会修改系统的接口。
    /// </summary>
    public static CrispsRuntime CreateDemo(string appVersion, bool withAntiPatterns)
    {
        var root = Path.Combine(Path.GetTempPath(), "CrispsOptimizer.Demo");
        var backupDirectory = Path.Combine(root, "backup");
        try
        {
            // 每次演示都从“从未优化过”的状态开始。
            if (Directory.Exists(backupDirectory))
            {
                Directory.Delete(backupDirectory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清理失败只意味着演示会带着上次的备份开始，无碍。
        }

        var log = new FileActivityLog(Path.Combine(root, "logs"));

        // 操作系统版本、处理器取真实值（决定哪些项适用）；权限与显卡按演示需要设定。
        var system = SystemInfo.Detect(new WindowsRegistry()) with
        {
            IsElevated = true,
            RunsAsDifferentUser = false,
            Gpus = [new GpuInfo("NVIDIA GeForce RTX（模拟）", GpuInfo.VendorNvidia, 0)],
        };

        var machine = SimulatedMachine.CreateTypical(withAntiPatterns);
        machine.Network.Latency = TimeSpan.FromMilliseconds(280);

        var engine = new OptimizerEngine(
            machine.CreateServices(system),
            TweakCatalog.Create(system),
            new BackupStore(backupDirectory, appVersion),
            log);
        log.Info($"以演示模式启动（{(withAntiPatterns ? "含负优化配置" : "出厂状态")}）：不会修改真实系统。");

        return new CrispsRuntime(
            system,
            engine,
            log,
            new UserSettingsStore(root),
            new RestorePointService(new SimulatedPowerShell()),
            worker: null,
            isDemo: true);
    }

    private static IGpuProfile CreateGpuProfile(IActivityLog log)
    {
        try
        {
            var nvidia = new NvidiaGpuProfile();
            if (nvidia.IsAvailable)
            {
                return nvidia;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            log.Warn($"NVIDIA 驱动接口不可用：{ex.Message}");
        }

        return new NullGpuProfile();
    }

    /// <summary>演示模式下的 PowerShell：什么都不执行，只假装“还原点已创建”。</summary>
    private sealed class SimulatedPowerShell : IPowerShellHost
    {
        public async Task<string> RunAsync(string script, string? jsonArguments = null, CancellationToken cancellationToken = default)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            return "CREATED";
        }
    }
}
