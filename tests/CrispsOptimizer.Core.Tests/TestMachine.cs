global using FakeBoot = CrispsOptimizer.Core.Simulation.SimulatedBoot;
global using FakeGpu = CrispsOptimizer.Core.Simulation.SimulatedGpu;
global using FakeMouse = CrispsOptimizer.Core.Simulation.SimulatedMouse;
global using FakeNetwork = CrispsOptimizer.Core.Simulation.SimulatedNetwork;
global using FakePower = CrispsOptimizer.Core.Simulation.SimulatedPower;
global using FakeRegistry = CrispsOptimizer.Core.Simulation.SimulatedRegistry;

using CrispsOptimizer.Core.Engine;
using CrispsOptimizer.Core.Network;
using CrispsOptimizer.Core.Platform;
using CrispsOptimizer.Core.Tweaks;

namespace CrispsOptimizer.Core.Tests;

/// <summary>
/// 一台完整的“假电脑”：默认模拟一台全新安装、未做任何调整的 Windows 11 台式机
/// （一块有线网卡 + 一块无线网卡、NVIDIA 显卡、只有平衡电源方案）。
/// </summary>
internal sealed class TestMachine : IDisposable
{
    public const string UserSid = "S-1-5-21-1000-1000-1000-1001";

    public FakeRegistry Registry { get; } = new();

    public FakeNetwork Network { get; } = new();

    public FakePower Power { get; } = new();

    public FakeMouse Mouse { get; } = new();

    public FakeBoot Boot { get; } = new();

    public FakeGpu Gpu { get; } = new();

    public string BackupDirectory { get; } = Path.Combine(Path.GetTempPath(), "CrispsTests", Guid.NewGuid().ToString("N"));

    public DateTime BootTimeUtc { get; set; } = new(2026, 11, 27, 8, 0, 0, DateTimeKind.Utc);

    public bool OnAcPower { get; set; } = true;

    public AdapterInfo Ethernet { get; }

    public AdapterInfo Wifi { get; }

    public TestMachine()
    {
        Ethernet = Network.AddAdapter("以太网", wireless: false, rsc: false);
        Wifi = Network.AddAdapter("WLAN", wireless: true, rsc: true);
        Network.AddProperty("以太网", "*InterruptModeration", "1");
        Network.AddProperty("以太网", "*EEE", "1");
        Network.AddProperty("以太网", "EnableGreenEthernet", "1");
        Network.AddProperty("以太网", "*RSS", "1");
        Power.DefineUsbSuspend(PowerGuids.Balanced);

        // 全新系统上 MMCSS 的两个值存在且为默认值；GlobalTimerResolutionRequests 不存在。
        const string mmcss = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
        Registry.SetValue(RegHive.LocalMachine, mmcss, "SystemResponsiveness", RegValue.DWord(20));
        Registry.SetValue(RegHive.LocalMachine, mmcss, "NetworkThrottlingIndex", RegValue.DWord(10));
    }

    public OptimizerEngine CreateEngine(
        int build = 26200,
        bool elevated = true,
        bool hybridCpu = false,
        bool differentUser = false,
        IReadOnlyList<ITweak>? tweaks = null)
    {
        var system = new SystemInfo
        {
            Build = build,
            Revision = 1,
            DisplayVersion = build >= SystemInfo.Windows11FirstBuild ? "25H2" : "22H2",
            CpuName = "Test CPU",
            PhysicalCores = 8,
            LogicalProcessors = 16,
            IsHybridCpu = hybridCpu,
            IsElevated = elevated,
            UserSid = UserSid,
            UserName = "tester",
            RunsAsDifferentUser = differentUser,
        };

        var services = new TweakServices
        {
            System = system,
            Registry = Registry,
            Network = Network,
            Power = Power,
            Mouse = Mouse,
            Boot = Boot,
            Gpu = Gpu,
        };

        // 生产目录里的 PowerPlanTweak 读取真实的供电状态；测试里换成可控的版本。
        var catalog = tweaks ?? [.. TweakCatalog.Create(system).Select(t =>
            t is PowerPlanTweak ? new PowerPlanTweak(t.Descriptor, () => OnAcPower) : t)];

        return new OptimizerEngine(
            services,
            catalog,
            new BackupStore(BackupDirectory, "test"),
            new NullActivityLog(),
            () => BootTimeUtc);
    }

    /// <summary>整台“电脑”全部可变状态的规范化文本，用于断言“还原后与最初完全一致”。</summary>
    public string Fingerprint() => string.Join(
        "\n---\n",
        Registry.Fingerprint(),
        Network.Fingerprint(),
        Power.Fingerprint(),
        $"mouse={Mouse.Current}",
        Boot.Fingerprint(),
        Gpu.Fingerprint());

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(BackupDirectory))
            {
                Directory.Delete(BackupDirectory, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}
