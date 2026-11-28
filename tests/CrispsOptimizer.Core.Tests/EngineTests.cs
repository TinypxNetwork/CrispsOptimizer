using CrispsOptimizer.Core.Engine;
using CrispsOptimizer.Core.Network;
using CrispsOptimizer.Core.Platform;
using CrispsOptimizer.Core.Tweaks;

namespace CrispsOptimizer.Core.Tests;

/// <summary>
/// 一键优化 / 关闭优化的核心契约。
/// </summary>
public sealed class EngineTests : IDisposable
{
    private const string Mmcss = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string Kernel = @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel";

    private readonly TestMachine _machine = new();

    public void Dispose() => _machine.Dispose();

    private static IReadOnlyList<ITweak> Recommended(OptimizerEngine engine) =>
        [.. engine.Tweaks.Where(t => t.Descriptor.Tier == TweakTier.Recommended)];

    private static ITweak Find(OptimizerEngine engine, string id) => engine.Tweaks.Single(t => t.Descriptor.Id == id);

    [Fact]
    public async Task 一键优化后_所有适用的推荐项都处于优化状态()
    {
        var engine = _machine.CreateEngine();

        var report = await engine.OptimizeAsync(Recommended(engine));

        Assert.Equal(0, report.FailedCount);
        Assert.Empty(report.Warnings);
        foreach (var tweak in Recommended(engine))
        {
            var state = report.Statuses[tweak.Descriptor.Id].State;
            Assert.True(state is TweakState.Optimized or TweakState.NotApplicable, $"{tweak.Descriptor.Title} => {state}");
        }

        // 抽查几个具体值，确认写入的就是论文给出的目标值。
        Assert.True(_machine.Registry.GetValue(RegHive.LocalMachine, Mmcss, "SystemResponsiveness")!.IsDWord(10));
        Assert.True(_machine.Registry.GetValue(RegHive.LocalMachine, Mmcss, "NetworkThrottlingIndex")!.IsDWord(0xFFFFFFFF));
        Assert.True(_machine.Registry.GetValue(RegHive.LocalMachine, Kernel, "GlobalTimerResolutionRequests")!.IsDWord(1));
        Assert.False(_machine.Network.GlobalRsc);
        Assert.Equal((false, false), _machine.Network.Rsc["WLAN"]);
        Assert.Equal("0", _machine.Network.PropertyValue("以太网", "*InterruptModeration"));
        Assert.Equal("0", _machine.Network.PropertyValue("以太网", "*EEE"));
        Assert.Contains(_machine.Network.Qos, p => p is { App: "javaw.exe", Dscp: 46 });
        Assert.False(_machine.Mouse.Current.AccelerationEnabled);
        Assert.Equal(OpenGlPresentMethod.PreferLayeredOnDxgi, _machine.Gpu.GetPresentMethod("javaw.exe")!.EffectiveValue);
    }

    [Fact]
    public async Task 关闭优化后_系统与优化前完全一致_且备份被清空()
    {
        var engine = _machine.CreateEngine();
        var original = _machine.Fingerprint();

        await engine.OptimizeAsync(Recommended(engine));
        Assert.NotEqual(original, _machine.Fingerprint());
        Assert.NotEmpty(engine.TweaksWithBackup);

        var report = await engine.RestoreAsync(engine.TweaksWithBackup);

        Assert.Equal(0, report.FailedCount);
        Assert.Equal(original, _machine.Fingerprint());
        Assert.Empty(engine.TweaksWithBackup);
        Assert.Equal(0, engine.Store.Count);
    }

