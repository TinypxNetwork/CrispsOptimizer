using System.ComponentModel;
using System.Runtime.InteropServices;

namespace CrispsOptimizer.Core.Platform;

/// <summary>
/// 电源方案访问抽象（powrprof.dll）。直接调用 API 而不是解析 powercfg 的本地化输出。
/// </summary>
public interface IPowerApi
{
    Guid GetActiveScheme();

    void SetActiveScheme(Guid scheme);

    /// <summary>系统当前暴露出来的电源方案（现代待机设备上通常只有“平衡”）。</summary>
    IReadOnlyList<Guid> EnumerateSchemes();

    /// <returns>该方案下没有此设置时返回 null。</returns>
    uint? ReadAcValueIndex(Guid scheme, Guid subGroup, Guid setting);

    uint? ReadDcValueIndex(Guid scheme, Guid subGroup, Guid setting);

    void WriteAcValueIndex(Guid scheme, Guid subGroup, Guid setting, uint value);

    void WriteDcValueIndex(Guid scheme, Guid subGroup, Guid setting, uint value);

    /// <summary>
    /// 当前供电方式下生效的“电源模式”覆盖方案（设置 → 电源 → 电源模式）。
    /// 系统不支持时返回 null；<see cref="Guid.Empty"/> 表示“平衡/推荐”。
    /// </summary>
    Guid? GetEffectiveOverlay();

    /// <summary>设置当前供电方式下的“电源模式”。</summary>
    void SetActiveOverlay(Guid overlay);
}

public static class PowerGuids
{
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid UltimatePerformance = new("e9a42b02-d5df-448d-aa00-03f14749eb61");

    /// <summary>电源模式：最佳性能。</summary>
    public static readonly Guid OverlayBestPerformance = new("ded574b5-45a0-4f42-8737-46345c09c238");

    public static readonly Guid UsbSubGroup = new("2a737441-1930-4402-8d77-b2bebba308a3");
    public static readonly Guid UsbSelectiveSuspend = new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226");
}

public sealed class WindowsPowerApi : IPowerApi
{
    public Guid GetActiveScheme()
    {
        Check(NativeMethods.PowerGetActiveScheme(0, out var pointer), "读取当前电源方案");
        try
        {
            return Marshal.PtrToStructure<Guid>(pointer);
        }
        finally
        {
            NativeMethods.LocalFree(pointer);
        }
    }

    public void SetActiveScheme(Guid scheme) =>
        Check(NativeMethods.PowerSetActiveScheme(0, in scheme), "切换电源方案");

    public unsafe IReadOnlyList<Guid> EnumerateSchemes()
    {
        var schemes = new List<Guid>();
        for (uint index = 0; index < 64; index++)
        {
            Guid scheme = default;
            var size = (uint)sizeof(Guid);
            var error = NativeMethods.PowerEnumerate(0, 0, 0, NativeMethods.ACCESS_SCHEME, index, (byte*)&scheme, ref size);
            if (error != NativeMethods.ERROR_SUCCESS)
            {
                break;
            }

            schemes.Add(scheme);
        }

        return schemes;
    }

    public uint? ReadAcValueIndex(Guid scheme, Guid subGroup, Guid setting) =>
        NativeMethods.PowerReadACValueIndex(0, in scheme, in subGroup, in setting, out var value) == NativeMethods.ERROR_SUCCESS
            ? value
            : null;

    public uint? ReadDcValueIndex(Guid scheme, Guid subGroup, Guid setting) =>
        NativeMethods.PowerReadDCValueIndex(0, in scheme, in subGroup, in setting, out var value) == NativeMethods.ERROR_SUCCESS
            ? value
            : null;

    public void WriteAcValueIndex(Guid scheme, Guid subGroup, Guid setting, uint value) =>
        Check(NativeMethods.PowerWriteACValueIndex(0, in scheme, in subGroup, in setting, value), "写入电源设置（交流）");

    public void WriteDcValueIndex(Guid scheme, Guid subGroup, Guid setting, uint value) =>
        Check(NativeMethods.PowerWriteDCValueIndex(0, in scheme, in subGroup, in setting, value), "写入电源设置（电池）");

    public Guid? GetEffectiveOverlay()
    {
        try
        {
            return NativeMethods.PowerGetEffectiveOverlayScheme(out var overlay) == NativeMethods.ERROR_SUCCESS
                ? overlay
                : null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    public void SetActiveOverlay(Guid overlay)
    {
        try
        {
            Check(NativeMethods.PowerSetActiveOverlayScheme(in overlay), "设置电源模式");
        }
        catch (EntryPointNotFoundException)
        {
            throw new NotSupportedException("此版本的 Windows 不支持“电源模式”设置。");
        }
    }

    private static void Check(uint error, string action)
    {
        if (error != NativeMethods.ERROR_SUCCESS)
        {
            throw new InvalidOperationException($"{action}失败：{new Win32Exception((int)error).Message}（错误码 {error}）");
        }
    }
}
