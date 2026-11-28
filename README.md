<div align="center">

<img src="src/CrispsOptimizer/Assets/AppIcon.png" width="104" alt="Crisps 香酥优化器图标" />

# Crisps 香酥优化器

**为《Minecraft: Java Edition》PvP 准备的 Windows 系统调优工具**<br/>
一键应用经研究论证的调优基线，一键还原到你原来的配置。

[![Release](https://img.shields.io/github/v/release/TinypxNetwork/CrispsOptimizer?label=release&color=F7630C)](https://github.com/TinypxNetwork/CrispsOptimizer/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/TinypxNetwork/CrispsOptimizer/total?label=downloads&color=0078D4)](https://github.com/TinypxNetwork/CrispsOptimizer/releases)
[![Platform](https://img.shields.io/badge/Windows-10%20%7C%2011%20·%20x64-0078D4)](#下载与使用)
[![WinUI 3](https://img.shields.io/badge/WinUI%203-Windows%20App%20SDK%202.7-0F6CBD)](https://learn.microsoft.com/windows/apps/winui/winui3/)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/)
[![Tests](https://img.shields.io/badge/tests-115%20passing-2EA043)](#验证范围)
[![License](https://img.shields.io/badge/license-MIT-green)](LICENSE)
[![Paper](https://img.shields.io/badge/paper-Hitreg%20Research-8250DF)][paper]

[**下载**](https://github.com/TinypxNetwork/CrispsOptimizer/releases/latest) ·
[优化清单](#优化清单) ·
[不做什么](#不做什么) ·
[还原机制](#还原机制) ·
[常见问题](#常见问题) ·
[研究论文][paper] ·
[English](#english)

<br/>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/home-dark.png">
  <source media="(prefers-color-scheme: light)" srcset="docs/screenshots/home-light.png">
  <img src="docs/screenshots/home-dark.png" width="860" alt="Crisps 香酥优化器主页">
</picture>

</div>

<br/>

## 这是什么

网上流传的“PvP 优化包”“Regedit”“TCP Tweaker”里，大部分配置对 Minecraft Java 版没有任何作用，少数还会帮倒忙。

这个工具的依据是一篇公开的研究论文：[《操作系统级配置调优对 Minecraft: Java Edition 命中判定（Hitreg）与攻击博弈体验（Hit）的作用机理研究》][paper]。论文沿着“显示 → 输入 → 内核调度 → 网络栈 → 服务端仲裁”整条链路，逐项审计了这些配置在 Windows 里到底做了什么。程序只实现论文认定有效的那一部分，把认定无效的检测出来告诉你，并且保证每一步都能撤回。

<table>
  <tr>
    <td width="50%" valign="top">
      <h4>⚡ 一键优化</h4>
      应用全部勾选的优化项，顺带修复检测到的负优化配置。动手之前，先把每一项的原始值保存下来。
    </td>
    <td width="50%" valign="top">
      <h4>↩️ 关闭优化</h4>
      把本程序改过的设置还原成优化之前的<b>原始配置</b>。不是 Windows 默认值，是你原来的值。
    </td>
  </tr>
  <tr>
    <td valign="top">
      <h4>🎚️ 逐项开关</h4>
      每个开关都对应系统的真实状态：打开即应用，关闭即还原。展开能看到原理、当前值和具体会改什么。
    </td>
    <td valign="top">
      <h4>🩺 环境体检</h4>
      只读检测，列出各项现状，并指出系统里那些流传很广、却对 MC Java 版不起作用的“安慰剂”配置。
    </td>
  </tr>
  <tr>
    <td valign="top">
      <h4>🧯 负优化修复</h4>
      强制 HPET、关闭接收窗口自动调节、缩小鼠标队列……其它“优化包”留下的坑，检测到才处理。
    </td>
    <td valign="top">
      <h4>🧪 演示模式</h4>
      用 <code>--demo</code> 启动，所有操作都作用在一台模拟的电脑上，可以放心把整个流程点一遍。
    </td>
  </tr>
</table>

> [!NOTE]
> **它不是外挂，也做不到外挂的事。** 程序只修改 Windows 自己提供的系统设置，不碰游戏文件、游戏进程和网络数据包。这些调优消除的是你自己电脑上多余的排队和抖动；它突破不了服务端的 3.00 格攻击距离，也减少不了击退。

## 截图

<table>
  <tr>
    <td width="50%" align="center">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/tweaks-dark.png">
        <source media="(prefers-color-scheme: light)" srcset="docs/screenshots/tweaks-light.png">
        <img src="docs/screenshots/tweaks-dark.png" alt="优化项目">
      </picture>
      <br/><sub><b>优化项目</b> · 每个开关都是系统的真实状态</sub>
    </td>
    <td width="50%" align="center">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/detail-dark.png">
        <source media="(prefers-color-scheme: light)" srcset="docs/screenshots/detail-light.png">
        <img src="docs/screenshots/detail-dark.png" alt="展开详情">
      </picture>
      <br/><sub><b>展开详情</b> · 原理、当前值、会修改什么</sub>
    </td>
  </tr>
  <tr>
    <td align="center">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/optimized-dark.png">
        <source media="(prefers-color-scheme: light)" srcset="docs/screenshots/optimized-light.png">
        <img src="docs/screenshots/optimized-dark.png" alt="优化完成">
      </picture>
      <br/><sub><b>优化完成</b> · 结果、网卡重启与重启提示</sub>
    </td>
    <td align="center">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/audit-dark.png">
        <source media="(prefers-color-scheme: light)" srcset="docs/screenshots/audit-light.png">
        <img src="docs/screenshots/audit-dark.png" alt="环境体检">
      </picture>
      <br/><sub><b>环境体检</b> · 负优化与安慰剂配置检测</sub>
    </td>
  </tr>
</table>

<sub>截图取自演示模式，跟随你的 GitHub 主题显示深色或浅色版本。</sub>

## 下载与使用

到 [**Releases**](https://github.com/TinypxNetwork/CrispsOptimizer/releases/latest) 页下载，两个文件内容完全相同，任选其一：

| 文件 | 大小 | 适合 |
| --- | --- | --- |
| `CrispsOptimizer-1.0.0-win-x64.zip` | 27 MB | 任何 Windows 都能直接解压 |
| `CrispsOptimizer-1.0.0-win-x64.7z` | 18 MB | 想要更小的下载。新版 Windows 11 的资源管理器可以直接打开（已在 25H2 上验证），其它系统需要 7-Zip、Bandizip 之类的解压软件 |

**系统要求**：Windows 10 1809 及以上或 Windows 11，64 位（x64）。免安装，不需要另装 .NET 或任何运行库。

1. **整包解压**到一个文件夹，运行里面的 `CrispsOptimizer.exe`。
2. 在 UAC 提示里选“是”。选“否”也能打开，只是进入只读模式：能看检测结果，不能修改。
3. 点 **一键优化**。
4. 按提示**重启 Windows**，让内核相关的几项生效。
5. 想恢复原样，点 **关闭优化**。

> [!IMPORTANT]
> 不要在压缩包里直接双击，也不要只把 exe 拷出来——它需要同目录下的其它文件。

> [!WARNING]
> 应用网卡相关的优化时，网卡可能会重启，网络会断几秒。**请先退出正在联机的游戏。**

> [!TIP]
> 请用“重启”，不要“关机再开机”。开着快速启动时，关机并不会重新加载内核配置。
>
> 程序没有代码签名，首次运行可能被 SmartScreen 拦一下：点“更多信息 → 仍要运行”。

## 优化清单

下表的顺序就是“一键优化”的执行顺序，还原时相反。“论文依据”链接到论文对应章节；“估计收益”是论文蒙特卡洛仿真给出的数字，**不是本程序的实测**。

### 推荐项

默认包含在一键优化中。

| 优化项 | 具体修改 | 论文依据 | 估计收益 | 备注 |
| --- | --- | --- | --- | --- |
| **OpenGL 呈现挂接 DXGI 交换链** | NVIDIA 驱动里 `javaw.exe` 的“Vulkan/OpenGL 呈现方法”设为“优先分层在 DXGI 交换链上” | [§4.1] · [表 1][§5] #1 | 呈现延迟 −10 ~ −14 ms | 仅 NVIDIA；重启游戏生效 |
| **窗口化游戏优化** | `HKCU\…\DirectX\UserGpuPreferences` 中 `SwapEffectUpgradeEnable=1` | [§4.1] · [§8.1] | 与上一项配合 | 仅 Win11 22H2+ |
| **关闭鼠标加速** | 指针加速参数置 0（即关闭“提高指针精确度”） | [§4.2] | 微弱正向 | 桌面光标手感会变 |
| **解除时钟分辨率进程隔离** | `HKLM\…\Session Manager\kernel\GlobalTimerResolutionRequests=1` | [§4.3.1] · [表 1][§5] #3 | P99 −5 ~ −8 ms | 仅 Win11；需重启 |
| **解除多媒体网络限流** | `…\Multimedia\SystemProfile\NetworkThrottlingIndex=0xFFFFFFFF` | [§4.3.3] · [表 1][§5] #7 | −1 ~ −3 ms | 需重启 |
| **后台 CPU 保留配额调至下限** | `…\SystemProfile\SystemResponsiveness=10`（不是 0，0 会被内核回退为 20） | [§4.3.3] · [表 1][§5] #8 | 微弱正向 | 需重启 |
| **禁用接收段合并（RSC）** | 全局 `rsc=disabled`，并逐网卡 `Disable-NetAdapterRsc` | [§4.5] · [表 1][§5] #4 | 入站抖动 −3 ~ −6 ms | 见 [RSC 的处理](#rsc-的处理) |
| **禁用网卡中断节流** | 网卡属性 `*InterruptModeration=0` | [§4.5] · [表 1][§5] #5 | −0.5 ~ −2 ms | 会重启网卡 |
| **禁用节能以太网** | `*EEE` / `EEELinkAdvertisement` / `AdvancedEEE` / `EnableGreenEthernet` 置 0 | [§4.5] · [表 1][§5] #5 | 温和正向 | 会重启网卡 |
| **游戏流量优先标记** | QoS 策略：`javaw.exe`、TCP、DSCP 46；并写入 `Do not use NLA=1` | [§4.5] · [表 1][§5] #2 | Wi-Fi 下 P99 −15 ~ −22 ms | 只匹配 `javaw.exe` |
| **关闭 USB 选择性暂停** | 当前电源方案的 USB 选择性暂停设为禁用 | [§4.2] | 微弱正向 | |

### 可选项

默认不包含，需要自己勾选。

| 优化项 | 具体修改 | 为什么是可选 |
| --- | --- | --- |
| **高性能电源策略** | 有高性能电源方案就切换过去；没有则把“电源模式”设为最佳性能 | 论文里的收益来自大小核处理器（防止网络线程被调度到 E-Core，[§4.3.4]）。检测到大小核时自动升为推荐项 |
| **禁用动态时钟节拍** | `bcdedit /set disabledynamictick yes` | 只建议电源充足的台式机使用，会增加空闲功耗 |

### 负优化修复

只在检测到问题时才处理。

| 修复项 | 检测条件 | 修复方式 | 论文依据 |
| --- | --- | --- | --- |
| **移除强制 HPET 时钟** | BCD 中 `useplatformclock = Yes` | 删除该元素 | [§4.3.2] · [表 1][§5] #16 |
| **恢复接收窗口自动调节** | `autotuninglevel` 不是 `normal` | 设回 `normal` | [§4.4.2] · [表 1][§5] #15 |
| **规避 BBRv2 回环停滞** | 正在使用 BBRv2 且回环大 MTU 开启 | 关闭 IPv4 / IPv6 回环大 MTU（不替你改拥塞算法） | [§4.4.1] · [表 1][§5] #17 |
| **恢复接收端缩放（RSS）** | 全局或网卡上的 RSS 被关闭 | 重新开启 | [§4.5] · [§8.1] |
| **恢复鼠标输入队列容量** | `MouseDataQueueSize` 小于 100 | 设回 100 | [§4.2] |

### 运行期间的辅助

**保持最高时钟分辨率**：让本程序在后台持有 0.5 ms 时钟，并声明“始终采纳本进程的时钟请求”（Windows 11 会忽略被遮挡窗口的请求）。只在程序开着的时候生效，关掉即撤销，不改任何系统设置。

## 不做什么

**论文证伪的“安慰剂”**（[表 1][§5] #10 ~ #14）。体检页会告诉你系统里有没有它们，但程序不会去写：

| 配置 | 为什么没用 |
| --- | --- |
| 接口注册表 `TCPNoDelay=1` | Minecraft 的网络层已经在套接字上硬编码开启了 `TCP_NODELAY`，注册表里的这一项是冗余的 |
| `TcpAckFrequency=1` | 游戏每 50 ms 就有出站包捎带确认，延迟确认的超时也早已缩短到 40 ms，影响不足 0.5 ms |
| `AFD\FastSendDatagramThreshold` | 只作用于 UDP 数据报；Minecraft Java 版联机是纯 TCP |
| `SystemResponsiveness=0` | 越界，会被 `mmcss.sys` 静默回退为默认的 20；合法的最小值是 10 |
| `DefaultTTL` / `MaxUserPort` | 只改变 IP 跳数上限和临时端口池大小，与一条持久的游戏连接无关 |

**关闭 VBS / 内存完整性。** 论文的结论是保留 VBS 仍能拿到 93% 以上的收益（[§4.3.4]），所以程序只显示它的状态，不提供关闭开关。

**P-Core 亲和性绑定与中断亲和性分离。** 亲和性不是一项能持久保存的系统设置，需要一个常驻进程盯着 `javaw.exe`。本程序不常驻后台，这部分用“高性能电源策略”代替。

**任何越界的东西。** 不修改游戏文件和 JVM 参数，不注入、不读写游戏内存，不拦截或延迟网络数据包，不改变系统时钟流速，不联网。

## 还原机制

```mermaid
flowchart LR
    A["读取当前值"] --> B["写入备份并落盘"]
    B --> C["修改系统设置"]
    C --> D["复查是否生效"]
    D -. "关闭优化" .-> E["归档当前备份"]
    E --> F["写回原始值"]
    F --> G["删除备份条目"]
```

- **先备份，再修改。** 每一项在第一次应用之前，把将要改动的全部设置的当前值写入备份文件，落盘之后才动系统。中途崩溃也不丢原始值。
- **原始备份只写一次。** 重复点一键优化不会用“已经优化过的值”覆盖它。之后新插上的网卡会被补进备份，已有条目不变。
- **不存在就是不存在。** 优化前没有的注册表值，还原时是删除，而不是写回某个默认值。
- **本来就是优化状态的项不碰。** 不改动，也不产生备份；关闭优化时它保持原样——那就是你的“原来配置”。
- **用户级设置按账户分开。** 指针、图形偏好按用户 SID 存放，同一台电脑上的不同账户互不覆盖。
- **单项失败互不牵连。** 失败的项保留备份可以重试，其余项照常完成。
- **备份目录加固。** 仅 SYSTEM / Administrators 可写。还原时对备份内容做白名单校验，被篡改的备份不能让程序写入不属于该项的设置。
- **备份丢了也有退路。** 设置页的“恢复 Windows 默认值”不依赖备份。
- **还可以再加一道保险。** 设置页里可以打开“一键优化前创建系统还原点”（默认关闭）。

| 内容 | 位置 |
| --- | --- |
| 原始配置备份 | `C:\ProgramData\CrispsOptimizer\backup.json` |
| 每次还原前的归档（保留最近 20 份） | `C:\ProgramData\CrispsOptimizer\history\` |
| 运行日志 | `%LOCALAPPDATA%\CrispsOptimizer\logs\` |
| 界面偏好与勾选状态 | `%LOCALAPPDATA%\CrispsOptimizer\settings.json` |

### RSC 的处理

真机测试中，一块 Realtek Wi-Fi 7 网卡的 RSC 配置为开启、实际却因为与网络过滤驱动不兼容而没有生效（`WFPCompatibility`），并且驱动拒绝单独修改这项设置。所以实现上：

1. 先关**全局开关**。它是决定性的，这一步失败才算整项失败；
2. 逐网卡的开关尽力而为。网卡拒绝时不算失败，只在结果里注明；
3. 只有确实改动成功的网卡才会被重启；
4. 状态以全局开关为准，并显示每块网卡 RSC 的**实际生效情况和原因**。

## 常见问题

<details>
<summary><b>这算作弊吗？会不会被服务器封禁？</b></summary>
<br/>

程序改的都是 Windows 公开提供的系统设置：注册表、网卡属性、电源选项、显卡驱动配置。它不接触游戏进程，不修改游戏文件，也不处理任何网络数据包。论文 [§7.2] 专门讨论了合规边界。

但每个服务器的规则由服务器自己决定，本项目没法替任何服务器作保证。拿不准的时候，以服务器的规则为准。
</details>

<details>
<summary><b>为什么一个优化器有 70 MB？</b></summary>
<br/>

因为它把运行所需的东西全都带上了，所以你不需要安装任何运行库：

| 组成 | 大小 |
| --- | --- |
| WinUI 3 / Windows App SDK 运行时（界面框架本身） | 约 55 MB |
| .NET 运行时 | 约 14 MB |
| 本程序自己的代码 | 约 1.4 MB |

WinUI 3 不是 Windows 的一部分，每个程序都得自带一份。发布时已经裁剪掉没用到的 .NET 代码、只有调试器才用得到的运行时文件，以及 80 多种用不到的界面语言。压缩后下载是 18 ~ 27 MB。
</details>

<details>
<summary><b>支持哪些版本的 Minecraft？需要一直开着吗？</b></summary>
<br/>

只针对 Java 版。调优作用在操作系统层面，和游戏版本、客户端、模组无关；论文覆盖了 1.8.9 与 1.21+ 两个主要的 PvP 世代。

不需要一直开着。设置写入系统后就一直有效，可以关掉程序。唯一的例外是设置页的“保持最高时钟分辨率”，它只在程序运行时起作用。
</details>

<details>
<summary><b>我用的是 AMD / Intel 显卡，或者启动器用 <code>java.exe</code> 启动游戏</b></summary>
<br/>

“OpenGL 呈现挂接 DXGI 交换链”这一项通过 NVIDIA 驱动实现，其它显卡上会显示为“不适用”，其余各项不受影响。

“游戏流量优先标记”的 QoS 策略只匹配 `javaw.exe`。启动器如果用 `java.exe` 启动游戏，需要在启动器里改用 `javaw.exe`。
</details>

<details>
<summary><b>优化之后感觉不出变化</b></summary>
<br/>

先确认已经**重启**过 Windows，有几项要重启才生效。

收益取决于你原来的瓶颈在哪里：用拥塞 Wi-Fi 的、用笔记本的、之前装过其它“优化包”的电脑，变化通常更明显；本来就配置得当的有线台式机，可改进的余地有限。表里的数字是论文的仿真估计，不是对你这台电脑的承诺。
</details>

<details>
<summary><b>怎么彻底卸载？</b></summary>
<br/>

先点“关闭优化”还原配置，然后删掉程序文件夹。想连记录一起清掉，再删除 `C:\ProgramData\CrispsOptimizer` 和 `%LOCALAPPDATA%\CrispsOptimizer`（用过演示模式的话还有 `%TEMP%\CrispsOptimizer.Demo`）。程序不在别处留下文件，也没有后台服务和开机启动项。
</details>

<details>
<summary><b>其它限制</b></summary>
<br/>

- “高性能电源策略”在只有平衡方案的设备上改的是“电源模式”，它按供电方式分别保存：使用电池时不会去改，还原也需要在与应用时相同的供电方式下进行。
- 以另一个管理员账户的凭据提权运行时（标准用户常见），指针和图形偏好这两项用户级设置会判为不适用，不会改错账户。
</details>

## 命令行参数

| 参数 | 作用 |
| --- | --- |
| `--demo` | 演示模式，模拟一台出厂状态的电脑 |
| `--demo toxic` | 演示模式，模拟一台被其它“优化包”改坏的电脑，用来看负优化检测与修复 |
| `--no-elevate` | 不请求提权，直接以只读模式启动 |
| `--new-instance` | 与 `--no-elevate` 同用：允许这个只读实例与已在运行的实例并存（排查问题用） |
| `--page home\|tweaks\|audit\|settings` | 启动后直接打开某一页 |
| `--theme light\|dark` | 仅本次运行使用指定主题 |

## 从源码构建

需要 [.NET SDK](https://dotnet.microsoft.com/download) 10 或更高版本（本仓库用 11.0.100 构建验证）。Windows App SDK 通过 NuGet 获取，不需要安装 Visual Studio。

```powershell
.\build.ps1                    # 测试 → 裁剪发布 → dist\ 下生成 .zip、.7z 和可直接运行的文件夹
.\build.ps1 -Arch arm64        # ARM64（未实机验证）
.\build.ps1 -SkipTests -NoZip
```

日常开发：

```powershell
dotnet test  tests\CrispsOptimizer.Core.Tests
dotnet build src\CrispsOptimizer -c Debug
dotnet run --project tools\CrispsOptimizer.Probe -- --report --nvidia   # 只读探测：在控制台打印各项的真实检测结果
```

<details>
<summary><b>工程结构</b></summary>

```
src/CrispsOptimizer.Core/         引擎，不依赖界面
  Platform/                       注册表、进程、PowerShell、电源、鼠标、BCD、DXGI、NVAPI 的封装
  Network/                        网络状态探测与变更（NetAdapter / NetTCPIP / NetQos + netsh）
  Tweaks/                         18 个配置项的逻辑与 TweakCatalog（全部说明文字）
  Engine/                         备份存储、优化 / 还原调度、体检、日志、用户偏好
  Simulation/                     内存里的模拟电脑（演示模式与单元测试共用）
src/CrispsOptimizer/              WinUI 3 界面（MVVM，全部 x:Bind）
tests/CrispsOptimizer.Core.Tests/ 115 个测试
tools/CrispsOptimizer.Probe/      只读探测工具
tools/make-icon.ps1               生成应用图标
tools/escape-glyphs.ps1           把源码里的图标字符转成 \uXXXX 转义
```
</details>

<details>
<summary><b>几个实现上的取舍</b></summary>
<br/>

- **网卡设置走 Windows PowerShell 的官方 cmdlet**（`Disable-NetAdapterRsc`、`New-NetQosPolicy` 等，也就是论文里写的那些命令），而不是自己直接操作 WMI：行为由微软保证。为了不让每次调用都花两三秒加载模块，程序保持一个常驻的隐藏 PowerShell 进程，空闲 90 秒后自动退出。
- **网卡按 InterfaceGuid 定位**，设置对象经管道交给 `Set-*`，不把名字或关键字当参数传：那些参数支持通配符，`*EEE` 会连 `AdvancedEEE` 一起命中。
- **netsh / bcdedit 的输出解析不依赖系统语言**：通过 `chcp 437` 让它们回退为英文，并且只按不会被本地化的元素名匹配。
- **显卡枚举用 DXGI 而不是 WMI**：`Win32_VideoController` 在装了虚拟显示适配器的机器上实测要 8 秒多。
- **NVIDIA 驱动配置走 NVAPI**，结构体按官方头文件手工布局；驱动会校验结构体大小，尺寸不符时拒绝执行而不是越界。
- **不把外部文本拼进要执行的内容**：传给 PowerShell 的参数走环境变量里的 JSON，脚本文本本身是固定的；传给 netsh / bcdedit 的参数先过字符白名单。提权后的进程只调用 System32 里的系统工具。
- **发布瘦身写在工程文件里**：从运行时清单中移除调试专用文件，`deps.json` 与磁盘保持一致；构建脚本会再核对一遍。
</details>

## 验证范围

哪些验证过、哪些没有，如实列在这里。测试机是一台 Windows 11 25H2 笔记本（AMD 处理器、NVIDIA RTX 50 系独显、Realtek Wi-Fi 7 网卡）。

| 已验证 | 方式 |
| --- | --- |
| 备份、还原、失败隔离与各种边界情况 | 115 个单元测试，针对模拟电脑运行 |
| 与真实 PowerShell 的通信协议 | 测试直接启动 `powershell.exe`（中文往返、报错、取消、回退） |
| 全部检测逻辑 | 测试机，只读 |
| 一键优化的真实写入 | 测试机：10 项全部成功，包括网卡拒绝单独修改 RSC 时的回退路径 |
| 关闭优化的真实还原 | 测试机：10 项全部还原成功 |
| NVIDIA 驱动配置读写 | 测试机：写入后读回一致 |
| 界面流程 | 演示模式下经 UI 自动化完整走通，含负优化场景与深浅两种主题 |
| 发布包 | `.zip` 与 `.7z` 用资源管理器的解压引擎解出后逐文件比对一致，并从解压目录启动运行 |

| 未验证 | 说明 |
| --- | --- |
| Windows 10 | 代码按版本号做了分支（时钟隔离、窗口化优化、BBRv2 三项在 Win10 上判为不适用），但没有在 Win10 真机上运行过 |
| ARM64 | 能构建，没有运行过；NVAPI 部分在 ARM64 上自动停用 |
| 大小核处理器、台式机、AMD / Intel 独显 | 手头没有对应的设备 |
| 论文中的延迟数字 | 那是论文的蒙特卡洛仿真结果。本程序没有测量能力，主页上也是这样标注的 |

遇到问题或者在上面这些环境里跑通了，欢迎到 [Issues](https://github.com/TinypxNetwork/CrispsOptimizer/issues) 说一声。

## 研究依据

**[Minecraft-Windows-Hitreg-Research][paper]** —— 论文全文、蒙特卡洛仿真代码与只读诊断脚本。

> 操作系统级配置调优对《Minecraft: Java Edition》命中判定（Hitreg）与攻击博弈体验（Hit）的作用机理研究：基于 Windows 10 与 Windows 11 内核及网络栈的跨代对比分析

- [阅读论文全文][paper-full]
- [第 5 章：常见优化器配置项的审计矩阵（表 1）][§5]，本程序每一项的出处
- [第 6 章：仿真实验与量化评估][§6]，本页所有“估计收益”数字的来源
- [第 8.1 节：分系统的可逆调优基线][§8.1]，一键优化所实现的那份清单

## 许可

代码以 [MIT License](LICENSE) 开源。论文与图表在其[自己的仓库][paper]中以 CC BY 4.0 发布。

发布包内附带的运行时组件（.NET、Windows App SDK / WinUI 3、CommunityToolkit.Mvvm 等）各自遵循其许可，见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

Minecraft 是 Mojang Synergies AB 的商标。本项目不是 Minecraft 官方产品，未获 Mojang 或 Microsoft 认可，也与它们没有关联。

<div align="center">
<br/>
<sub>由 <a href="https://www.tinypx.net">TinyPx</a> 出品</sub>
</div>

---

## English

**Crisps Optimizer** is a WinUI 3 tool that tunes Windows 10 / 11 for *Minecraft: Java Edition* PvP. It applies the OS-level baseline from the research paper [Minecraft-Windows-Hitreg-Research][paper] with one click, and restores your original configuration with another.

- **Evidence-based.** Only the tweaks the paper found effective are implemented: OpenGL presentation on a DXGI swap chain, timer-resolution isolation, RSC, interrupt moderation, DSCP 46 marking for `javaw.exe`, and a few more. The popular placebos (`TCPNoDelay`, `TcpAckFrequency`, `FastSendDatagramThreshold`, `SystemResponsiveness=0`) are detected and reported, never written.
- **Reversible.** Every original value is saved to disk before anything is changed. "Turn off" restores exactly what you had, not Windows defaults.
- **Not a cheat.** It changes Windows settings only. It never touches the game's files, process or packets, and it cannot extend reach or reduce knockback.
- **Self-contained.** No installer and no runtime to install. Download from [Releases](https://github.com/TinypxNetwork/CrispsOptimizer/releases/latest), extract everything, run `CrispsOptimizer.exe`.

The user interface is in Simplified Chinese only. Verified on Windows 11 25H2 (x64); Windows 10 and ARM64 builds are untested on real hardware. Licensed under MIT.

[paper]: https://github.com/iDucklinqz/Minecraft-Windows-Hitreg-Research
[paper-full]: https://github.com/iDucklinqz/Minecraft-Windows-Hitreg-Research/blob/main/%E8%AE%BA%E6%96%87_Minecraft_Java%E4%BC%98%E5%8C%96%E5%99%A8%E5%9C%A8Win10%E4%B8%8EWin11%E4%B8%8B%E4%BC%98%E5%8C%96Hitreg%E4%B8%8EHit%E6%9C%BA%E5%88%B6%E7%A0%94%E7%A9%B6.md
[§4.1]: https://github.com/iDucklinqz/Minecraft-Windows-Hitreg-Research/blob/main/%E8%AE%BA%E6%96%87_Minecraft_Java%E4%BC%98%E5%8C%96%E5%99%A8%E5%9C%A8Win10%E4%B8%8EWin11%E4%B8%8B%E4%BC%98%E5%8C%96Hitreg%E4%B8%8EHit%E6%9C%BA%E5%88%B6%E7%A0%94%E7%A9%B6.md#41-显示合成子系统dwmexe--wddm--opengl-呈现管线
[§4.2]: https://github.com/iDucklinqz/Minecraft-Windows-Hitreg-Research/blob/main/%E8%AE%BA%E6%96%87_Minecraft_Java%E4%BC%98%E5%8C%96%E5%99%A8%E5%9C%A8Win10%E4%B8%8EWin11%E4%B8%8B%E4%BC%98%E5%8C%96Hitreg%E4%B8%8EHit%E6%9C%BA%E5%88%B6%E7%A0%94%E7%A9%B6.md#42-人机输入子系统usb-xhci--directinput--raw-input
[§4.3.1]: https://github.com/iDucklinqz/Minecraft-Windows-Hitreg-Research/blob/main/%E8%AE%BA%E6%96%87_Minecraft_Java%E4%BC%98%E5%8C%96%E5%99%A8%E5%9C%A8Win10%E4%B8%8EWin11%E4%B8%8B%E4%BC%98%E5%8C%96Hitreg%E4%B8%8EHit%E6%9C%BA%E5%88%B6%E7%A0%94%E7%A9%B6.md#431-时钟分辨率隔离机制与-globaltimerresolutionrequests
[§4.3.2]: https://github.com/iDucklinqz/Minecraft-Windows-Hitreg-Research/blob/main/%E8%AE%BA%E6%96%87_Minecraft_Java%E4%BC%98%E5%8C%96%E5%99%A8%E5%9C%A8Win10%E4%B8%8EWin11%E4%B8%8B%E4%BC%98%E5%8C%96Hitreg%E4%B8%8EHit%E6%9C%BA%E5%88%B6%E7%A0%94%E7%A9%B6.md#432-致命反模式useplatformclocktrue-对-jvm-systemnanotime-的毁灭性打击
[§4.3.3]: https://github.com/iDucklinqz/Minecraft-Windows-Hitreg-Research/blob/main/%E8%AE%BA%E6%96%87_Minecraft_Java%E4%BC%98%E5%8C%96%E5%99%A8%E5%9C%A8Win10%E4%B8%8EWin11%E4%B8%8B%E4%BC%98%E5%8C%96Hitreg%E4%B8%8EHit%E6%9C%BA%E5%88%B6%E7%A0%94%E7%A9%B6.md#433-mmcss-systemresponsiveness0-越界回退真相与-networkthrottlingindex
[§4.3.4]: https://github.com/iDucklinqz/Minecraft-Windows-Hitreg-Research/blob/main/%E8%AE%BA%E6%96%87_Minecraft_Java%E4%BC%98%E5%8C%96%E5%99%A8%E5%9C%A8Win10%E4%B8%8EWin11%E4%B8%8B%E4%BC%98%E5%8C%96Hitreg%E4%B8%8EHit%E6%9C%BA%E5%88%B6%E7%A0%94%E7%A9%B6.md#434-异构大小核thread-director与-vbs--hvci-安全虚拟化开销
[§4.4.1]: https://github.com/iDucklinqz/Minecraft-Windows-Hitreg-Research/blob/main/%E8%AE%BA%E6%96%87_Minecraft_Java%E4%BC%98%E5%8C%96%E5%99%A8%E5%9C%A8Win10%E4%B8%8EWin11%E4%B8%8B%E4%BC%98%E5%8C%96Hitreg%E4%B8%8EHit%E6%9C%BA%E5%88%B6%E7%A0%94%E7%A9%B6.md#441-跨代重大发现windows-11-bbrv2-回环缺陷对-mc-189java-8的精准反噬
[§4.4.2]: https://github.com/iDucklinqz/Minecraft-Windows-Hitreg-Research/blob/main/%E8%AE%BA%E6%96%87_Minecraft_Java%E4%BC%98%E5%8C%96%E5%99%A8%E5%9C%A8Win10%E4%B8%8EWin11%E4%B8%8B%E4%BC%98%E5%8C%96Hitreg%E4%B8%8EHit%E6%9C%BA%E5%88%B6%E7%A0%94%E7%A9%B6.md#442-tcpackfrequencyauto-tuning-与-afdsys-参数审计
[§4.5]: https://github.com/iDucklinqz/Minecraft-Windows-Hitreg-Research/blob/main/%E8%AE%BA%E6%96%87_Minecraft_Java%E4%BC%98%E5%8C%96%E5%99%A8%E5%9C%A8Win10%E4%B8%8EWin11%E4%B8%8B%E4%BC%98%E5%8C%96Hitreg%E4%B8%8EHit%E6%9C%BA%E5%88%B6%E7%A0%94%E7%A9%B6.md#45-网卡驱动层ndis--miniport与无线有线-qos-队列调度
[§5]: https://github.com/iDucklinqz/Minecraft-Windows-Hitreg-Research/blob/main/%E8%AE%BA%E6%96%87_Minecraft_Java%E4%BC%98%E5%8C%96%E5%99%A8%E5%9C%A8Win10%E4%B8%8EWin11%E4%B8%8B%E4%BC%98%E5%8C%96Hitreg%E4%B8%8EHit%E6%9C%BA%E5%88%B6%E7%A0%94%E7%A9%B6.md#5-主流minecraft-优化器常见配置项全量科学审计矩阵
[§6]: https://github.com/iDucklinqz/Minecraft-Windows-Hitreg-Research/blob/main/%E8%AE%BA%E6%96%87_Minecraft_Java%E4%BC%98%E5%8C%96%E5%99%A8%E5%9C%A8Win10%E4%B8%8EWin11%E4%B8%8B%E4%BC%98%E5%8C%96Hitreg%E4%B8%8EHit%E6%9C%BA%E5%88%B6%E7%A0%94%E7%A9%B6.md#6-离散事件蒙特卡洛仿真实验与量化评估
[§7.2]: https://github.com/iDucklinqz/Minecraft-Windows-Hitreg-Research/blob/main/%E8%AE%BA%E6%96%87_Minecraft_Java%E4%BC%98%E5%8C%96%E5%99%A8%E5%9C%A8Win10%E4%B8%8EWin11%E4%B8%8B%E4%BC%98%E5%8C%96Hitreg%E4%B8%8EHit%E6%9C%BA%E5%88%B6%E7%A0%94%E7%A9%B6.md#72-反作弊合规性与电子竞技伦理边界fair-play-compliance
[§8.1]: https://github.com/iDucklinqz/Minecraft-Windows-Hitreg-Research/blob/main/%E8%AE%BA%E6%96%87_Minecraft_Java%E4%BC%98%E5%8C%96%E5%99%A8%E5%9C%A8Win10%E4%B8%8EWin11%E4%B8%8B%E4%BC%98%E5%8C%96Hitreg%E4%B8%8EHit%E6%9C%BA%E5%88%B6%E7%A0%94%E7%A9%B6.md#81-分系统标准化可逆调优基线参考
