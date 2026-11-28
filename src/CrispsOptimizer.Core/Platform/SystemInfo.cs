using System.Runtime.InteropServices;
using System.Security.Principal;

namespace CrispsOptimizer.Core.Platform;

/// <summary>
/// 启动时一次性采集的、不会在运行期间变化的系统事实。用于判定各优化项是否适用。
/// </summary>
public sealed record SystemInfo
{
    /// <summary>Windows 11 的第一个内部版本号。</summary>
    public const int Windows11FirstBuild = 22000;

    /// <summary>Windows 11 22H2：引入“窗口化游戏优化”与 BBRv2。</summary>
    public const int Windows11_22H2Build = 22621;

    public int Build { get; init; }

    public int Revision { get; init; }

    /// <summary>例如 22H2、25H2。</summary>
    public string DisplayVersion { get; init; } = string.Empty;

    /// <summary>例如 CoreCountrySpecific、Professional。</summary>
    public string Edition { get; init; } = string.Empty;

    public string CpuName { get; init; } = string.Empty;

    public int PhysicalCores { get; init; }

    public int LogicalProcessors { get; init; }

    /// <summary>是否为大小核混合架构（核心的 EfficiencyClass 不止一种）。</summary>
    public bool IsHybridCpu { get; init; }

    public bool IsElevated { get; init; }

    public string UserSid { get; init; } = string.Empty;

    public string UserName { get; init; } = string.Empty;

    /// <summary>
    /// 当前进程的账户与桌面登录账户不同（标准用户输入了另一个管理员的凭据来提权）。
    /// 此时 HKCU 指向的是管理员账户而不是正在使用电脑的人，用户级设置不能改。
    /// </summary>
    public bool RunsAsDifferentUser { get; init; }

    public bool HasBattery { get; init; }

    /// <summary>硬件显卡（不含虚拟显示适配器）。</summary>
    public IReadOnlyList<GpuInfo> Gpus { get; init; } = [];

    public bool HasNvidiaGpu => Gpus.Any(g => g.IsNvidia);

    public bool IsWindows11 => Build >= Windows11FirstBuild;

    public string OsName => IsWindows11 ? "Windows 11" : "Windows 10";

    public string OsDescription =>
        string.IsNullOrEmpty(DisplayVersion)
            ? $"{OsName}（内部版本 {Build}.{Revision}）"
            : $"{OsName} {DisplayVersion}（内部版本 {Build}.{Revision}）";

    public static SystemInfo Detect(IRegistry registry)
    {
        const string currentVersion = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

        var build = Environment.OSVersion.Version.Build;
        var buildText = registry.GetValue(RegHive.LocalMachine, currentVersion, "CurrentBuildNumber")?.Text;
        if (int.TryParse(buildText, out var registryBuild) && registryBuild > 0)
        {
            build = registryBuild;
        }

        var (physicalCores, hybrid) = DetectCpuTopology();
        using var identity = WindowsIdentity.GetCurrent();

        return new SystemInfo
        {
            Build = build,
            Revision = (int)(registry.GetValue(RegHive.LocalMachine, currentVersion, "UBR")?.Number ?? 0),
            DisplayVersion = registry.GetValue(RegHive.LocalMachine, currentVersion, "DisplayVersion")?.Text ?? string.Empty,
            Edition = registry.GetValue(RegHive.LocalMachine, currentVersion, "EditionID")?.Text ?? string.Empty,
            CpuName = (registry.GetValue(RegHive.LocalMachine, @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString")?.Text ?? "未知处理器").Trim(),
            PhysicalCores = physicalCores,
            LogicalProcessors = Environment.ProcessorCount,
            IsHybridCpu = hybrid,
            IsElevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator),
            UserSid = identity.User?.Value ?? string.Empty,
            UserName = Environment.UserName,
            RunsAsDifferentUser = DetectDifferentSessionUser(),
            HasBattery = DetectBattery(),
            Gpus = DisplayAdapters.Enumerate(),
        };
    }

    /// <summary>当前是否接通交流电（台式机恒为 true）。</summary>
    public static bool IsOnAcPower()
    {
        // ACLineStatus: 0 = 电池, 1 = 交流电, 255 = 未知。
        return !NativeMethods.GetSystemPowerStatus(out var status) || status.ACLineStatus != 0;
    }

    /// <summary>本次开机的时间（UTC）。快速启动的“关机再开机”不会重置它，只有真正的重启才会。</summary>
    public static DateTime GetBootTimeUtc() => DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);

    private static bool DetectBattery()
    {
        // BatteryFlag: 128 = 没有系统电池, 255 = 未知。
        return NativeMethods.GetSystemPowerStatus(out var status) && status.BatteryFlag is not (128 or 255);
    }

    private static unsafe (int PhysicalCores, bool Hybrid) DetectCpuTopology()
    {
        uint length = 0;
        NativeMethods.GetLogicalProcessorInformationEx(NativeMethods.RelationProcessorCore, null, ref length);
        if (length == 0)
        {
            return (Environment.ProcessorCount, false);
        }

        var buffer = new byte[length];
        fixed (byte* pointer = buffer)
        {
            if (!NativeMethods.GetLogicalProcessorInformationEx(NativeMethods.RelationProcessorCore, pointer, ref length))
            {
                return (Environment.ProcessorCount, false);
            }

            // SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX: Relationship(4) Size(4) 后接 PROCESSOR_RELATIONSHIP，
            // 其中 Flags 在偏移 8，EfficiencyClass 在偏移 9。
            var cores = 0;
            var efficiencyClasses = new HashSet<byte>();
            uint offset = 0;
            while (offset + 10 <= length)
            {
                var size = *(uint*)(pointer + offset + 4);
                if (size == 0)
                {
                    break;
                }

                cores++;
                efficiencyClasses.Add(pointer[offset + 9]);
                offset += size;
            }

            return (cores > 0 ? cores : Environment.ProcessorCount, efficiencyClasses.Count > 1);
        }
    }

    private static bool DetectDifferentSessionUser()
    {
        try
        {
            var sessionUser = QuerySessionString(NativeMethods.WTSUserName);
            if (string.IsNullOrEmpty(sessionUser))
            {
                return false;
            }

            var sessionDomain = QuerySessionString(NativeMethods.WTSDomainName);
            return !string.Equals(sessionUser, Environment.UserName, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(sessionDomain)
                    && !string.Equals(sessionDomain, Environment.UserDomainName, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    private static string? QuerySessionString(int infoClass)
    {
        if (!NativeMethods.WTSQuerySessionInformation(0, NativeMethods.WTS_CURRENT_SESSION, infoClass, out var buffer, out _))
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(buffer);
        }
        finally
        {
            NativeMethods.WTSFreeMemory(buffer);
        }
    }
}
