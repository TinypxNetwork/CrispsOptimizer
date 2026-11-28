using System.Runtime.InteropServices;

namespace CrispsOptimizer.Core.Platform;

/// <summary>NVIDIA 驱动“Vulkan/OpenGL 呈现方法”的取值（NvApiDriverSettings.h: EValues_OGL_CPL_PREFER_DXPRESENT）。</summary>
public static class OpenGlPresentMethod
{
    /// <summary>优先原生。</summary>
    public const uint PreferNative = 0;

    /// <summary>优先分层在 DXGI 交换链上。</summary>
    public const uint PreferLayeredOnDxgi = 1;

    /// <summary>自动（驱动默认）。</summary>
    public const uint Auto = 2;

    public static string Describe(uint value) => value switch
    {
        PreferNative => "优先原生",
        PreferLayeredOnDxgi => "优先分层在 DXGI 交换链上",
        Auto => "自动（驱动默认）",
        _ => $"未知取值 {value}",
    };
}

/// <summary>javaw.exe 在显卡驱动配置里的 OpenGL 呈现方式现状。</summary>
/// <param name="ProfileName">javaw.exe 所属的驱动配置文件；尚未关联任何配置文件时为 null。</param>
/// <param name="EffectiveValue">当前实际生效的取值。</param>
/// <param name="UserValue">该配置文件上由用户显式设置的值；继承自默认值时为 null。</param>
public sealed record GpuPresentState(string? ProfileName, uint EffectiveValue, uint? UserValue);

/// <summary>
/// 显卡驱动的按程序配置。目前只有 NVIDIA 驱动公开了把 OpenGL 桥接到 DXGI 交换链的开关。
/// </summary>
public interface IGpuProfile
{
    /// <summary>驱动接口是否可用（已安装 NVIDIA 驱动且 NVAPI 初始化成功）。</summary>
    bool IsAvailable { get; }

    /// <summary>读取 <paramref name="executable"/> 的 OpenGL 呈现方式。驱动不可用时返回 null。</summary>
    GpuPresentState? GetPresentMethod(string executable);

    /// <summary>
    /// 为 <paramref name="executable"/> 设置呈现方式。该程序没有关联的驱动配置文件时，
    /// 用 <paramref name="profileNameIfCreated"/> 新建一个并把程序加进去。
    /// </summary>
    void SetPresentMethod(string executable, uint value, string profileNameIfCreated);

    /// <summary>删除该程序配置文件上的显式设置，回到驱动默认/预定义值。</summary>
    void ClearPresentMethod(string executable);

    /// <summary>删除由本程序创建的配置文件（仅当它名为 <paramref name="profileName"/> 且不含其它设置）。</summary>
    void RemoveProfileIfEmpty(string profileName);
}

public sealed class GpuProfileException(string message) : Exception(message);

/// <summary>没有受支持的显卡驱动时使用。</summary>
public sealed class NullGpuProfile : IGpuProfile
{
    public bool IsAvailable => false;

    public GpuPresentState? GetPresentMethod(string executable) => null;

    public void SetPresentMethod(string executable, uint value, string profileNameIfCreated) =>
        throw new GpuProfileException("未检测到受支持的显卡驱动。");

    public void ClearPresentMethod(string executable) =>
        throw new GpuProfileException("未检测到受支持的显卡驱动。");

    public void RemoveProfileIfEmpty(string profileName)
    {
    }
}

/// <summary>
/// 通过 NVAPI 的 DRS（Driver Settings）接口读写 NVIDIA 驱动配置文件。
/// <para>
/// 结构体不声明为托管 struct，而是按 nvapi.h 中的定义手工计算偏移后读写原始缓冲区。
/// NVAPI 的 version 字段里编码了 sizeof(struct)，尺寸不符时驱动会返回
/// NVAPI_INCOMPATIBLE_STRUCT_VERSION 而不是越界读写，这是这里的安全网。
/// </para>
/// </summary>
public sealed unsafe class NvidiaGpuProfile : IGpuProfile
{
    // nvapi_interface.h
    private const uint IdInitialize = 0x0150E828;
    private const uint IdCreateSession = 0x0694D52E;
    private const uint IdDestroySession = 0xDAD9CFF8;
    private const uint IdLoadSettings = 0x375DBD6B;
    private const uint IdSaveSettings = 0xFCBC7E14;
    private const uint IdCreateProfile = 0xCC176068;
    private const uint IdDeleteProfile = 0x17093206;
    private const uint IdGetProfileInfo = 0x61CD6FD6;
    private const uint IdFindProfileByName = 0x7E4A9A0B;
    private const uint IdCreateApplication = 0x4347A9DE;
    private const uint IdFindApplicationByName = 0xEEE566B2;
    private const uint IdSetSetting = 0x577DD202;
    private const uint IdGetSetting = 0x73BF8338;
    private const uint IdDeleteProfileSetting = 0xE4A26362;

