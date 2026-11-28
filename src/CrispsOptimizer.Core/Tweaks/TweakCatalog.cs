using CrispsOptimizer.Core.Platform;

namespace CrispsOptimizer.Core.Tweaks;

/// <summary>
/// 全部优化项的清单。条目顺序即“一键优化”的执行顺序，还原时按相反顺序进行。
/// 每一项都对应论文中经过机理论证的配置；论文判定为安慰剂的项目
/// （TCPNoDelay、FastSendDatagramThreshold、DefaultTTL 等）一律不收录。
/// </summary>
public static class TweakCatalog
{
    public static class Ids
    {
        public const string OpenGlDxgi = "display.opengl-dxgi";
        public const string WindowedOptimizations = "display.windowed-optimizations";
        public const string MouseAcceleration = "input.mouse-acceleration";
        public const string GlobalTimerResolution = "kernel.global-timer-resolution";
        public const string NetworkThrottling = "kernel.mmcss-network-throttling";
        public const string SystemResponsiveness = "kernel.mmcss-system-responsiveness";
        public const string DynamicTick = "kernel.dynamic-tick";
        public const string Rsc = "network.rsc";
        public const string InterruptModeration = "network.interrupt-moderation";
        public const string Eee = "network.eee";
        public const string QosDscp = "network.qos-dscp46";
        public const string PowerPlan = "power.high-performance";
        public const string UsbSuspend = "power.usb-selective-suspend";
        public const string RepairHpet = "repair.hpet";
        public const string RepairAutoTuning = "repair.autotuning";
        public const string RepairBbr2Loopback = "repair.bbr2-loopback";
        public const string RepairRss = "repair.rss";
        public const string RepairMouseQueue = "repair.mouse-queue";
    }

    private const string MmcssKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string KernelKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel";
    private const string MouClassKey = @"SYSTEM\CurrentControlSet\Services\mouclass\Parameters";

