using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using CrispsOptimizer.Core.Engine;
using CrispsOptimizer.Core.Network;
using CrispsOptimizer.Core.Platform;
using CrispsOptimizer.Core.Tweaks;

namespace CrispsOptimizer.Core;

/// <summary>
/// System.Text.Json 源生成上下文：不依赖运行时反射，裁剪 / AOT 发布后仍可正常序列化。
/// <para>
/// 这里登记的类型都用 <c>{ get; set; }</c> 而不是 <c>init</c>：源生成器把 init 属性当作构造参数，
/// JSON 里缺少某个字段时会用 default 覆盖掉属性初始值（空数组变成 null）。
/// 备份文件可能被手工编辑或残缺，缺失字段应回到安全的默认值；
/// 而显式写成 null 的非空字段则由 <c>RespectNullableAnnotations</c> 直接判为数据损坏。
/// </para>
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    WriteIndented = true,
    UseStringEnumConverter = true,
    RespectNullableAnnotations = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(NetworkState))]
[JsonSerializable(typeof(NetOpBatch))]
[JsonSerializable(typeof(RegValue))]
[JsonSerializable(typeof(RegistrySnapshot))]
[JsonSerializable(typeof(MouseSnapshot))]
[JsonSerializable(typeof(RscSnapshot))]
[JsonSerializable(typeof(AdvancedSnapshot))]
[JsonSerializable(typeof(QosSnapshot))]
[JsonSerializable(typeof(PowerPlanSnapshot))]
[JsonSerializable(typeof(UsbSuspendSnapshot))]
[JsonSerializable(typeof(BcdSnapshot))]
[JsonSerializable(typeof(GpuPresentSnapshot))]
[JsonSerializable(typeof(AutoTuningSnapshot))]
[JsonSerializable(typeof(LoopbackSnapshot))]
[JsonSerializable(typeof(RssSnapshot))]
[JsonSerializable(typeof(BackupFile))]
[JsonSerializable(typeof(UserSettings))]
public sealed partial class CoreJsonContext : JsonSerializerContext
{
    /// <summary>
    /// 写给人看的文件（备份、设置）用这个实例：中文原样写出，而不是转成 \uXXXX。
    /// 这些文件只会被本程序按 JSON 读回，不会嵌入 HTML/脚本，放宽转义没有安全影响。
    /// </summary>
    public static CoreJsonContext Readable => s_readable ??= new CoreJsonContext(new JsonSerializerOptions(Default.Options)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    });

    // 必须惰性创建：源生成器生成的另一半 partial 类里有自己的静态字段，
    // 跨文件的静态初始化顺序不确定，写成字段初始值会在 Default 还没准备好时就去读它。
    private static CoreJsonContext? s_readable;
}
