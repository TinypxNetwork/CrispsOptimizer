using CrispsOptimizer.Core.Platform;
using CrispsOptimizer.Core.Tweaks;

namespace CrispsOptimizer.Core.Simulation;

/// <summary>
/// 一台完全存在于内存里的“电脑”。演示模式用它代替真实系统：界面上的每一次优化、还原
/// 都只修改这里的数据，真实的注册表、网卡、电源方案与启动配置一概不碰。
/// </summary>
public sealed class SimulatedMachine
{
    private const string Mmcss = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";

    public SimulatedRegistry Registry { get; } = new();

    public SimulatedNetwork Network { get; } = new();

    public SimulatedPower Power { get; } = new();

    public SimulatedMouse Mouse { get; } = new();

    public SimulatedBoot Boot { get; } = new();

    public SimulatedGpu Gpu { get; } = new();

    /// <summary>
    /// 一台出厂状态的典型游戏电脑：一块有线网卡、一块无线网卡、NVIDIA 显卡、只有“平衡”电源方案。
    /// </summary>
    /// <param name="withAntiPatterns">
    /// 额外模拟“被其它优化包改过”的状态：强制 HPET、禁用接收窗口自动调节、缩小鼠标队列，
    /// 以及几项安慰剂注册表值（对应论文的 P2 / P5 画像）。
    /// </param>
    public static SimulatedMachine CreateTypical(bool withAntiPatterns = false)
    {
        var machine = new SimulatedMachine();

        machine.Network.AddAdapter("以太网", wireless: false, description: "Realtek Gaming 2.5GbE Family Controller");
        machine.Network.AddAdapter("WLAN", wireless: true, up: false, description: "Intel(R) Wi-Fi 6E AX211 160MHz");
        machine.Network.AddProperty("以太网", "*InterruptModeration", "1");
        machine.Network.AddProperty("以太网", "*EEE", "1");
        machine.Network.AddProperty("以太网", "EnableGreenEthernet", "1");
        machine.Network.AddProperty("以太网", "*RSS", "1");

        machine.Registry.SetValue(RegHive.LocalMachine, Mmcss, "SystemResponsiveness", RegValue.DWord(20));
        machine.Registry.SetValue(RegHive.LocalMachine, Mmcss, "NetworkThrottlingIndex", RegValue.DWord(10));
        machine.Power.DefineUsbSuspend(PowerGuids.Balanced);

        if (withAntiPatterns)
        {
            const string tcpip = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters";
            machine.Boot.Entry[BcdElements.UsePlatformClock] = "Yes";
            machine.Network.AutoTuning = "Disabled";
            machine.Registry.SetValue(RegHive.LocalMachine, Mmcss, "SystemResponsiveness", RegValue.DWord(0));
            machine.Registry.SetValue(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\mouclass\Parameters", "MouseDataQueueSize", RegValue.DWord(16));
            machine.Registry.SetValue(RegHive.LocalMachine, tcpip + @"\Interfaces\{5A1B2C3D-0000-4000-8000-000000000001}", "TCPNoDelay", RegValue.DWord(1));
            machine.Registry.SetValue(RegHive.LocalMachine, tcpip + @"\Interfaces\{5A1B2C3D-0000-4000-8000-000000000001}", "TcpAckFrequency", RegValue.DWord(1));
            machine.Registry.SetValue(RegHive.LocalMachine, tcpip, "DefaultTTL", RegValue.DWord(64));
            machine.Registry.SetValue(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\AFD\Parameters", "FastSendDatagramThreshold", RegValue.DWord(65536));
        }

        return machine;
    }

    public TweakServices CreateServices(SystemInfo system) => new()
    {
        System = system,
        Registry = Registry,
        Network = Network,
        Power = Power,
        Mouse = Mouse,
        Boot = Boot,
        Gpu = Gpu,
    };
}