    // NvApiDriverSettings.h: OGL_CPL_PREFER_DXPRESENT_ID
    private const uint SettingPresentMethod = 0x20D690F8;

    // nvapi_lite_common.h: NvAPI_Status
    private const int NVAPI_OK = 0;
    private const int NVAPI_SETTING_NOT_FOUND = -160;
    private const int NVAPI_PROFILE_NOT_FOUND = -163;
    private const int NVAPI_EXECUTABLE_NOT_FOUND = -166;
    private const int NVAPI_EXECUTABLE_PATH_IS_AMBIGUOUS = -182;

    // nvapi.h: NvAPI_UnicodeString = NvU16[2048]
    private const int UnicodeStringBytes = 2048 * 2;

    // NVDRS_BINARY_SETTING：NvU32 valueLength + NvU8 valueData[NVAPI_BINARY_DATA_MAX = 4096]
    private const int BinarySettingBytes = 4 + 4096;                            // 4100

    // NVDRS_SETTING_V1（#pragma pack 4）。两个取值联合体各自的大小等于其中最大的成员 NVDRS_BINARY_SETTING。
    // 结构体总大小由各字段偏移逐项推导，不手算：version 字段里编码着 sizeof，错一个字节驱动就会拒绝。
    private const int SettingIdOffset = 4 + UnicodeStringBytes;                 // 4100
    private const int SettingTypeOffset = SettingIdOffset + 4;                  // 4104
    private const int SettingLocationOffset = SettingTypeOffset + 4;            // 4108
    private const int SettingIsCurrentPredefinedOffset = SettingLocationOffset + 4; // 4112
    private const int SettingPredefinedValueOffset = SettingIsCurrentPredefinedOffset + 8; // 4120
    private const int SettingCurrentValueOffset = SettingPredefinedValueOffset + BinarySettingBytes; // 8220
    internal const int SettingSize = SettingCurrentValueOffset + BinarySettingBytes; // 12320
    private const uint SettingVersion = SettingSize | (1u << 16);
    private const uint SettingTypeDword = 0;
    private const uint SettingLocationCurrentProfile = 0;

    // NVDRS_APPLICATION_V4
    internal const int ApplicationSize = 8 + (UnicodeStringBytes * 4) + 4 + UnicodeStringBytes; // 20492
    private const uint ApplicationVersion = ApplicationSize | (4u << 16);
    private const int ApplicationNameOffset = 8;
    private const int ApplicationFriendlyNameOffset = ApplicationNameOffset + UnicodeStringBytes;

    // NVDRS_PROFILE_V1
    internal const int ProfileSize = 4 + UnicodeStringBytes + 16; // 4116
    private const uint ProfileVersion = ProfileSize | (1u << 16);
    private const int ProfileNameOffset = 4;
    private const int ProfileGpuSupportOffset = ProfileNameOffset + UnicodeStringBytes; // 4100
    private const int ProfileIsPredefinedOffset = ProfileGpuSupportOffset + 4;          // 4104
    private const int ProfileNumOfSettingsOffset = ProfileIsPredefinedOffset + 8;       // 4112

    private readonly object _gate = new();
    private readonly delegate* unmanaged[Cdecl]<uint, nint> _queryInterface;
    private readonly bool _initialized;

    public NvidiaGpuProfile()
    {
        // NVAPI 只有 x64 版本；固定从 System32 加载，不走 DLL 搜索路径。
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            return;
        }

        var path = Path.Combine(Environment.SystemDirectory, "nvapi64.dll");
        if (!File.Exists(path) || !NativeLibrary.TryLoad(path, out var library))
        {
            return;
        }

        if (!NativeLibrary.TryGetExport(library, "nvapi_QueryInterface", out var export))
        {
            return;
        }

