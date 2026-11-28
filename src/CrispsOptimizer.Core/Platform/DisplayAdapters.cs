using System.Runtime.InteropServices;

namespace CrispsOptimizer.Core.Platform;

/// <summary>一块真实的显卡。</summary>
public sealed record GpuInfo(string Name, uint VendorId, uint DeviceId)
{
    public const uint VendorNvidia = 0x10DE;
    public const uint VendorAmd = 0x1002;
    public const uint VendorIntel = 0x8086;
    public const uint VendorQualcomm = 0x5143;

    public bool IsNvidia => VendorId == VendorNvidia;

    public bool IsAmd => VendorId == VendorAmd;

    public bool IsIntel => VendorId == VendorIntel;
}

/// <summary>
/// 通过 DXGI 枚举显卡。
/// <para>
/// 没有用 WMI 的 Win32_VideoController：装有远程桌面/串流软件的虚拟显示适配器时，
/// 那个查询可能要好几秒才返回；DXGI 枚举是毫秒级的，而且只返回当前在场的适配器。
/// </para>
/// </summary>
public static unsafe partial class DisplayAdapters
{
    private const int DescriptionChars = 128;
    private const int VendorIdOffset = DescriptionChars * 2;      // 256
    private const int DeviceIdOffset = VendorIdOffset + 4;        // 260
    private const int FlagsOffset = 304;                          // 64 位进程下 DXGI_ADAPTER_DESC1.Flags 的偏移
    private const int DescBufferSize = 320;
    private const uint DXGI_ADAPTER_FLAG_SOFTWARE = 2;

    private const int VtblRelease = 2;
    private const int VtblFactoryEnumAdapters1 = 12;
    private const int VtblAdapterGetDesc1 = 10;

    private static readonly Guid IID_IDXGIFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");

    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(in Guid riid, out nint factory);

    /// <summary>返回硬件显卡（不含软件渲染器与虚拟显示适配器）。任何失败都只返回空列表。</summary>
    public static IReadOnlyList<GpuInfo> Enumerate()
    {
        var adapters = new List<GpuInfo>();
        if (nint.Size != 8)
        {
            return adapters;
        }

        try
        {
            if (CreateDXGIFactory1(in IID_IDXGIFactory1, out var factory) < 0 || factory == 0)
            {
                return adapters;
            }

            try
            {
                var factoryVtbl = *(nint**)factory;
                var enumAdapters1 = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)factoryVtbl[VtblFactoryEnumAdapters1];
                var description = stackalloc byte[DescBufferSize];

                for (uint index = 0; index < 16; index++)
                {
                    nint adapter = 0;
                    if (enumAdapters1(factory, index, &adapter) < 0 || adapter == 0)
                    {
                        break;
                    }

                    try
                    {
                        var adapterVtbl = *(nint**)adapter;
                        var getDesc1 = (delegate* unmanaged[Stdcall]<nint, byte*, int>)adapterVtbl[VtblAdapterGetDesc1];
                        new Span<byte>(description, DescBufferSize).Clear();
                        if (getDesc1(adapter, description) < 0)
                        {
                            continue;
                        }

                        var flags = *(uint*)(description + FlagsOffset);
                        var vendor = *(uint*)(description + VendorIdOffset);
                        var device = *(uint*)(description + DeviceIdOffset);
                        var name = new string((char*)description, 0, DescriptionChars);
                        var terminator = name.IndexOf('\0');
                        name = (terminator >= 0 ? name[..terminator] : name).Trim();

                        var isHardware = (flags & DXGI_ADAPTER_FLAG_SOFTWARE) == 0
                            && vendor is GpuInfo.VendorNvidia or GpuInfo.VendorAmd or GpuInfo.VendorIntel or GpuInfo.VendorQualcomm;
                        if (isHardware && !adapters.Any(a => a.VendorId == vendor && a.DeviceId == device))
                        {
                            adapters.Add(new GpuInfo(name, vendor, device));
                        }
                    }
                    finally
                    {
                        Release(adapter);
                    }
                }
            }
            finally
            {
                Release(factory);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // 没有 DXGI（极端精简的系统）时不影响其它功能。
        }

        return adapters;
    }

    private static void Release(nint unknown)
    {
        var vtbl = *(nint**)unknown;
        ((delegate* unmanaged[Stdcall]<nint, uint>)vtbl[VtblRelease])(unknown);
    }
}
