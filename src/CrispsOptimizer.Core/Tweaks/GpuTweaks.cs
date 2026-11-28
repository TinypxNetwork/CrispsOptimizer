using System.Text.Json.Serialization.Metadata;
using CrispsOptimizer.Core.Platform;

namespace CrispsOptimizer.Core.Tweaks;

public sealed record GpuPresentSnapshot
{
    /// <summary>优化前 javaw.exe 所属的驱动配置文件；null 表示当时没有任何关联（配置文件由本程序创建）。</summary>
    public string? ProfileName { get; set; }

    /// <summary>优化前用户在该配置文件上显式设置的值；null 表示当时使用的是驱动默认/预定义值。</summary>
    public uint? UserValue { get; set; }
}

/// <summary>
/// NVIDIA 驱动：把 javaw.exe 的“Vulkan/OpenGL 呈现方法”设为“优先分层在 DXGI 交换链上”，
/// 让窗口化/无边框的 OpenGL 画面走 DXGI 翻转模型（独立翻转 / MPO），绕开 DWM 的拷贝合成。
/// </summary>
public sealed class NvidiaPresentTweak(TweakDescriptor descriptor) : Tweak<GpuPresentSnapshot>(descriptor)
{
    public const string Executable = "javaw.exe";
    public const string OwnProfileName = "Crisps Minecraft Java";

    protected override JsonTypeInfo<GpuPresentSnapshot> SnapshotType => CoreJsonContext.Default.GpuPresentSnapshot;

    public override Task<TweakStatus> GetStatusAsync(TweakServices services, CancellationToken cancellationToken) =>
        Task.Run(() => GetStatus(services), cancellationToken);

    private static TweakStatus GetStatus(TweakServices services)
    {
        if (!services.Gpu.IsAvailable)
        {
            return TweakStatus.NotApplicable("未检测到 NVIDIA 显卡驱动。AMD / Intel 显卡请在游戏内按 F11 使用独占全屏来绕开窗口合成延迟。");
        }

        GpuPresentState? state;
        try
        {
            state = services.Gpu.GetPresentMethod(Executable);
        }
        catch (GpuProfileException ex)
        {
            return TweakStatus.Unknown(ex.Message);
        }

        if (state is null)
        {
            return TweakStatus.Unknown("无法读取 NVIDIA 驱动配置。");
        }

        var optimized = state.EffectiveValue == OpenGlPresentMethod.PreferLayeredOnDxgi;
        var details = new[]
        {
            new StatusDetail("驱动配置文件", state.ProfileName ?? "尚未为 javaw.exe 建立"),
            new StatusDetail("Vulkan/OpenGL 呈现方法", OpenGlPresentMethod.Describe(state.EffectiveValue), optimized),
        };
        return new TweakStatus(
            optimized ? TweakState.Optimized : TweakState.NotOptimized,
            $"呈现方法：{OpenGlPresentMethod.Describe(state.EffectiveValue)}",
            details);
    }

    protected override Task<GpuPresentSnapshot> CaptureCoreAsync(TweakServices services, CancellationToken cancellationToken) =>
        Task.Run(
            () =>
            {
                var state = services.Gpu.GetPresentMethod(Executable)
                    ?? throw new GpuProfileException("无法读取 NVIDIA 驱动配置。");
                return new GpuPresentSnapshot { ProfileName = state.ProfileName, UserValue = state.UserValue };
            },
            cancellationToken);

    public override Task ApplyAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken) =>
        Task.Run(() => services.Gpu.SetPresentMethod(Executable, OpenGlPresentMethod.PreferLayeredOnDxgi, OwnProfileName), cancellationToken);

    protected override Task RestoreCoreAsync(GpuPresentSnapshot snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken) =>
        Task.Run(
            () =>
            {
                if (snapshot.UserValue is { } previous && previous <= OpenGlPresentMethod.Auto)
                {
                    services.Gpu.SetPresentMethod(Executable, previous, OwnProfileName);
                    return;
                }

                services.Gpu.ClearPresentMethod(Executable);
                if (snapshot.ProfileName is null)
                {
                    // 配置文件是本程序创建的：清掉设置后若已无其它内容，就一并删除。
                    services.Gpu.RemoveProfileIfEmpty(OwnProfileName);
                }
            },
            cancellationToken);

    /// <summary>驱动默认：不显式设置（自动）。</summary>
    protected override Task<GpuPresentSnapshot?> GetDefaultSnapshotAsync(TweakServices services, CancellationToken cancellationToken) =>
        Task.FromResult<GpuPresentSnapshot?>(new GpuPresentSnapshot { ProfileName = null, UserValue = null });
}