        _queryInterface = (delegate* unmanaged[Cdecl]<uint, nint>)export;
        var initialize = (delegate* unmanaged[Cdecl]<int>)_queryInterface(IdInitialize);
        _initialized = initialize != null && initialize() == NVAPI_OK;
    }

    public bool IsAvailable => _initialized;

    public GpuPresentState? GetPresentMethod(string executable)
    {
        if (!_initialized)
        {
            return null;
        }

        lock (_gate)
        {
            using var session = OpenSession();
            var profile = FindApplicationProfile(session.Handle, executable);
            if (profile == 0)
            {
                // 没有专属配置文件：实际生效的是全局默认值。
                return new GpuPresentState(null, OpenGlPresentMethod.Auto, null);
            }

            var name = ReadProfileName(session.Handle, profile);
            var (effective, userValue) = ReadSetting(session.Handle, profile);
            return new GpuPresentState(name, effective, userValue);
        }
    }

    public void SetPresentMethod(string executable, uint value, string profileNameIfCreated)
    {
        EnsureAvailable();
        if (value > OpenGlPresentMethod.Auto)
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        lock (_gate)
        {
            using var session = OpenSession();
            var profile = FindApplicationProfile(session.Handle, executable);
            if (profile == 0)
            {
                profile = CreateProfileWithApplication(session.Handle, profileNameIfCreated, executable);
            }

            var setting = stackalloc byte[SettingSize];
            new Span<byte>(setting, SettingSize).Clear();
            *(uint*)setting = SettingVersion;
            *(uint*)(setting + SettingIdOffset) = SettingPresentMethod;
            *(uint*)(setting + SettingTypeOffset) = SettingTypeDword;
            *(uint*)(setting + SettingCurrentValueOffset) = value;

            var setSetting = (delegate* unmanaged[Cdecl]<nint, nint, byte*, int>)Resolve(IdSetSetting);
            Check(setSetting(session.Handle, profile, setting), "写入 OpenGL 呈现方式");
            Save(session.Handle);
        }
    }

    public void ClearPresentMethod(string executable)
    {
        EnsureAvailable();
        lock (_gate)
        {
            using var session = OpenSession();
            var profile = FindApplicationProfile(session.Handle, executable);
            if (profile == 0)
            {
                return;
            }

            var deleteSetting = (delegate* unmanaged[Cdecl]<nint, nint, uint, int>)Resolve(IdDeleteProfileSetting);
            var status = deleteSetting(session.Handle, profile, SettingPresentMethod);
            if (status is not (NVAPI_OK or NVAPI_SETTING_NOT_FOUND))
            {
                Check(status, "清除 OpenGL 呈现方式");
            }

            Save(session.Handle);
        }
    }

    public void RemoveProfileIfEmpty(string profileName)
    {
        if (!_initialized)
        {
            return;
        }

        lock (_gate)
        {
            using var session = OpenSession();
            var nameBuffer = stackalloc byte[UnicodeStringBytes];
            WriteUnicodeString(nameBuffer, profileName);

            nint profile = 0;
            var findProfile = (delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)Resolve(IdFindProfileByName);
            if (findProfile(session.Handle, nameBuffer, &profile) != NVAPI_OK || profile == 0)
            {
                return;
            }

            var info = stackalloc byte[ProfileSize];
            new Span<byte>(info, ProfileSize).Clear();
            *(uint*)info = ProfileVersion;
            var getProfileInfo = (delegate* unmanaged[Cdecl]<nint, nint, byte*, int>)Resolve(IdGetProfileInfo);
            Check(getProfileInfo(session.Handle, profile, info), "读取驱动配置文件信息");

            // 预定义配置文件或用户已在其中添加其它设置时，一律不删除。
            var isPredefined = *(uint*)(info + ProfileIsPredefinedOffset) != 0;
            var settingCount = *(uint*)(info + ProfileNumOfSettingsOffset);
            if (isPredefined || settingCount != 0)
            {
                return;
            }

            var deleteProfile = (delegate* unmanaged[Cdecl]<nint, nint, int>)Resolve(IdDeleteProfile);
            Check(deleteProfile(session.Handle, profile), "删除驱动配置文件");
            Save(session.Handle);
        }
    }

    private nint FindApplicationProfile(nint session, string executable)
    {
        var nameBuffer = stackalloc byte[UnicodeStringBytes];
        WriteUnicodeString(nameBuffer, executable);

        var application = stackalloc byte[ApplicationSize];
        new Span<byte>(application, ApplicationSize).Clear();
        *(uint*)application = ApplicationVersion;

        nint profile = 0;
        var find = (delegate* unmanaged[Cdecl]<nint, byte*, nint*, byte*, int>)Resolve(IdFindApplicationByName);
        var status = find(session, nameBuffer, &profile, application);
        switch (status)
        {
            case NVAPI_OK:
                return profile;
            case NVAPI_EXECUTABLE_NOT_FOUND:
            case NVAPI_PROFILE_NOT_FOUND:
                return 0;
            case NVAPI_EXECUTABLE_PATH_IS_AMBIGUOUS:
                throw new GpuProfileException(
                    $"驱动中有多个配置文件都匹配 {executable}，无法自动判断应修改哪一个，请在 NVIDIA 控制面板中手动设置。");
            default:
                Check(status, $"查找 {executable} 的驱动配置文件");
                return 0;
        }
    }

    private nint CreateProfileWithApplication(nint session, string profileName, string executable)
    {
        var nameBuffer = stackalloc byte[UnicodeStringBytes];
        WriteUnicodeString(nameBuffer, profileName);

        // 之前创建过同名配置文件（例如用户手动把 javaw.exe 移走了）则直接复用。
        nint profile = 0;
        var findProfile = (delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)Resolve(IdFindProfileByName);
        if (findProfile(session, nameBuffer, &profile) != NVAPI_OK || profile == 0)
        {
            var info = stackalloc byte[ProfileSize];
            new Span<byte>(info, ProfileSize).Clear();
            *(uint*)info = ProfileVersion;
            WriteUnicodeString(info + ProfileNameOffset, profileName);
            *(uint*)(info + ProfileGpuSupportOffset) = 1; // geforce

            var createProfile = (delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)Resolve(IdCreateProfile);
            Check(createProfile(session, info, &profile), "创建驱动配置文件");
        }

        var application = stackalloc byte[ApplicationSize];
        new Span<byte>(application, ApplicationSize).Clear();
        *(uint*)application = ApplicationVersion;
        WriteUnicodeString(application + ApplicationNameOffset, executable);
        WriteUnicodeString(application + ApplicationFriendlyNameOffset, "Minecraft Java (" + executable + ")");

        var createApplication = (delegate* unmanaged[Cdecl]<nint, nint, byte*, int>)Resolve(IdCreateApplication);
        Check(createApplication(session, profile, application), $"把 {executable} 加入驱动配置文件");
        return profile;
    }

    private string ReadProfileName(nint session, nint profile)
    {
        var info = stackalloc byte[ProfileSize];
        new Span<byte>(info, ProfileSize).Clear();
        *(uint*)info = ProfileVersion;
        var getProfileInfo = (delegate* unmanaged[Cdecl]<nint, nint, byte*, int>)Resolve(IdGetProfileInfo);
        Check(getProfileInfo(session, profile, info), "读取驱动配置文件信息");
        return new string((char*)(info + ProfileNameOffset));
    }

    private (uint Effective, uint? UserValue) ReadSetting(nint session, nint profile)
    {
        var setting = stackalloc byte[SettingSize];
        new Span<byte>(setting, SettingSize).Clear();
        *(uint*)setting = SettingVersion;

        var getSetting = (delegate* unmanaged[Cdecl]<nint, nint, uint, byte*, int>)Resolve(IdGetSetting);
        var status = getSetting(session, profile, SettingPresentMethod, setting);
        if (status == NVAPI_SETTING_NOT_FOUND)
        {
            return (OpenGlPresentMethod.Auto, null);
        }

        Check(status, "读取 OpenGL 呈现方式");

        var value = *(uint*)(setting + SettingCurrentValueOffset);
        var location = *(uint*)(setting + SettingLocationOffset);
        var isCurrentPredefined = *(uint*)(setting + SettingIsCurrentPredefinedOffset) != 0;
        var isUserValue = location == SettingLocationCurrentProfile && !isCurrentPredefined;
        return (value, isUserValue ? value : null);
    }

    private Session OpenSession()
    {
        nint handle = 0;
        var create = (delegate* unmanaged[Cdecl]<nint*, int>)Resolve(IdCreateSession);
        Check(create(&handle), "创建驱动配置会话");

        var session = new Session(this, handle);
        try
        {
            var load = (delegate* unmanaged[Cdecl]<nint, int>)Resolve(IdLoadSettings);
            Check(load(handle), "加载驱动配置");
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private void Save(nint session)
    {
        var save = (delegate* unmanaged[Cdecl]<nint, int>)Resolve(IdSaveSettings);
        Check(save(session), "保存驱动配置");
    }

    private nint Resolve(uint id)
    {
        var pointer = _queryInterface(id);
        if (pointer == 0)
        {
            throw new GpuProfileException($"当前 NVIDIA 驱动不支持所需的接口（0x{id:X8}）。");
        }

        return pointer;
    }

    private void EnsureAvailable()
    {
        if (!_initialized)
        {
            throw new GpuProfileException("未检测到可用的 NVIDIA 显卡驱动。");
        }
    }

    private static void WriteUnicodeString(byte* destination, string text)
    {
        var span = new Span<char>(destination, UnicodeStringBytes / 2);
        span.Clear();
        if (text.Length >= span.Length)
        {
            throw new ArgumentException("字符串过长。", nameof(text));
        }

        text.AsSpan().CopyTo(span);
    }

    private static void Check(int status, string action)
    {
        if (status != NVAPI_OK)
        {
            throw new GpuProfileException($"{action}失败（NVAPI 状态码 {status}）。");
        }
    }

    private sealed class Session(NvidiaGpuProfile owner, nint handle) : IDisposable
    {
        public nint Handle { get; } = handle;

        public void Dispose()
        {
            var destroy = (delegate* unmanaged[Cdecl]<nint, int>)owner._queryInterface(IdDestroySession);
            if (destroy != null)
            {
                destroy(Handle);
            }
        }
    }
}