    public static IReadOnlyList<ITweak> Create(SystemInfo system) =>
    [
        // ------------------------------------------------------------ 显示与输入
        new NvidiaPresentTweak(new TweakDescriptor
        {
            Id = Ids.OpenGlDxgi,
            Title = "OpenGL 呈现挂接 DXGI 交换链",
            Summary = "让窗口化 / 无边框的 Minecraft 绕开桌面合成，获得接近独占全屏的显示延迟。",
            Category = TweakCategory.DisplayInput,
            Rating = ImpactRating.Significant,
            ExpectedEffect = "呈现延迟 −10 ~ −14 ms",
            Mechanism = "Minecraft Java 版用 OpenGL 渲染。窗口化或无边框运行时，画面要先被桌面窗口管理器（DWM）拷贝合成，固定多排队 1～3 帧——你瞄准的其实是几十毫秒前的画面。Windows 11 自带的“窗口化游戏优化”只识别 DirectX 10/11，对 OpenGL 不生效。把 NVIDIA 驱动的“Vulkan/OpenGL 呈现方法”设为“优先分层在 DXGI 交换链上”后，驱动会用一个 DXGI 翻转模型交换链包住 OpenGL 的后备缓冲，系统即可为 javaw.exe 启用硬件独立翻转（Independent Flip / MPO）。",
            Changes =
            [
                "NVIDIA 驱动配置：javaw.exe → Vulkan/OpenGL 呈现方法 = 优先分层在 DXGI 交换链上",
                "javaw.exe 尚无驱动配置文件时，新建“Crisps Minecraft Java”配置文件并把 javaw.exe 加入其中",
            ],
            Caution = "仅 NVIDIA 显卡可用，重新启动游戏后生效。双显卡笔记本需确保游戏运行在独立显卡上。",
            Reference = "论文 §4.1，表 1 第 1 项",
        }),

        new WindowedOptimizationTweak(new TweakDescriptor
        {
            Id = Ids.WindowedOptimizations,
            Title = "窗口化游戏优化",
            Summary = "开启系统的翻转模型呈现升级，与上一项配合让独立翻转生效。",
            Category = TweakCategory.DisplayInput,
            Rating = ImpactRating.Moderate,
            ExpectedEffect = "与“OpenGL 呈现挂接 DXGI 交换链”配合生效",
            Mechanism = "Windows 11 22H2 起提供“窗口化游戏优化”，把旧的位块传输（BitBlt）呈现模型升级为低延迟的翻转模型。它本身只覆盖 DirectX 10/11 程序；但 OpenGL 画面经显卡驱动桥接到 DXGI 交换链之后，同样依靠这条路径获得硬件独立翻转。",
            Changes =
            [
                @"HKCU\Software\Microsoft\DirectX\UserGpuPreferences → DirectXUserGlobalSettings 中 SwapEffectUpgradeEnable=1（保留该字符串里的其它选项）",
            ],
            Reference = "论文 §4.1、§8.1",
            Scope = TweakScope.User,
            Windows11Only = true,
        }),

        new MouseAccelerationTweak(new TweakDescriptor
        {
            Id = Ids.MouseAcceleration,
            Title = "关闭鼠标加速",
            Summary = "关闭“提高指针精确度”，让鼠标位移与准星位移保持线性。",
            Category = TweakCategory.DisplayInput,
            Rating = ImpactRating.Minor,
            ExpectedEffect = "消除非线性指针曲线",
            Mechanism = "“提高指针精确度”会按移动速度给光标位移乘上一条非线性增益曲线。1.13 以上版本开启“原始输入”后游戏内不受影响；但在 1.8.9 的菜单交互、视角重置瞬间，以及没有 RawInput 补丁的旧版环境里，这条曲线仍会污染准星落点。关闭它是基础的输入清洁手段。",
            Changes =
            [
                @"指针加速参数 MouseSpeed / MouseThreshold1 / MouseThreshold2 → 0 / 0 / 0（立即生效，并写入 HKCU\Control Panel\Mouse）",
            ],
            Caution = "桌面上的光标手感会随之改变：快速甩动鼠标时光标不再额外加速。",
            Reference = "论文 §4.2",
            Scope = TweakScope.User,
        }),

        // ------------------------------------------------------------ 内核与调度
        new RegistryValueTweak(
            new TweakDescriptor
            {
                Id = Ids.GlobalTimerResolution,
                Title = "解除时钟分辨率进程隔离",
                Summary = "恢复高精度时钟的全局共享，避免游戏失焦或被遮挡时退回 15.6 ms 节拍。",
                Category = TweakCategory.Kernel,
                Rating = ImpactRating.Significant,
                ExpectedEffect = "本地 P99 延迟 −5 ~ −8 ms",
                Mechanism = "Windows 默认的时钟中断周期是 15.625 ms，游戏靠请求 1 ms 甚至 0.5 ms 的高精度时钟来保证 50 ms 游戏刻的唤醒精度。Windows 11 把这种请求改成了按进程隔离：别的程序请求的高精度时钟不再惠及 javaw.exe，而且游戏窗口一旦失焦或被遮挡，它自己的请求也会被系统收回，客户端游戏刻的边界随之漂移。写入 GlobalTimerResolutionRequests=1 后，内核恢复为“任一进程的请求全局生效”的旧行为。",
                Changes =
                [
                    @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\kernel → GlobalTimerResolutionRequests = 1（DWORD）",
                ],
                Reference = "论文 §4.3.1，表 1 第 3 项",
                RequiresReboot = true,
                Windows11Only = true,
            },
            RegHive.LocalMachine,
            KernelKey,
            "GlobalTimerResolutionRequests",
            RegValue.DWord(1))
        {
            WindowsDefault = null,
            NotApplicableReason = info => info.IsWindows11 ? null : "Windows 10 的时钟分辨率请求本来就全局生效，不需要此项。",
            Describe = value => value switch
            {
                null => "未设置（按进程隔离）",
                { Kind: RegKind.DWord, Number: 1 } => "1（全局共享）",
                { Kind: RegKind.DWord, Number: 0 } => "0（按进程隔离）",
                _ => value.ToDisplayString(),
            },
        },

        new RegistryValueTweak(
            new TweakDescriptor
            {
                Id = Ids.NetworkThrottling,
                Title = "解除多媒体网络限流",
                Summary = "取消有音频 / 语音播放时对网络包处理速率的限制。",
                Category = TweakCategory.Kernel,
                Rating = ImpactRating.Moderate,
                ExpectedEffect = "混战突发入站 −1 ~ −3 ms",
                Mechanism = "只要系统里有多媒体任务在运行（游戏音效、语音软件、录屏），Windows 就会把非多媒体网络包的处理速率限制在每毫秒 10 个，本意是防止网卡中断打断音频。大型混战或区块、实体包突发到达时，这个阈值会人为推迟实体位移包和击退包上交协议栈。设为 0xFFFFFFFF 即完全关闭限流，在现代多核处理器上不会因此爆音。",
                Changes =
                [
                    @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile → NetworkThrottlingIndex = 0xFFFFFFFF（DWORD）",
                ],
                Reference = "论文 §4.3.3，表 1 第 7 项",
                RequiresReboot = true,
            },
            RegHive.LocalMachine,
            MmcssKey,
            "NetworkThrottlingIndex",
            RegValue.DWord(0xFFFFFFFF))
        {
            WindowsDefault = RegValue.DWord(10),
            Describe = value => value switch
            {
                null => "未设置（默认每毫秒 10 个包）",
                { Kind: RegKind.DWord, Number: 0xFFFFFFFF } => "0xFFFFFFFF（不限流）",
                { Kind: RegKind.DWord } => $"每毫秒 {value.Number} 个包",
                _ => value.ToDisplayString(),
            },
        },

        new RegistryValueTweak(
            new TweakDescriptor
            {
                Id = Ids.SystemResponsiveness,
                Title = "后台 CPU 保留配额调至下限",
                Summary = "把系统为后台任务保留的 CPU 配额从 20% 降到合法最小值 10%。",
                Category = TweakCategory.Kernel,
                Rating = ImpactRating.Minor,
                ExpectedEffect = "高 CPU 负载下减少被后台抢占",
                Mechanism = "SystemResponsiveness 决定多媒体 / 游戏线程被提升优先级时，系统至少为后台低优先级线程保留多少 CPU 时间，默认 20%。网上流传的做法是设为 0，但 mmcss.sys 只接受 10～100 之间的值，小于 10 的数值会被静默回退为默认的 20——写 0 等于没改。真正能生效的最小值是 10。",
                Changes =
                [
                    @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile → SystemResponsiveness = 10（DWORD）",
                ],
                Reference = "论文 §4.3.3，表 1 第 8、13 项",
                RequiresReboot = true,
            },
            RegHive.LocalMachine,
            MmcssKey,
            "SystemResponsiveness",
            RegValue.DWord(10))
        {
            WindowsDefault = RegValue.DWord(20),
            Describe = value => value switch
            {
                null => "未设置（默认 20%）",
                { Kind: RegKind.DWord, Number: 10 } => "10%",
                { Kind: RegKind.DWord, Number: 20 } => "20%（Windows 默认）",
                { Kind: RegKind.DWord, Number: < 10 or > 100 } => $"{value.Number}（无效值，会被 mmcss.sys 回退为 20%）",
                { Kind: RegKind.DWord } => $"{value.Number}%",
                _ => value.ToDisplayString(),
            },
        },

        new BcdBooleanTweak(
            new TweakDescriptor
            {
                Id = Ids.DynamicTick,
                Title = "禁用动态时钟节拍",
                Summary = "阻止系统在空闲时停掉时钟中断，减少唤醒微抖动。仅建议台式机使用。",
                Category = TweakCategory.Kernel,
                Tier = TweakTier.Optional,
                Rating = ImpactRating.Minor,
                ExpectedEffect = "减少空闲唤醒微抖动",
                Mechanism = "动态节拍（Dynamic Tick）允许处理器空闲时跳过周期性的时钟中断以省电，代价是从空闲态唤醒时多出一点微小抖动。电源充足的台式机可以关闭它。它与强制 HPET（useplatformclock）是两回事——后者是负优化，本程序会检测并移除。",
                Changes = ["bcdedit /set {current} disabledynamictick yes"],
                Caution = "会略微增加空闲功耗，笔记本不建议开启。",
                Reference = "论文 §4.3.2",
                RequiresReboot = true,
            },
            BcdElements.DisableDynamicTick,
            desired: true,
            optimizedText: "动态时钟节拍已禁用",
            notOptimizedText: "动态时钟节拍处于启用状态（Windows 默认）"),

        // ------------------------------------------------------------------ 网络
        new NicRscTweak(new TweakDescriptor
        {
            Id = Ids.Rsc,
            Title = "禁用接收段合并（RSC）",
            Summary = "让收到的每个 TCP 小包立即上交，不再等待合并。",
            Category = TweakCategory.Network,
            Rating = ImpactRating.Significant,
            ExpectedEffect = "入站抖动 −3 ~ −6 ms",
            Mechanism = "RSC 是为高速下载设计的：网卡收到一个 TCP 段后不立刻上交，而是等一小段时间，尝试把后续的段拼成一个大段。Minecraft 每 50 ms 才发来几十字节的小包，几乎合并不上，等待定时器却把原本匀速到达的实体位移包变成“等待—突发”的节奏，打乱客户端的 3 刻插值，高速横移时更容易吞刀。",
            Changes =
            [
                "全局：netsh int tcp set global rsc=disabled（决定性开关，关闭后所有网卡上的 RSC 都不再工作）",
                "各物理网卡：Disable-NetAdapterRsc（IPv4 与 IPv6）。个别网卡驱动不接受这项设置，会自动跳过，不影响效果",
            ],
            Caution = "只有网卡自身的 RSC 开关被改动时才会重启该网卡。",
            Reference = "论文 §4.5，表 1 第 4 项",
            RestartsNetwork = true,
        }),

        new NicAdvancedPropertyTweak(
            new TweakDescriptor
            {
                Id = Ids.InterruptModeration,
                Title = "禁用网卡中断节流",
                Summary = "收到数据包后立即触发中断，不再攒批。",
                Category = TweakCategory.Network,
                Rating = ImpactRating.Moderate,
                ExpectedEffect = "收发尾延迟 −0.5 ~ −2.0 ms",
                Mechanism = "中断节流（Interrupt Moderation）会把多次硬件中断攒成一批再通知系统，延迟通常为 50～500 微秒，高负载下可达 1～2 毫秒。这对下载吞吐有利，对游戏这种零星小包则只会增加延迟。",
                Changes = ["网卡高级属性 *InterruptModeration → 0（关闭）"],
                Caution = "大流量下载时 CPU 的中断负载会略有上升。",
                Reference = "论文 §4.5，表 1 第 5 项",
                RestartsNetwork = true,
            },
            ["*InterruptModeration"],
            "0",
            "没有网卡提供“中断节流”设置（Wi-Fi 网卡通常没有此项）。"),

        new NicAdvancedPropertyTweak(
            new TweakDescriptor
            {
                Id = Ids.Eee,
                Title = "禁用节能以太网（EEE）",
                Summary = "不让有线网卡在空闲间隙进入低功耗休眠。",
                Category = TweakCategory.Network,
                Rating = ImpactRating.Moderate,
                ExpectedEffect = "消除链路唤醒抖动",
                Mechanism = "节能以太网（802.3az / Green Ethernet）会让网卡物理层芯片在没有数据的间隙进入低功耗状态。你突然点下左键发出一个孤立的攻击包时，要先把链路唤醒，多花几十微秒到亚毫秒，包间隔也因此抖动。",
                Changes = ["网卡高级属性 *EEE / EEELinkAdvertisement / AdvancedEEE / EnableGreenEthernet → 0（关闭，只修改网卡实际提供的项）"],
                Caution = "有线网卡的空闲功耗略有上升。",
                Reference = "论文 §4.5，表 1 第 5 项",
                RestartsNetwork = true,
            },
            ["*EEE", "EEELinkAdvertisement", "AdvancedEEE", "EnableGreenEthernet"],
            "0",
            "没有网卡提供节能以太网设置（只有有线网卡有此项）。"),

        new QosDscpTweak(new TweakDescriptor
        {
            Id = Ids.QosDscp,
            Title = "游戏流量优先标记（DSCP 46）",
            Summary = "给 javaw.exe 发出的包打上最高优先级标记，Wi-Fi 下直接进入语音队列。",
            Category = TweakCategory.Network,
            Rating = ImpactRating.Significant,
            ExpectedEffect = "Wi-Fi 发射 P99 抖动 −15 ~ −22 ms",
            Mechanism = "这条 QoS 策略让 Windows 在 javaw.exe 发出的每个 TCP 包的 IP 头里写入 DSCP 46（加速转发 EF）。按 Wi-Fi 多媒体（WMM）标准，无线网卡会在发射时把这类帧从“尽力而为”队列（竞争窗口上限 1023 个时隙）换到“语音”队列（上限 7 个时隙），攻击包在拥挤的无线环境里几乎不用排队。有线环境下，支持 DiffServ / SQM 的路由器也会让它越过下载大包。",
            Changes =
            [
                "New-NetQosPolicy “Crisps_Minecraft_Java_DSCP46”：javaw.exe、TCP、DSCP 46、所有网络类型",
                @"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\QoS → “Do not use NLA” = “1”（确保家庭 / 公用网络下同样打标记）",
                "网卡的“QoS 数据包计划程序”被取消绑定时重新绑定（否则策略不生效）",
            ],
            Caution = "只匹配 javaw.exe。如果启动器用 java.exe 启动游戏，请在启动器里改用 javaw.exe。",
            Reference = "论文 §4.5，表 1 第 2 项",
        }),

        // ------------------------------------------------------------------ 电源
        new PowerPlanTweak(
            new TweakDescriptor
            {
                Id = Ids.PowerPlan,
                Title = "高性能电源策略",
                Summary = "防止游戏的网络线程被调度到能效核，并减少处理器唤醒延迟。",
                Category = TweakCategory.Power,
                // 论文给出的收益来自大小核处理器；非混合架构上默认不纳入一键优化。
                Tier = system.IsHybridCpu ? TweakTier.Recommended : TweakTier.Optional,
                Rating = ImpactRating.Moderate,
                ExpectedEffect = "大小核处理器尾部毛刺 −2 ~ −4 ms",
                Mechanism = "在 Intel 12 代及以后的大小核处理器上，负责收发攻击包的 Netty IO 线程平均占用率不到 2%，默认的平衡策略下偶尔会被当作后台任务迁到能效核（E-Core），一次跨簇迁移就多出 3～6 毫秒。高性能策略下调度器优先使用性能核。系统提供“高性能”电源方案时切换到该方案；否则把“电源模式”设为“最佳性能”。",
                Changes =
                [
                    "系统提供高性能 / 卓越性能电源方案时：切换为该方案",
                    "否则：电源模式（当前供电方式）→ 最佳性能",
                ],
                Caution = system.IsHybridCpu
                    ? "发热与耗电会增加。笔记本请在接通电源时使用。"
                    : "本机不是大小核处理器，此项收益有限，默认不包含在一键优化中。发热与耗电会增加。",
                Reference = "论文 §4.3.4，表 1 第 6 项",
            },
            SystemInfo.IsOnAcPower),

        new UsbSuspendTweak(new TweakDescriptor
        {
            Id = Ids.UsbSuspend,
            Title = "关闭 USB 选择性暂停",
            Summary = "不让系统为了省电而挂起鼠标所在的 USB 端口。",
            Category = TweakCategory.Power,
            Rating = ImpactRating.Minor,
            ExpectedEffect = "降低输入方差抖动",
            Mechanism = "USB 选择性暂停允许系统把空闲的 USB 设备单独挂起。关闭它可以避免端口在短暂静止后被挂起又唤醒带来的输入抖动。论文同时建议把鼠标回报率固定在 1000 Hz：1.8.9 使用的 LWJGL 2 输入栈处理不了 4000～8000 Hz 的报文洪流，盲目调高反而诱发微卡顿。",
            Changes = ["当前电源方案 → USB 设置 → USB 选择性暂停设置 = 已禁用（接通电源与使用电池）"],
            Reference = "论文 §4.2",
        }),

        // ------------------------------------------------------------ 反模式修复
        new BcdBooleanTweak(
            new TweakDescriptor
            {
                Id = Ids.RepairHpet,
                Title = "移除强制 HPET 时钟",
                Summary = "useplatformclock 会让 Java 的计时调用慢约 50 倍。",
                Category = TweakCategory.Kernel,
                Kind = TweakKind.Repair,
                Rating = ImpactRating.Repair,
                ExpectedEffect = "消除 +10 ~ +18 ms 帧抖动",
                Mechanism = "bcdedit /set useplatformclock true 会强制 Windows 放弃 CPU 内置的恒定时间戳计数器（TSC），改用主板上的 HPET 作为系统时钟源。Minecraft 每一帧都会成百上千次调用 System.nanoTime()，它在 Windows 上就是 QueryPerformanceCounter：TSC 模式下一次约 20～30 纳秒，HPET 模式下暴涨到 1200～1800 纳秒。结果是帧生成时间方差激增、1% Low 帧断崖下跌。",
                Changes = ["bcdedit /deletevalue {current} useplatformclock"],
                Reference = "论文 §4.3.2，表 1 第 16 项",
                RequiresReboot = true,
            },
            BcdElements.UsePlatformClock,
            desired: false,
            optimizedText: "未强制 HPET（使用默认的 TSC 时钟源）",
            notOptimizedText: "检测到 useplatformclock = Yes：系统被强制使用 HPET"),

        new AutoTuningRepair(new TweakDescriptor
        {
            Id = Ids.RepairAutoTuning,
            Title = "恢复接收窗口自动调节",
            Summary = "autotuninglevel 被禁用会把 TCP 接收窗口锁死在 64 KB。",
            Category = TweakCategory.Network,
            Kind = TweakKind.Repair,
            Rating = ImpactRating.Repair,
            ExpectedEffect = "消除 +8 ~ +15 ms 队头阻塞",
            Mechanism = "一些过时教程用 netsh int tcp set global autotuninglevel=disabled 关掉了接收窗口缩放。传送、快速跑图或加载大地图时，体积庞大的区块数据会在一个往返时间内把 64 KB 的窗口填满，服务端只能暂停发送——而玩家移动包和击退包走的是同一条 TCP 连接，于是被一起堵住（队头阻塞）。",
            Changes = ["netsh int tcp set global autotuninglevel=normal"],
            Reference = "论文 §4.4.2，表 1 第 15 项",
        }),

        new Bbr2LoopbackRepair(new TweakDescriptor
        {
            Id = Ids.RepairBbr2Loopback,
            Title = "规避 BBRv2 回环停滞",
            Summary = "BBRv2 与回环大 MTU 同时开启会让 127.0.0.1 卡顿，1.8.9 首当其冲。",
            Category = TweakCategory.Network,
            Kind = TweakKind.Repair,
            Rating = ImpactRating.Repair,
            ExpectedEffect = "1.8.9 本地 P99 消除约 +19 ms",
            Mechanism = "Windows 11 的 BBRv2 在处理开启了大 MTU 的本地回环接口时存在缺陷，会出现传输停滞和延迟尖峰。MC 1.8.9 运行在 Java 8 上，每挥一刀，主线程都要往 127.0.0.1 的回环套接字写一个字节来唤醒网络线程；单人模式的内置服务端也走回环。所以在没有关闭回环大 MTU 的情况下启用 BBRv2，等于直接在客户端内部制造卡顿。本项只在检测到系统正在使用 BBRv2 时才需要处理，做法是关闭回环大 MTU，不改动你选择的拥塞算法。",
            Changes =
            [
                "netsh int ipv4 set global loopbacklargemtu=disable",
                "netsh int ipv6 set global loopbacklargemtu=disable",
            ],
            Reference = "论文 §4.4.1，表 1 第 17 项",
            Windows11Only = true,
        }),

        new RssRepair(new TweakDescriptor
        {
            Id = Ids.RepairRss,
            Title = "恢复接收端缩放（RSS）",
            Summary = "RSS 被关闭后，所有入站包的处理会挤在同一个核心上。",
            Category = TweakCategory.Network,
            Kind = TweakKind.Repair,
            Rating = ImpactRating.Repair,
            ExpectedEffect = "避免单核中断拥塞",
            Mechanism = "接收端缩放把网卡收包的协议处理分散到多个核心。一些“优化包”会把它关掉；论文的调优基线明确要求保持 RSS 开启，否则网络中断与延迟过程调用会和其它中断挤在同一个核心上。",
            Changes =
            [
                "netsh int tcp set global rss=enabled",
                "网卡高级属性 *RSS → 1（开启）",
            ],
            Reference = "论文 §4.5、§8.1",
            RestartsNetwork = true,
        }),

        new RegistryValueTweak(
            new TweakDescriptor
            {
                Id = Ids.RepairMouseQueue,
                Title = "恢复鼠标输入队列容量",
                Summary = "缩小 MouseDataQueueSize 不会降低延迟，只会在卡顿时丢失鼠标位移。",
                Category = TweakCategory.DisplayInput,
                Kind = TweakKind.Repair,
                Rating = ImpactRating.Repair,
                ExpectedEffect = "避免卡顿时丢失鼠标位移",
                Mechanism = "MouseDataQueueSize 是内核鼠标环形缓冲区的容量上限（默认 100），不是数据必须排队的长度。只要游戏主线程没有卡住，缓冲区里通常只有 1～2 个事件，把上限改小在正常帧率下的延迟收益是 0；但当 JVM 发生一次短暂的垃圾回收停顿时，缓冲区会被填满，多出来的鼠标报文被直接丢弃，表现为视角突然“吞”掉一段位移。",
                Changes = [@"HKLM\SYSTEM\CurrentControlSet\Services\mouclass\Parameters → MouseDataQueueSize = 100（DWORD）"],
                Reference = "论文 §4.2",
                RequiresReboot = true,
            },
            RegHive.LocalMachine,
            MouClassKey,
            "MouseDataQueueSize",
            RegValue.DWord(100))
        {
            WindowsDefault = RegValue.DWord(100),
            IsOptimized = value => value is null || (value.Kind == RegKind.DWord && value.Number >= 100),
            Describe = value => value switch
            {
                null => "未设置（驱动默认 100）",
                { Kind: RegKind.DWord, Number: < 100 } => $"{value.Number}（被缩小，默认 100）",
                { Kind: RegKind.DWord } => value.Number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                _ => value.ToDisplayString(),
            },
        },
    ];
}
