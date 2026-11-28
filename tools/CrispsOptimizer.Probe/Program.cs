using System.Diagnostics;
using System.Text;
using CrispsOptimizer.Core;
using CrispsOptimizer.Core.Tweaks;

// 只读探测：不修改任何系统设置。
Console.OutputEncoding = Encoding.UTF8;

var watch = Stopwatch.StartNew();
using var runtime = CrispsRuntime.Create("probe");
var system = runtime.System;
Console.WriteLine($"初始化耗时 {watch.ElapsedMilliseconds} ms");

Console.WriteLine($"系统    : {system.OsDescription} [{system.Edition}]");
Console.WriteLine($"处理器  : {system.CpuName} / {system.PhysicalCores}C{system.LogicalProcessors}T / 混合架构={system.IsHybridCpu}");
Console.WriteLine($"显卡    : {string.Join("；", system.Gpus.Select(g => $"{g.Name} [{g.VendorId:X4}:{g.DeviceId:X4}]"))}");
Console.WriteLine($"权限    : 提权={system.IsElevated} / 异用户提权={system.RunsAsDifferentUser} / 电池={system.HasBattery}");
Console.WriteLine($"备份    : {runtime.Engine.Store.FilePath}（{runtime.Engine.Store.Count} 项）");
Console.WriteLine();

watch.Restart();
var statuses = await runtime.Engine.GetStatusesAsync(forceRefresh: true);
Console.WriteLine($"首次状态检测耗时 {watch.ElapsedMilliseconds} ms");

watch.Restart();
statuses = await runtime.Engine.GetStatusesAsync(forceRefresh: true);
Console.WriteLine($"再次状态检测耗时 {watch.ElapsedMilliseconds} ms（PowerShell 工作进程已预热）");
Console.WriteLine();

foreach (var tweak in runtime.Engine.Tweaks)
{
    var descriptor = tweak.Descriptor;
    var status = statuses[descriptor.Id];
    var kind = descriptor.Kind == TweakKind.Repair ? "修复" : descriptor.Tier == TweakTier.Recommended ? "推荐" : "可选";
    Console.WriteLine($"[{status.State,-13}] ({kind}) {descriptor.Title} —— {status.Summary}");
    foreach (var detail in status.Details)
    {
        var mark = detail.Ok switch { true => "√", false => "×", _ => "·" };
        Console.WriteLine($"                   {mark} {detail.Label} = {detail.Value}");
    }
}

if (args.Contains("--nvidia"))
{
    // 只读自检：对几个驱动自带预定义配置文件的常见程序，读取其配置文件名与 OpenGL 呈现方式。
    // 能读出合理的名字和 0～2 的取值，说明 NVDRS_APPLICATION / NVDRS_PROFILE / NVDRS_SETTING 的布局正确。
    Console.WriteLine();
    var gpu = runtime.Engine.Services.Gpu;
    Console.WriteLine($"NVIDIA 驱动接口可用：{gpu.IsAvailable}");
    foreach (var executable in new[] { "javaw.exe", "chrome.exe", "msedge.exe", "obs64.exe", "blender.exe", "cs2.exe", "minecraft.windows.exe", "vlc.exe", "code.exe" })
    {
        try
        {
            var state = gpu.GetPresentMethod(executable);
            Console.WriteLine(state is null
                ? $"  {executable,-24} （驱动不可用）"
                : $"  {executable,-24} 配置文件=[{state.ProfileName ?? "无"}] 生效值={state.EffectiveValue}（{CrispsOptimizer.Core.Platform.OpenGlPresentMethod.Describe(state.EffectiveValue)}） 用户显式值={(state.UserValue?.ToString() ?? "无")}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  {executable,-24} 出错：{ex.Message}");
        }
    }
}

if (args.Contains("--report"))
{
    Console.WriteLine();
    var report = await runtime.Audit.RunAsync(statuses);
    Console.WriteLine(report.ToText());
}
