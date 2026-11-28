using CrispsOptimizer.Core.Engine;
using CrispsOptimizer.Core.Network;
using CrispsOptimizer.Core.Platform;
using CrispsOptimizer.Core.Tweaks;

namespace CrispsOptimizer.Core.Tests;

/// <summary>
/// 各优化项自身的判定与边界行为。
/// </summary>
public sealed class TweakTests : IDisposable
{
    private const string Mmcss = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string MouClass = @"SYSTEM\CurrentControlSet\Services\mouclass\Parameters";

    private readonly TestMachine _machine = new();

    public void Dispose() => _machine.Dispose();

    private static ITweak Find(OptimizerEngine engine, string id) => engine.Tweaks.Single(t => t.Descriptor.Id == id);

    private async Task<TweakStatus> StatusAsync(OptimizerEngine engine, string id) =>
        (await engine.GetStatusesAsync(forceRefresh: true))[id];

    // ---------------------------------------------------------------- 系统版本门槛

    [Fact]
    public async Task Windows10上_时钟隔离与窗口化优化判为不适用_其余项正常()
    {
        var engine = _machine.CreateEngine(build: 19045);

        var report = await engine.OptimizeAsync([.. engine.Tweaks.Where(t => t.Descriptor.Tier == TweakTier.Recommended)]);

        Assert.Equal(TweakState.NotApplicable, report.Statuses[TweakCatalog.Ids.GlobalTimerResolution].State);
        Assert.Equal(TweakState.NotApplicable, report.Statuses[TweakCatalog.Ids.WindowedOptimizations].State);
        Assert.Equal(TweakState.NotApplicable, report.Statuses[TweakCatalog.Ids.RepairBbr2Loopback].State);
        Assert.Equal(TweakState.Optimized, report.Statuses[TweakCatalog.Ids.Rsc].State);
        Assert.Equal(TweakState.Optimized, report.Statuses[TweakCatalog.Ids.QosDscp].State);

        // 不适用的项绝不写入：Windows 10 上不应出现 GlobalTimerResolutionRequests。
        Assert.Null(_machine.Registry.GetValue(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "GlobalTimerResolutionRequests"));
        Assert.Equal(0, report.FailedCount);
    }

    [Fact]
    public async Task 窗口化优化在21H2上不适用_在22H2上可用()
    {
        Assert.Equal(TweakState.NotApplicable, (await StatusAsync(_machine.CreateEngine(build: 22000), TweakCatalog.Ids.WindowedOptimizations)).State);
        Assert.Equal(TweakState.NotOptimized, (await StatusAsync(_machine.CreateEngine(build: 22621), TweakCatalog.Ids.WindowedOptimizations)).State);
    }

    // ------------------------------------------------------------------ MMCSS

    [Fact]
    public async Task SystemResponsiveness为0时判为未优化_并说明它是无效值()
    {
        _machine.Registry.SetValue(RegHive.LocalMachine, Mmcss, "SystemResponsiveness", RegValue.DWord(0));
        var engine = _machine.CreateEngine();

        var status = await StatusAsync(engine, TweakCatalog.Ids.SystemResponsiveness);

        Assert.Equal(TweakState.NotOptimized, status.State);
        Assert.Contains("无效值", status.Summary);

        await engine.OptimizeAsync([Find(engine, TweakCatalog.Ids.SystemResponsiveness)]);
        Assert.True(_machine.Registry.GetValue(RegHive.LocalMachine, Mmcss, "SystemResponsiveness")!.IsDWord(10));

        // 还原回用户原来的 0（哪怕它没用）：还原就是还原。
        await engine.RestoreAsync(engine.TweaksWithBackup);
        Assert.True(_machine.Registry.GetValue(RegHive.LocalMachine, Mmcss, "SystemResponsiveness")!.IsDWord(0));
    }

    // ------------------------------------------------------------- 窗口化游戏优化

    [Theory]
    [InlineData(null, "SwapEffectUpgradeEnable=1;")]
    [InlineData("", "SwapEffectUpgradeEnable=1;")]
    [InlineData("VRROptimizeEnable=0;", "VRROptimizeEnable=0;SwapEffectUpgradeEnable=1;")]
    [InlineData("AutoHDREnable=1;SwapEffectUpgradeEnable=0;", "AutoHDREnable=1;SwapEffectUpgradeEnable=1;")]
    [InlineData("swapeffectupgradeenable=0;VRROptimizeEnable=1", "swapeffectupgradeenable=1;VRROptimizeEnable=1;")]
    public void 设置窗口化优化开关时保留字符串里的其它选项(string? before, string expected)
    {
        Assert.Equal(expected, WindowedOptimizationTweak.SetToken(before, WindowedOptimizationTweak.Token, "1"));
    }

