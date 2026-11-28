using System.ComponentModel;
using System.Runtime.InteropServices;

namespace CrispsOptimizer.Core.Platform;

/// <summary>
/// 指针加速参数（控制面板“提高指针精确度”）。
/// Speed: 0 = 关闭加速，1 = 一级加速（Windows 默认），2 = 二级加速。
/// </summary>
public sealed record MouseParameters(int Threshold1, int Threshold2, int Speed)
{
    /// <summary>Windows 默认：开启“提高指针精确度”。</summary>
    public static MouseParameters WindowsDefault { get; } = new(6, 10, 1);

    /// <summary>关闭加速：鼠标位移与光标位移保持线性 1:1。</summary>
    public static MouseParameters NoAcceleration { get; } = new(0, 0, 0);

    public bool AccelerationEnabled => Speed != 0;
}

public interface IMouseSettings
{
    MouseParameters Get();

    /// <summary>立即生效，并写回 HKCU\Control Panel\Mouse 以便下次登录保持。</summary>
    void Set(MouseParameters parameters);
}

public sealed class WindowsMouseSettings : IMouseSettings
{
    public unsafe MouseParameters Get()
    {
        var values = stackalloc int[3];
        if (!NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETMOUSE, 0, values, 0))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "读取鼠标加速参数失败");
        }

        return new MouseParameters(values[0], values[1], values[2]);
    }

    public unsafe void Set(MouseParameters parameters)
    {
        var values = stackalloc int[3];
        values[0] = parameters.Threshold1;
        values[1] = parameters.Threshold2;
        values[2] = parameters.Speed;
        const uint flags = NativeMethods.SPIF_UPDATEINIFILE | NativeMethods.SPIF_SENDCHANGE;
        if (!NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETMOUSE, 0, values, flags))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "写入鼠标加速参数失败");
        }
    }
}