    [Fact]
    public async Task 重复点击一键优化_不会用已优化的值覆盖原始备份()
    {
        var engine = _machine.CreateEngine();
        var original = _machine.Fingerprint();

        await engine.OptimizeAsync(Recommended(engine));
        var backupAfterFirst = File.ReadAllText(engine.Store.FilePath);

        var second = await engine.OptimizeAsync(Recommended(engine));
        await engine.OptimizeAsync(Recommended(engine));

        // 第二次起每一项都已是优化状态：不改动系统，也不触碰备份。
        Assert.Equal(0, second.ChangedCount);
        Assert.Equal(Normalize(backupAfterFirst), Normalize(File.ReadAllText(engine.Store.FilePath)));

        await engine.RestoreAsync(engine.TweaksWithBackup);
        Assert.Equal(original, _machine.Fingerprint());
    }

    [Fact]
    public async Task 优化前不存在的注册表值_还原时是删除而不是写回()
    {
        var engine = _machine.CreateEngine();
        Assert.Null(_machine.Registry.GetValue(RegHive.LocalMachine, Kernel, "GlobalTimerResolutionRequests"));

        await engine.OptimizeAsync(Recommended(engine));
        await engine.RestoreAsync(engine.TweaksWithBackup);

        Assert.Null(_machine.Registry.GetValue(RegHive.LocalMachine, Kernel, "GlobalTimerResolutionRequests"));
    }

    [Fact]
    public async Task 优化前就已是优化值的项_不产生备份_还原时保持不动()
    {
        // 用户此前已手动把 SystemResponsiveness 设为 10：这就是他的“原来配置”。
        _machine.Registry.SetValue(RegHive.LocalMachine, Mmcss, "SystemResponsiveness", RegValue.DWord(10));
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.SystemResponsiveness);

        var report = await engine.OptimizeAsync(Recommended(engine));

        Assert.Equal(TweakOutcome.AlreadyOptimized, report.Results.Single(r => r.TweakId == tweak.Descriptor.Id).Outcome);
        Assert.False(engine.HasBackup(tweak));