    [Fact]
    public async Task 窗口化优化还原后字符串与原来逐字相同()
    {
        const string original = "VRROptimizeEnable=0;AutoHDREnable=1;SwapEffectUpgradeEnable=0;";
        _machine.Registry.SetValue(RegHive.CurrentUser, WindowedOptimizationTweak.KeyPath, WindowedOptimizationTweak.ValueName, RegValue.Str(original));
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.WindowedOptimizations);

        await engine.OptimizeAsync([tweak]);
        Assert.Equal(
            "VRROptimizeEnable=0;AutoHDREnable=1;SwapEffectUpgradeEnable=1;",
            _machine.Registry.GetValue(RegHive.CurrentUser, WindowedOptimizationTweak.KeyPath, WindowedOptimizationTweak.ValueName)!.Text);

        await engine.RestoreAsync([tweak]);
        Assert.Equal(original, _machine.Registry.GetValue(RegHive.CurrentUser, WindowedOptimizationTweak.KeyPath, WindowedOptimizationTweak.ValueName)!.Text);
    }

    // ---------------------------------------------------------------- 用户级设置

    [Fact]
    public async Task 以另一个管理员账户提权时_不修改用户级设置()
    {
        var engine = _machine.CreateEngine(differentUser: true);

        var report = await engine.OptimizeAsync([.. engine.Tweaks.Where(t => t.Descriptor.Tier == TweakTier.Recommended)]);

        Assert.Equal(TweakState.NotApplicable, report.Statuses[TweakCatalog.Ids.MouseAcceleration].State);
        Assert.Equal(TweakState.NotApplicable, report.Statuses[TweakCatalog.Ids.WindowedOptimizations].State);
        Assert.True(_machine.Mouse.Current.AccelerationEnabled);

        // 整机设置不受影响。
        Assert.Equal(TweakState.Optimized, report.Statuses[TweakCatalog.Ids.Rsc].State);
    }

    // -------------------------------------------------------------------- 网卡

    [Fact]
    public async Task 没有网卡提供中断节流时判为不适用()
    {
        _machine.Network.Advanced.RemoveAll(p => p.Keyword == "*InterruptModeration");
        _machine.Network.Invalidate();
        var engine = _machine.CreateEngine();

        Assert.Equal(TweakState.NotApplicable, (await StatusAsync(engine, TweakCatalog.Ids.InterruptModeration)).State);
    }

    [Fact]
    public async Task 节能以太网只改网卡实际提供的属性_部分已关闭时判为部分优化()
    {
        // 与真实的 Realtek 2.5G 网卡一致：*EEE 默认就是 0，EnableGreenEthernet 是 1。
        _machine.Network.Advanced.RemoveAll(p => p.Keyword is "*EEE" or "EnableGreenEthernet");
        _machine.Network.AddProperty("以太网", "*EEE", "0", defaultValue: "0");
        _machine.Network.AddProperty("以太网", "AdvancedEEE", "0", defaultValue: "0");
        _machine.Network.AddProperty("以太网", "EnableGreenEthernet", "1");
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.Eee);

        Assert.Equal(TweakState.Partial, (await StatusAsync(engine, TweakCatalog.Ids.Eee)).State);

        await engine.OptimizeAsync([tweak]);

        var eeeOps = _machine.Network.AppliedOps.Where(o => o.Op == NetOp.Advanced).ToList();
        var only = Assert.Single(eeeOps);
        Assert.Equal("EnableGreenEthernet", only.Keyword);
        Assert.Equal("0", only.Value);

        await engine.RestoreAsync([tweak]);
        Assert.Equal("1", _machine.Network.PropertyValue("以太网", "EnableGreenEthernet"));
        Assert.Equal("0", _machine.Network.PropertyValue("以太网", "*EEE"));
    }

    [Fact]
    public async Task 驱动不接受目标值的属性不会被改动()
    {
        _machine.Network.Advanced.RemoveAll(p => p.Keyword == "*InterruptModeration");
        _machine.Network.AddProperty("以太网", "*InterruptModeration", "2", valid: ["1", "2", "3"]);
        var engine = _machine.CreateEngine();

        Assert.Equal(TweakState.NotApplicable, (await StatusAsync(engine, TweakCatalog.Ids.InterruptModeration)).State);
    }

    [Fact]
    public async Task 被篡改的备份不能让还原写入不属于本项的网卡属性()
    {
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.InterruptModeration);
        await engine.OptimizeAsync([tweak]);

        // 伪造备份：试图借还原把 *RSS 关掉，并写入驱动不接受的值。
        var forged = System.Text.Json.JsonSerializer.SerializeToElement(
            new AdvancedSnapshot
            {
                Items =
                [
                    new AdvancedPropertySnapshot { Adapter = "以太网", Guid = _machine.Ethernet.Guid, Keyword = "*RSS", Value = "0" },
                    new AdvancedPropertySnapshot { Adapter = "以太网", Guid = _machine.Ethernet.Guid, Keyword = "*InterruptModeration", Value = "999" },
                ],
            },
            CoreJsonContext.Default.AdvancedSnapshot);
        engine.Store.Set(engine.BackupKey(tweak), new BackupEntry { CapturedUtc = DateTime.UtcNow, Title = "forged", Data = forged });

        await engine.RestoreAsync([tweak]);

        Assert.Equal("1", _machine.Network.PropertyValue("以太网", "*RSS"));
        Assert.Equal("0", _machine.Network.PropertyValue("以太网", "*InterruptModeration"));
    }

    [Fact]
    public async Task RSC_网卡驱动拒绝修改时_全局开关照常禁用_该项成功并注明原因()
    {
        // 真机上遇到的情况：Realtek Wi-Fi 7 网卡的 RSC 配置为开启，但因网络过滤驱动不兼容而未生效，
        // 并且驱动拒绝修改这项设置（Failed to set 'RSCIPv4' of 'RSC' configuration of adapter 'WLAN'）。
        _machine.Network.RscLocked.Add("WLAN");
        _machine.Network.RscInoperative["WLAN"] = "WFPCompatibility";
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.Rsc);

        var before = await StatusAsync(engine, TweakCatalog.Ids.Rsc);
        Assert.Equal(TweakState.NotOptimized, before.State);
        Assert.Contains(before.Details, d => d.Value.Contains("网络过滤驱动不兼容"));

        var report = await engine.OptimizeAsync([tweak]);

        var result = report.Results.Single();
        Assert.Equal(TweakOutcome.Applied, result.Outcome);
        Assert.Contains("WLAN", result.Message);
        Assert.Contains("全局开关", result.Message);
        Assert.False(_machine.Network.GlobalRsc);
        Assert.Equal(TweakState.Optimized, report.Statuses[TweakCatalog.Ids.Rsc].State);
        Assert.Empty(report.Warnings);

        // 没有任何网卡设置被改动，就不应该重启网卡（真机上曾因此白白断了一次 Wi-Fi）。
        Assert.Empty(_machine.Network.Restarted);

        // 还原同样不被这块网卡卡住。
        var restore = await engine.RestoreAsync([tweak]);
        Assert.Equal(TweakOutcome.Restored, restore.Results.Single().Outcome);
        Assert.True(_machine.Network.GlobalRsc);
        Assert.Equal((true, true), _machine.Network.Rsc["WLAN"]);
    }

    [Fact]
    public async Task RSC_状态以全局开关为准_并显示各网卡的实际生效情况()
    {
        var engine = _machine.CreateEngine();

        var enabled = await StatusAsync(engine, TweakCatalog.Ids.Rsc);
        Assert.Equal(TweakState.NotOptimized, enabled.State);
        Assert.Contains(enabled.Details, d => d.Label.StartsWith("WLAN", StringComparison.Ordinal) && d.Value == "正在生效" && d.Ok == false);

        _machine.Network.GlobalRsc = false;
        _machine.Network.Invalidate();
        var disabled = await StatusAsync(engine, TweakCatalog.Ids.Rsc);

        // 全局关闭后，网卡自己的开关即使仍是“开”，RSC 也不再生效：不算未达标。
        Assert.Equal(TweakState.Optimized, disabled.State);
        Assert.Equal((true, true), _machine.Network.Rsc["WLAN"]);
        Assert.DoesNotContain(disabled.Details, d => d.Ok == false);
    }

    [Fact]
    public async Task RSC_全局开关改不动时整项失败_不留下半截状态的假象()
    {
        _machine.Network.FailOn = op => op.Op == NetOp.GlobalRsc ? new PowerShellException("拒绝访问") : null;
        var engine = _machine.CreateEngine();

        var report = await engine.OptimizeAsync([Find(engine, TweakCatalog.Ids.Rsc)]);

        Assert.Equal(TweakOutcome.Failed, report.Results.Single().Outcome);
        Assert.Equal(TweakState.NotOptimized, report.Statuses[TweakCatalog.Ids.Rsc].State);
        Assert.Equal((true, true), _machine.Network.Rsc["WLAN"]);
        Assert.Empty(_machine.Network.Restarted);
    }

    [Fact]
    public async Task 网卡属性逐条写入_一条失败不妨碍其余_失败如实上报()
    {
        _machine.Network.FailOn = op => op is { Op: NetOp.Advanced, Keyword: "*EEE" } ? new PowerShellException("驱动拒绝") : null;
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.Eee);

        var report = await engine.OptimizeAsync([tweak]);

        var result = report.Results.Single();
        Assert.Equal(TweakOutcome.Failed, result.Outcome);
        Assert.Contains("*EEE", result.Message);
        Assert.Contains("驱动拒绝", result.Message);

        // 另一条属性照常写入了；整项如实显示为“部分优化”，备份保留。
        Assert.Equal("0", _machine.Network.PropertyValue("以太网", "EnableGreenEthernet"));
        Assert.Equal("1", _machine.Network.PropertyValue("以太网", "*EEE"));
        Assert.Equal(TweakState.Partial, report.Statuses[TweakCatalog.Ids.Eee].State);
        Assert.True(engine.HasBackup(tweak));

        // 排除故障后再点一次即可补齐，原始备份不变；还原回到最初状态。
        _machine.Network.FailOn = null;
        await engine.OptimizeAsync([tweak]);
        Assert.Equal("0", _machine.Network.PropertyValue("以太网", "*EEE"));
        await engine.RestoreAsync([tweak]);
        Assert.Equal("1", _machine.Network.PropertyValue("以太网", "*EEE"));
        Assert.Equal("1", _machine.Network.PropertyValue("以太网", "EnableGreenEthernet"));
    }

    [Fact]
    public async Task QoS_个别网卡绑不上数据包计划程序时_策略照常建立并注明()
    {
        _machine.Network.Pacer["WLAN"] = false;
        _machine.Network.Invalidate();
        _machine.Network.FailOn = op => op.Op == NetOp.Pacer ? new PowerShellException("绑定被组策略锁定") : null;
        var engine = _machine.CreateEngine();

        var report = await engine.OptimizeAsync([Find(engine, TweakCatalog.Ids.QosDscp)]);

        var result = report.Results.Single();
        Assert.Equal(TweakOutcome.Applied, result.Outcome);
        Assert.Contains("WLAN", result.Message);
        Assert.Contains(_machine.Network.Qos, p => p.Name == QosDscpTweak.PolicyName);

        // 复查会如实指出：策略已建，但这块网卡上不会生效。
        Assert.Equal(TweakState.Partial, report.Statuses[TweakCatalog.Ids.QosDscp].State);
        Assert.Single(report.Warnings);
    }

    [Fact]
    public async Task RSC_没有网卡支持时只处理全局开关()
    {
        _machine.Network.Rsc.Clear();
        _machine.Network.Invalidate();
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.Rsc);

        await engine.OptimizeAsync([tweak]);

        Assert.False(_machine.Network.GlobalRsc);
        Assert.Empty(_machine.Network.Restarted);
        Assert.Equal(TweakState.Optimized, (await StatusAsync(engine, TweakCatalog.Ids.Rsc)).State);
    }

    // --------------------------------------------------------------------- QoS

    [Fact]
    public async Task 用户已按论文手动建过等效策略_判为已优化_还原时不删除它()
    {
        _machine.Network.Qos.Add(new QosPolicy { Name = "Minecraft_Java_LowLatency", App = "javaw.exe", Dscp = 46 });
        _machine.Network.Invalidate();
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.QosDscp);

        var report = await engine.OptimizeAsync([tweak]);

        Assert.Equal(TweakOutcome.AlreadyOptimized, report.Results.Single().Outcome);
        Assert.Single(_machine.Network.Qos);
        Assert.False(engine.HasBackup(tweak));
    }

    [Fact]
    public async Task QoS_绑定被取消的数据包计划程序会被重新绑定_还原时恢复原状()
    {
        _machine.Network.Pacer["WLAN"] = false;
        _machine.Network.Invalidate();
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.QosDscp);

        await engine.OptimizeAsync([tweak]);
        Assert.True(_machine.Network.Pacer["WLAN"]);
        Assert.Equal("1", _machine.Registry.GetValue(RegHive.LocalMachine, QosDscpTweak.NlaKey, QosDscpTweak.NlaValue)!.Text);
        Assert.Contains(_machine.Network.Qos, p => p.Name == QosDscpTweak.PolicyName);

        await engine.RestoreAsync([tweak]);
        Assert.False(_machine.Network.Pacer["WLAN"]);
        Assert.Null(_machine.Registry.GetValue(RegHive.LocalMachine, QosDscpTweak.NlaKey, QosDscpTweak.NlaValue));
        Assert.Empty(_machine.Network.Qos);
    }

    [Fact]
    public async Task QoS_其它程序或其它DSCP值的策略不算数_也不会被动到()
    {
        _machine.Network.Qos.Add(new QosPolicy { Name = "Teams", App = "Teams.exe", Dscp = 46 });
        _machine.Network.Qos.Add(new QosPolicy { Name = "JavaLow", App = "javaw.exe", Dscp = 10 });
        _machine.Network.Invalidate();
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.QosDscp);

        Assert.Equal(TweakState.NotOptimized, (await StatusAsync(engine, TweakCatalog.Ids.QosDscp)).State);

        await engine.OptimizeAsync([tweak]);
        await engine.RestoreAsync([tweak]);

        Assert.Equal(["JavaLow", "Teams"], _machine.Network.Qos.Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    // -------------------------------------------------------------------- 电源

    [Fact]
    public async Task 有高性能电源方案时切换方案_还原时切回()
    {
        _machine.Power.Schemes.Add(PowerGuids.HighPerformance);
        var engine = _machine.CreateEngine(hybridCpu: true);
        var tweak = Find(engine, TweakCatalog.Ids.PowerPlan);

        await engine.OptimizeAsync([tweak]);
        Assert.Equal(PowerGuids.HighPerformance, _machine.Power.Active);
        Assert.Equal(Guid.Empty, _machine.Power.Overlay);

        await engine.RestoreAsync([tweak]);
        Assert.Equal(PowerGuids.Balanced, _machine.Power.Active);
    }

    [Fact]
    public async Task 只有平衡方案时改用电源模式_最佳性能()
    {
        var engine = _machine.CreateEngine(hybridCpu: true);
        var tweak = Find(engine, TweakCatalog.Ids.PowerPlan);

        await engine.OptimizeAsync([tweak]);
        Assert.Equal(PowerGuids.Balanced, _machine.Power.Active);
        Assert.Equal(PowerGuids.OverlayBestPerformance, _machine.Power.Overlay);

        await engine.RestoreAsync([tweak]);
        Assert.Equal(Guid.Empty, _machine.Power.Overlay);
    }

    [Fact]
    public async Task 使用电池且只能调电源模式时_判为不适用而不是硬改()
    {
        _machine.OnAcPower = false;
        var engine = _machine.CreateEngine(hybridCpu: true);

        var report = await engine.OptimizeAsync([Find(engine, TweakCatalog.Ids.PowerPlan)]);

        Assert.Equal(TweakOutcome.NotApplicable, report.Results.Single().Outcome);
        Assert.Equal(Guid.Empty, _machine.Power.Overlay);
    }

    [Fact]
    public async Task 电源模式在接通电源时修改_拔掉电源后还原会明确报错并保留备份()
    {
        var engine = _machine.CreateEngine(hybridCpu: true);
        var tweak = Find(engine, TweakCatalog.Ids.PowerPlan);
        await engine.OptimizeAsync([tweak]);

        _machine.OnAcPower = false;
        var report = await engine.RestoreAsync([tweak]);

        var failed = Assert.Single(report.Results);
        Assert.Equal(TweakOutcome.Failed, failed.Outcome);
        Assert.Contains("接通电源", failed.Message);
        Assert.True(engine.HasBackup(tweak));

        _machine.OnAcPower = true;
        await engine.RestoreAsync([tweak]);
        Assert.Equal(Guid.Empty, _machine.Power.Overlay);
        Assert.False(engine.HasBackup(tweak));
    }

    [Fact]
    public void 高性能电源策略只在大小核处理器上默认纳入一键优化()
    {
        Assert.Equal(TweakTier.Optional, Find(_machine.CreateEngine(hybridCpu: false), TweakCatalog.Ids.PowerPlan).Descriptor.Tier);
        Assert.Equal(TweakTier.Recommended, Find(_machine.CreateEngine(hybridCpu: true), TweakCatalog.Ids.PowerPlan).Descriptor.Tier);
    }

    [Fact]
    public async Task USB选择性暂停_当前方案没有该设置时判为不适用()
    {
        // 切到一个没有定义 USB 选择性暂停的自定义电源方案。
        var custom = Guid.NewGuid();
        _machine.Power.Schemes.Add(custom);
        _machine.Power.Active = custom;
        var engine = _machine.CreateEngine();

        Assert.Equal(TweakState.NotApplicable, (await StatusAsync(engine, TweakCatalog.Ids.UsbSuspend)).State);
    }

    // --------------------------------------------------------------------- BCD

    [Fact]
    public async Task 检测到强制HPET时修复_撤销修复后恢复原样()
    {
        _machine.Boot.Entry[BcdElements.UsePlatformClock] = "Yes";
        var engine = _machine.CreateEngine();
        var repair = Find(engine, TweakCatalog.Ids.RepairHpet);
        Assert.Equal(TweakState.NotOptimized, (await StatusAsync(engine, TweakCatalog.Ids.RepairHpet)).State);

        var report = await engine.OptimizeAsync([repair]);

        Assert.True(report.RebootRequired);
        Assert.False(_machine.Boot.Entry.ContainsKey(BcdElements.UsePlatformClock));

        await engine.RestoreAsync([repair]);
        Assert.Equal("Yes", _machine.Boot.Entry[BcdElements.UsePlatformClock]);
    }

    [Fact]
    public async Task 没有强制HPET时_修复项什么都不做()
    {
        var engine = _machine.CreateEngine();
        var before = _machine.Boot.Fingerprint();

        var report = await engine.OptimizeAsync([Find(engine, TweakCatalog.Ids.RepairHpet)]);

        Assert.Equal(TweakOutcome.AlreadyOptimized, report.Results.Single().Outcome);
        Assert.Equal(before, _machine.Boot.Fingerprint());
        Assert.False(report.RebootRequired);
    }

    [Fact]
    public async Task useplatformclock显式为No时不算负优化()
    {
        _machine.Boot.Entry[BcdElements.UsePlatformClock] = "No";
        var engine = _machine.CreateEngine();

        Assert.Equal(TweakState.Optimized, (await StatusAsync(engine, TweakCatalog.Ids.RepairHpet)).State);
    }

    [Fact]
    public async Task 禁用动态节拍是可选项_开启后可还原为不存在()
    {
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.DynamicTick);
        Assert.Equal(TweakTier.Optional, tweak.Descriptor.Tier);

        await engine.OptimizeAsync([tweak]);
        Assert.Equal("Yes", _machine.Boot.Entry[BcdElements.DisableDynamicTick]);

        await engine.RestoreAsync([tweak]);
        Assert.False(_machine.Boot.Entry.ContainsKey(BcdElements.DisableDynamicTick));
    }

    // ------------------------------------------------------------- 显卡呈现方式

    [Fact]
    public async Task NVIDIA_没有配置文件时新建_还原时连同配置文件一起清掉()
    {
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.OpenGlDxgi);

        await engine.OptimizeAsync([tweak]);
        Assert.Equal(NvidiaPresentTweak.OwnProfileName, _machine.Gpu.Applications["javaw.exe"]);
        Assert.Equal(OpenGlPresentMethod.PreferLayeredOnDxgi, _machine.Gpu.Profiles[NvidiaPresentTweak.OwnProfileName]);

        await engine.RestoreAsync([tweak]);
        Assert.Empty(_machine.Gpu.Profiles);
        Assert.Empty(_machine.Gpu.Applications);
    }

    [Fact]
    public async Task NVIDIA_程序已在预定义配置文件里时就地设置_还原为预定义值且不删配置文件()
    {
        _machine.Gpu.Profiles["Minecraft"] = null;
        _machine.Gpu.Predefined["Minecraft"] = OpenGlPresentMethod.Auto;
        _machine.Gpu.Applications["javaw.exe"] = "Minecraft";
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.OpenGlDxgi);

        await engine.OptimizeAsync([tweak]);
        Assert.Equal(OpenGlPresentMethod.PreferLayeredOnDxgi, _machine.Gpu.Profiles["Minecraft"]);
        Assert.DoesNotContain(NvidiaPresentTweak.OwnProfileName, _machine.Gpu.Profiles.Keys);

        await engine.RestoreAsync([tweak]);
        Assert.Null(_machine.Gpu.Profiles["Minecraft"]);
        Assert.Equal("Minecraft", _machine.Gpu.Applications["javaw.exe"]);
    }

    [Fact]
    public async Task NVIDIA_用户原本显式选了优先原生_还原时写回这个选择()
    {
        _machine.Gpu.Profiles["My Java"] = OpenGlPresentMethod.PreferNative;
        _machine.Gpu.Applications["javaw.exe"] = "My Java";
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.OpenGlDxgi);

        await engine.OptimizeAsync([tweak]);
        await engine.RestoreAsync([tweak]);

        Assert.Equal(OpenGlPresentMethod.PreferNative, _machine.Gpu.Profiles["My Java"]);
    }

    [Fact]
    public async Task 非NVIDIA显卡_呈现方式项不适用且给出替代建议()
    {
        _machine.Gpu.IsAvailable = false;
        var engine = _machine.CreateEngine();

        var status = await StatusAsync(engine, TweakCatalog.Ids.OpenGlDxgi);

        Assert.Equal(TweakState.NotApplicable, status.State);
        Assert.Contains("F11", status.Summary);
    }

    [Fact]
    public async Task NVIDIA_配置文件有歧义时不猜测_跳过并说明原因()
    {
        _machine.Gpu.Ambiguous = true;
        var engine = _machine.CreateEngine();

        var report = await engine.OptimizeAsync([Find(engine, TweakCatalog.Ids.OpenGlDxgi)]);

        Assert.Equal(TweakOutcome.Skipped, report.Results.Single().Outcome);
        Assert.Empty(_machine.Gpu.Profiles);
    }

    // ---------------------------------------------------------------- 反模式修复

    [Fact]
    public async Task 干净的系统上_所有修复项都报告无需处理()
    {
        var engine = _machine.CreateEngine();
        var repairs = engine.Tweaks.Where(t => t.Descriptor.Kind == TweakKind.Repair).ToList();
        var before = _machine.Fingerprint();

        var report = await engine.OptimizeAsync(repairs);

        Assert.All(report.Results, r => Assert.Equal(TweakOutcome.AlreadyOptimized, r.Outcome));
        Assert.Equal(before, _machine.Fingerprint());
        Assert.Equal(0, engine.Store.Count);
    }

    [Fact]
    public async Task 被毒优化包改过的系统_全部修复后可完整撤销()
    {
        // 论文 P2_Win10_ToxicRegedit / P5_Win11_NaiveOpt 画像里的典型负优化。
        _machine.Boot.Entry[BcdElements.UsePlatformClock] = "Yes";
        _machine.Network.AutoTuning = "Disabled";
        _machine.Network.Congestion = "BBR2";
        _machine.Network.GlobalRss = false;
        _machine.Network.Advanced[_machine.Network.Advanced.FindIndex(p => p.Keyword == "*RSS")] =
            _machine.Network.Advanced.Single(p => p.Keyword == "*RSS") with { Value = "0" };
        _machine.Registry.SetValue(RegHive.LocalMachine, MouClass, "MouseDataQueueSize", RegValue.DWord(16));
        _machine.Network.Invalidate();
        var toxic = _machine.Fingerprint();

        var engine = _machine.CreateEngine();
        var repairs = engine.Tweaks.Where(t => t.Descriptor.Kind == TweakKind.Repair).ToList();
        var statuses = await engine.GetStatusesAsync(true);
        Assert.All(repairs, r => Assert.Equal(TweakState.NotOptimized, statuses[r.Descriptor.Id].State));

        var report = await engine.OptimizeAsync(repairs);

        Assert.Equal(repairs.Count, report.ChangedCount);
        Assert.All(repairs, r => Assert.Equal(TweakState.Optimized, report.Statuses[r.Descriptor.Id].State));
        Assert.False(_machine.Boot.Entry.ContainsKey(BcdElements.UsePlatformClock));
        Assert.Equal("Normal", _machine.Network.AutoTuning);
        Assert.Equal("BBR2", _machine.Network.Congestion); // 不替用户改拥塞算法
        Assert.False(_machine.Network.LoopbackV4);
        Assert.False(_machine.Network.LoopbackV6);
        Assert.True(_machine.Network.GlobalRss);
        Assert.True(_machine.Registry.GetValue(RegHive.LocalMachine, MouClass, "MouseDataQueueSize")!.IsDWord(100));

        await engine.RestoreAsync(engine.TweaksWithBackup);
        Assert.Equal(toxic, _machine.Fingerprint());
    }

    [Fact]
    public async Task 使用BBR2但回环大MTU已关闭_不算问题()
    {
        _machine.Network.Congestion = "BBR2";
        _machine.Network.LoopbackV4 = false;
        _machine.Network.LoopbackV6 = false;
        var engine = _machine.CreateEngine();

        Assert.Equal(TweakState.Optimized, (await StatusAsync(engine, TweakCatalog.Ids.RepairBbr2Loopback)).State);
    }

    [Fact]
    public async Task 鼠标队列容量不小于默认值时不算问题()
    {
        _machine.Registry.SetValue(RegHive.LocalMachine, MouClass, "MouseDataQueueSize", RegValue.DWord(100));
        Assert.Equal(TweakState.Optimized, (await StatusAsync(_machine.CreateEngine(), TweakCatalog.Ids.RepairMouseQueue)).State);

        _machine.Registry.SetValue(RegHive.LocalMachine, MouClass, "MouseDataQueueSize", RegValue.DWord(20));
        Assert.Equal(TweakState.NotOptimized, (await StatusAsync(_machine.CreateEngine(), TweakCatalog.Ids.RepairMouseQueue)).State);
    }

    // ---------------------------------------------------------------- 目录完整性

    [Fact]
    public void 目录里的标识唯一_说明文字齐全_不含论文判定的安慰剂项()
    {
        var engine = _machine.CreateEngine();
        var descriptors = engine.Tweaks.Select(t => t.Descriptor).ToList();

        Assert.Equal(descriptors.Count, descriptors.Select(d => d.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(descriptors, d =>
        {
            Assert.False(string.IsNullOrWhiteSpace(d.Title));
            Assert.False(string.IsNullOrWhiteSpace(d.Summary));
            Assert.False(string.IsNullOrWhiteSpace(d.Mechanism));
            Assert.NotEmpty(d.Changes);
            Assert.StartsWith("论文", d.Reference);
        });

        // 表 1 第 10～14 项（TcpAckFrequency、TCPNoDelay、FastSendDatagramThreshold、DefaultTTL、MaxUserPort）不应出现在“会修改什么”里。
        var allChanges = string.Join('\n', descriptors.SelectMany(d => d.Changes));
        foreach (var placebo in new[] { "TcpAckFrequency", "TCPNoDelay", "FastSendDatagramThreshold", "DefaultTTL", "MaxUserPort" })
        {
            Assert.DoesNotContain(placebo, allChanges, StringComparison.OrdinalIgnoreCase);
        }

        // 也绝不包含会关闭系统安全特性的项。
        Assert.DoesNotContain(descriptors, d => d.Title.Contains("VBS", StringComparison.OrdinalIgnoreCase) || d.Title.Contains("HVCI", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void 用户偏好_推荐项默认纳入_可选项默认不纳入_可各自覆盖()
    {
        var engine = _machine.CreateEngine();
        var rsc = Find(engine, TweakCatalog.Ids.Rsc).Descriptor;
        var dynamicTick = Find(engine, TweakCatalog.Ids.DynamicTick).Descriptor;
        var settings = new UserSettings();

        Assert.True(settings.IsIncluded(rsc));
        Assert.False(settings.IsIncluded(dynamicTick));

        settings = settings.WithIncluded(rsc, false).WithIncluded(dynamicTick, true);
        Assert.False(settings.IsIncluded(rsc));
        Assert.True(settings.IsIncluded(dynamicTick));

        // 改回默认时不留多余记录。
        settings = settings.WithIncluded(rsc, true).WithIncluded(dynamicTick, false);
        Assert.Empty(settings.OneClick);
    }
}