        await engine.RestoreAsync(engine.TweaksWithBackup);
        Assert.True(_machine.Registry.GetValue(RegHive.LocalMachine, Mmcss, "SystemResponsiveness")!.IsDWord(10));
    }

    [Fact]
    public async Task 备份在修改系统之前就已落盘()
    {
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.Rsc);

        // 让 RSC 的写入失败：此时备份必须已经存在，且记录的是原始值。
        _machine.Network.FailOn = op => op.Op == NetOp.GlobalRsc ? new PowerShellException("模拟失败") : null;
        var report = await engine.OptimizeAsync([tweak]);

        Assert.Equal(TweakOutcome.Failed, report.Results.Single().Outcome);
        Assert.True(engine.HasBackup(tweak));
        Assert.Contains("\"globalEnabled\": true", File.ReadAllText(engine.Store.FilePath));
    }

    [Fact]
    public async Task 单项失败不影响其它项()
    {
        var engine = _machine.CreateEngine();
        _machine.Network.FailOn = op => op.Op == NetOp.QosCreate ? new PowerShellException("拒绝访问") : null;

        var report = await engine.OptimizeAsync(Recommended(engine));

        var failed = Assert.Single(report.Results, r => r.Outcome == TweakOutcome.Failed);
        Assert.Equal(TweakCatalog.Ids.QosDscp, failed.TweakId);
        Assert.Contains("拒绝访问", failed.Message);
        Assert.Equal(TweakState.Optimized, report.Statuses[TweakCatalog.Ids.Rsc].State);
        Assert.Equal(TweakState.Optimized, report.Statuses[TweakCatalog.Ids.NetworkThrottling].State);
    }

    [Fact]
    public async Task 还原失败的项保留备份_可以重试()
    {
        var engine = _machine.CreateEngine();
        var original = _machine.Fingerprint();
        await engine.OptimizeAsync(Recommended(engine));

        _machine.Network.FailOn = op => op.Op == NetOp.GlobalRsc ? new PowerShellException("网络服务忙") : null;
        var first = await engine.RestoreAsync(engine.TweaksWithBackup);

        Assert.Equal(1, first.FailedCount);
        var remaining = Assert.Single(engine.TweaksWithBackup);
        Assert.Equal(TweakCatalog.Ids.Rsc, remaining.Descriptor.Id);

        _machine.Network.FailOn = null;
        var second = await engine.RestoreAsync(engine.TweaksWithBackup);

        Assert.Equal(0, second.FailedCount);
        Assert.Equal(original, _machine.Fingerprint());
    }

    [Fact]
    public async Task 多个网卡类优化项_每块网卡只重启一次()
    {
        var engine = _machine.CreateEngine();

        var report = await engine.OptimizeAsync(Recommended(engine));

        // 以太网被“中断节流”和“节能以太网”两项修改，WLAN 被“RSC”修改。
        Assert.Equal(["WLAN", "以太网"], _machine.Network.Restarted.Order(StringComparer.Ordinal));
        Assert.Equal(2, report.RestartedAdapters.Count);
    }

    [Fact]
    public async Task 没有改动网卡设置时_不重启网卡()
    {
        var engine = _machine.CreateEngine();

        await engine.OptimizeAsync([Find(engine, TweakCatalog.Ids.SystemResponsiveness), Find(engine, TweakCatalog.Ids.MouseAcceleration)]);

        Assert.Empty(_machine.Network.Restarted);
    }

    [Fact]
    public async Task 优化之后新插入的网卡_再次优化时补进备份_还原时一并恢复()
    {
        var engine = _machine.CreateEngine();
        await engine.OptimizeAsync(Recommended(engine));

        // 插上一块 USB 网卡，默认开着中断节流。
        _machine.Network.AddAdapter("以太网 2", rsc: true);
        _machine.Network.AddProperty("以太网 2", "*InterruptModeration", "1");

        // 新网卡让“中断节流”一项变回“部分优化”，再次一键优化会把它补上。
        Assert.Equal(TweakState.Partial, (await engine.GetStatusesAsync(true))[TweakCatalog.Ids.InterruptModeration].State);
        var second = await engine.OptimizeAsync(Recommended(engine));
        Assert.Equal("0", _machine.Network.PropertyValue("以太网 2", "*InterruptModeration"));
        Assert.Equal(0, second.FailedCount);

        // RSC 的全局开关早已关闭：新网卡上的 RSC 本来就不生效，这一项仍是“已优化”，无需再动。
        Assert.Equal(TweakOutcome.AlreadyOptimized, second.Results.Single(r => r.TweakId == TweakCatalog.Ids.Rsc).Outcome);

        await engine.RestoreAsync(engine.TweaksWithBackup);

        // 原有网卡回到最初的值，新网卡回到它插入时的值。
        Assert.Equal("1", _machine.Network.PropertyValue("以太网", "*InterruptModeration"));
        Assert.Equal("1", _machine.Network.PropertyValue("以太网 2", "*InterruptModeration"));
        Assert.Equal((true, true), _machine.Network.Rsc["以太网 2"]);
        Assert.True(_machine.Network.GlobalRsc);
    }

    [Fact]
    public async Task 网卡改名后仍能按接口标识还原()
    {
        var engine = _machine.CreateEngine();
        await engine.OptimizeAsync(Recommended(engine));

        // 用户把“以太网”改名为“有线”。
        var index = _machine.Network.Adapters.FindIndex(a => a.Name == "以太网");
        _machine.Network.Adapters[index] = _machine.Network.Adapters[index] with { Name = "有线" };
        for (var i = 0; i < _machine.Network.Advanced.Count; i++)
        {
            if (_machine.Network.Advanced[i].Adapter == "以太网")
            {
                _machine.Network.Advanced[i] = _machine.Network.Advanced[i] with { Adapter = "有线" };
            }
        }

        _machine.Network.Pacer.Remove("以太网");
        _machine.Network.Pacer["有线"] = true;
        _machine.Network.Invalidate();

        var report = await engine.RestoreAsync(engine.TweaksWithBackup);

        Assert.Equal(0, report.FailedCount);
        Assert.Equal("1", _machine.Network.PropertyValue("有线", "*InterruptModeration"));
        Assert.Equal("1", _machine.Network.PropertyValue("有线", "*EEE"));
    }

    [Fact]
    public async Task 还原时网卡已被拔掉_跳过而不报错()
    {
        var engine = _machine.CreateEngine();
        await engine.OptimizeAsync(Recommended(engine));

        _machine.Network.Adapters.RemoveAll(a => a.Name == "以太网");
        _machine.Network.Advanced.RemoveAll(p => p.Adapter == "以太网");
        _machine.Network.Pacer.Remove("以太网");
        _machine.Network.Invalidate();

        var report = await engine.RestoreAsync(engine.TweaksWithBackup);

        Assert.Equal(0, report.FailedCount);
        Assert.Equal((true, true), _machine.Network.Rsc["WLAN"]);
    }

    [Fact]
    public async Task 用户级设置的备份按用户分开存放()
    {
        var engine = _machine.CreateEngine();
        var mouse = Find(engine, TweakCatalog.Ids.MouseAcceleration);
        var rsc = Find(engine, TweakCatalog.Ids.Rsc);

        Assert.Equal($"{TweakCatalog.Ids.MouseAcceleration}@{TestMachine.UserSid}", engine.BackupKey(mouse));
        Assert.Equal(TweakCatalog.Ids.Rsc, engine.BackupKey(rsc));

        await engine.OptimizeAsync([mouse]);
        Assert.Contains(engine.BackupKey(mouse), engine.Store.Keys);
    }

    [Fact]
    public async Task 未提权时拒绝执行任何修改()
    {
        var engine = _machine.CreateEngine(elevated: false);
        var before = _machine.Fingerprint();

        await Assert.ThrowsAsync<NotElevatedException>(() => engine.OptimizeAsync(Recommended(engine)));
        await Assert.ThrowsAsync<NotElevatedException>(() => engine.RestoreAsync(engine.Tweaks));

        Assert.Equal(before, _machine.Fingerprint());
        Assert.False(File.Exists(engine.Store.FilePath));
    }

    [Fact]
    public async Task 未提权时仍可读取状态()
    {
        _machine.Boot.Readable = false;
        var engine = _machine.CreateEngine(elevated: false);

        var statuses = await engine.GetStatusesAsync(forceRefresh: true);

        Assert.Equal(engine.Tweaks.Count, statuses.Count);
        Assert.Equal(TweakState.NotOptimized, statuses[TweakCatalog.Ids.Rsc].State);
        Assert.Equal(TweakState.Unknown, statuses[TweakCatalog.Ids.RepairHpet].State);
    }

    [Fact]
    public async Task 需要重启的改动会留下待重启标记_真正重启后自动消失()
    {
        var engine = _machine.CreateEngine();

        var report = await engine.OptimizeAsync([Find(engine, TweakCatalog.Ids.GlobalTimerResolution)]);
        Assert.True(report.RebootRequired);
        Assert.True(engine.IsRebootPending);

        // 快速启动的“关机再开机”不会改变开机时间：标记仍在。
        await engine.GetStatusesAsync(forceRefresh: true);
        Assert.True(engine.IsRebootPending);

        // 真正重启：开机时间变了。
        _machine.BootTimeUtc = _machine.BootTimeUtc.AddHours(3);
        await engine.GetStatusesAsync(forceRefresh: true);
        Assert.False(engine.IsRebootPending);
        Assert.Null(engine.Store.PendingRebootBootTimeUtc);
    }

    [Fact]
    public async Task 不需要重启的改动不会要求重启()
    {
        var engine = _machine.CreateEngine();

        var report = await engine.OptimizeAsync([Find(engine, TweakCatalog.Ids.Rsc), Find(engine, TweakCatalog.Ids.MouseAcceleration)]);

        Assert.False(report.RebootRequired);
        Assert.False(engine.IsRebootPending);
    }

    [Fact]
    public async Task 关闭没有备份的优化项_改回Windows默认值()
    {
        // 这台电脑在使用本程序之前就已经关闭了鼠标加速、设置了 NetworkThrottlingIndex。
        _machine.Mouse.Current = MouseParameters.NoAcceleration;
        _machine.Registry.SetValue(RegHive.LocalMachine, Mmcss, "NetworkThrottlingIndex", RegValue.DWord(0xFFFFFFFF));
        var engine = _machine.CreateEngine();
        var mouse = Find(engine, TweakCatalog.Ids.MouseAcceleration);
        var throttling = Find(engine, TweakCatalog.Ids.NetworkThrottling);
        Assert.False(engine.HasBackup(mouse));

        var report = await engine.TurnOffAsync(mouse);
        await engine.TurnOffAsync(throttling);

        Assert.Equal(TweakOutcome.ResetToDefault, report.Results.Single().Outcome);
        Assert.Equal(MouseParameters.WindowsDefault, _machine.Mouse.Current);
        Assert.True(_machine.Registry.GetValue(RegHive.LocalMachine, Mmcss, "NetworkThrottlingIndex")!.IsDWord(10));
    }

    [Fact]
    public async Task 关闭有备份的优化项_按备份还原而不是套用默认值()
    {
        // 原始配置不是 Windows 默认值（用户自己调过加速曲线）。
        _machine.Mouse.Current = new MouseParameters(4, 8, 2);
        var engine = _machine.CreateEngine();
        var mouse = Find(engine, TweakCatalog.Ids.MouseAcceleration);

        await engine.OptimizeAsync([mouse]);
        var report = await engine.TurnOffAsync(mouse);

        Assert.Equal(TweakOutcome.Restored, report.Results.Single().Outcome);
        Assert.Equal(new MouseParameters(4, 8, 2), _machine.Mouse.Current);
    }

    [Fact]
    public async Task 恢复默认值会丢弃旧备份()
    {
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.SystemResponsiveness);
        await engine.OptimizeAsync([tweak]);
        Assert.True(engine.HasBackup(tweak));

        await engine.ResetToDefaultsAsync([tweak]);

        Assert.False(engine.HasBackup(tweak));
        Assert.True(_machine.Registry.GetValue(RegHive.LocalMachine, Mmcss, "SystemResponsiveness")!.IsDWord(20));
    }

    [Fact]
    public async Task 还原按与应用相反的顺序进行()
    {
        var engine = _machine.CreateEngine(hybridCpu: true);
        _machine.Power.Schemes.Add(PowerGuids.HighPerformance);
        _machine.Power.DefineUsbSuspend(PowerGuids.HighPerformance);

        var optimize = await engine.OptimizeAsync(Recommended(engine));
        var restore = await engine.RestoreAsync(engine.TweaksWithBackup);

        var applied = optimize.Results.Where(r => r.Outcome == TweakOutcome.Applied).Select(r => r.TweakId).ToList();
        var restored = restore.Results.Where(r => r.Outcome == TweakOutcome.Restored).Select(r => r.TweakId).ToList();
        applied.Reverse();
        Assert.Equal(applied, restored);

        // 电源方案先切换、USB 设置后写入；还原时 USB 先恢复、电源方案后切回。
        Assert.Equal(PowerGuids.Balanced, _machine.Power.Active);
        Assert.Equal(1u, _machine.Power.ReadAcValueIndex(PowerGuids.HighPerformance, PowerGuids.UsbSubGroup, PowerGuids.UsbSelectiveSuspend));
    }

    [Fact]
    public async Task 还原前会把备份归档一份()
    {
        var engine = _machine.CreateEngine();
        await engine.OptimizeAsync(Recommended(engine));

        await engine.RestoreAsync(engine.TweaksWithBackup);

        var history = Path.Combine(_machine.BackupDirectory, "history");
        var archived = Assert.Single(Directory.GetFiles(history, "backup-*.json"));
        Assert.Contains(TweakCatalog.Ids.Rsc, File.ReadAllText(archived));
    }

    [Fact]
    public async Task 备份能跨进程保留_新的引擎实例可以完成还原()
    {
        var original = _machine.Fingerprint();
        await _machine.CreateEngine().OptimizeAsync(Recommended(_machine.CreateEngine()));

        // 模拟关闭程序、几天后重新打开。
        var reopened = _machine.CreateEngine();
        Assert.NotEmpty(reopened.TweaksWithBackup);
        await reopened.RestoreAsync(reopened.TweaksWithBackup);

        Assert.Equal(original, _machine.Fingerprint());
    }

    [Fact]
    public async Task 备份缺少字段时按空处理_字段被写成null则判为损坏并保留备份()
    {
        var engine = _machine.CreateEngine();
        var tweak = Find(engine, TweakCatalog.Ids.Rsc);
        var key = engine.BackupKey(tweak);
        static System.Text.Json.JsonElement Json(string text) => System.Text.Json.JsonDocument.Parse(text).RootElement.Clone();

        // 残缺的备份（没有 adapters 字段）：能还原的部分照常还原，不崩溃。
        await engine.OptimizeAsync([tweak]);
        engine.Store.Set(key, new BackupEntry { CapturedUtc = DateTime.UtcNow, Title = "残缺", Data = Json("""{"globalEnabled":true}""") });
        var partial = await engine.RestoreAsync([tweak]);

        Assert.Equal(TweakOutcome.Restored, partial.Results.Single().Outcome);
        Assert.True(_machine.Network.GlobalRsc);

        // 畸形的备份（非空字段被写成 null）：拒绝执行，给出明确原因，备份原样保留。
        engine.Store.Set(key, new BackupEntry { CapturedUtc = DateTime.UtcNow, Title = "畸形", Data = Json("""{"globalEnabled":false,"adapters":null}""") });
        var before = _machine.Fingerprint();
        var malformed = await engine.RestoreAsync([tweak]);

        var failed = malformed.Results.Single();
        Assert.Equal(TweakOutcome.Failed, failed.Outcome);
        Assert.Contains("损坏", failed.Message);
        Assert.True(engine.HasBackup(tweak));
        Assert.Equal(before, _machine.Fingerprint());
    }

    [Fact]
    public async Task 进度回调覆盖全过程并以完成收尾()
    {
        var engine = _machine.CreateEngine();
        var updates = new List<OperationProgress>();
        var progress = new InlineProgress(updates.Add);

        await engine.OptimizeAsync(Recommended(engine), progress);

        Assert.True(updates.Count >= 3);
        Assert.Equal(updates[^1].Total, updates[^1].Completed);
        Assert.True(updates.Zip(updates.Skip(1)).All(pair => pair.First.Completed <= pair.Second.Completed));
    }

    [Fact]
    public async Task 取消后停止处理剩余项_已完成的改动保持可还原()
    {
        var engine = _machine.CreateEngine();
        var original = _machine.Fingerprint();
        using var cancel = new CancellationTokenSource();
        var seen = 0;
        var progress = new InlineProgress(_ =>
        {
            if (++seen == 4)
            {
                cancel.Cancel();
            }
        });

        var report = await engine.OptimizeAsync(Recommended(engine), progress, cancel.Token);

        Assert.True(report.Cancelled);
        Assert.Contains(report.Results, r => r.Outcome == TweakOutcome.Skipped);
        Assert.Contains(report.Results, r => r.Outcome == TweakOutcome.Applied);

        await engine.RestoreAsync(engine.TweaksWithBackup);
        Assert.Equal(original, _machine.Fingerprint());
    }

    private static string Normalize(string backupJson) =>
        string.Join('\n', backupJson.Split('\n').Where(line => !line.Contains("\"updatedUtc\"", StringComparison.Ordinal)));

    /// <summary>同步回调的 IProgress（System.Progress 会把回调投递到线程池，顺序不确定）。</summary>
    private sealed class InlineProgress(Action<OperationProgress> callback) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => callback(value);
    }
}
