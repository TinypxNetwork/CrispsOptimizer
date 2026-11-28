using System.Globalization;
using Microsoft.Win32;

namespace CrispsOptimizer.Core.Platform;

public enum RegHive
{
    LocalMachine,
    CurrentUser,
}

public enum RegKind
{
    DWord,
    QWord,
    String,
    ExpandString,
    MultiString,
    Binary,
}

/// <summary>
/// 可序列化的注册表值。备份文件中按原类型保存，还原时写回完全相同的类型与数据。
/// </summary>
public sealed record RegValue
{
    public RegKind Kind { get; set; }

    /// <summary>DWord / QWord 的数值。</summary>
    public ulong Number { get; set; }

    /// <summary>String / ExpandString 的文本；Binary 时为 Base64。</summary>
    public string? Text { get; set; }

    /// <summary>MultiString 的各行。</summary>
    public string[]? Items { get; set; }

    public static RegValue DWord(uint value) => new() { Kind = RegKind.DWord, Number = value };

    public static RegValue Str(string value) => new() { Kind = RegKind.String, Text = value };

    public bool IsDWord(uint value) => Kind == RegKind.DWord && Number == value;

    public bool ValueEquals(RegValue? other)
    {
        if (other is null || other.Kind != Kind)
        {
            return false;
        }

        return Kind switch
        {
            RegKind.DWord or RegKind.QWord => Number == other.Number,
            RegKind.MultiString => (Items ?? []).SequenceEqual(other.Items ?? []),
            _ => string.Equals(Text, other.Text, StringComparison.Ordinal),
        };
    }

    public string ToDisplayString() => Kind switch
    {
        RegKind.DWord when Number > 9 => string.Create(CultureInfo.InvariantCulture, $"{Number} (0x{Number:X8})"),
        RegKind.DWord or RegKind.QWord => Number.ToString(CultureInfo.InvariantCulture),
        RegKind.MultiString => string.Join(" | ", Items ?? []),
        RegKind.Binary => "(二进制数据)",
        _ => Text ?? string.Empty,
    };
}

/// <summary>
/// 注册表访问抽象。真实实现始终使用 64 位视图；测试中使用内存实现。
/// </summary>
public interface IRegistry
{
    /// <returns>键或值不存在时返回 null。</returns>
    RegValue? GetValue(RegHive hive, string keyPath, string valueName);

    /// <summary>写入值，键不存在时自动创建。</summary>
    void SetValue(RegHive hive, string keyPath, string valueName, RegValue value);

    /// <summary>删除值；值或键不存在时不报错。</summary>
    void DeleteValue(RegHive hive, string keyPath, string valueName);

    bool KeyExists(RegHive hive, string keyPath);

    IReadOnlyList<string> GetSubKeyNames(RegHive hive, string keyPath);
}

public sealed class WindowsRegistry : IRegistry
{
    private static RegistryKey OpenBase(RegHive hive) => RegistryKey.OpenBaseKey(
        hive == RegHive.LocalMachine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser,
        RegistryView.Registry64);

    public RegValue? GetValue(RegHive hive, string keyPath, string valueName)
    {
        using var root = OpenBase(hive);
        using var key = root.OpenSubKey(keyPath, writable: false);
        if (key is null)
        {
            return null;
        }

        var raw = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (raw is null)
        {
            return null;
        }

        return key.GetValueKind(valueName) switch
        {
            RegistryValueKind.DWord => new RegValue { Kind = RegKind.DWord, Number = unchecked((uint)(int)raw) },
            RegistryValueKind.QWord => new RegValue { Kind = RegKind.QWord, Number = unchecked((ulong)(long)raw) },
            RegistryValueKind.String => new RegValue { Kind = RegKind.String, Text = (string)raw },
            RegistryValueKind.ExpandString => new RegValue { Kind = RegKind.ExpandString, Text = (string)raw },
            RegistryValueKind.MultiString => new RegValue { Kind = RegKind.MultiString, Items = (string[])raw },
            _ => new RegValue { Kind = RegKind.Binary, Text = raw is byte[] bytes ? Convert.ToBase64String(bytes) : null },
        };
    }

    public void SetValue(RegHive hive, string keyPath, string valueName, RegValue value)
    {
        using var root = OpenBase(hive);
        using var key = root.CreateSubKey(keyPath, writable: true)
            ?? throw new InvalidOperationException($"无法打开或创建注册表键：{keyPath}");

        switch (value.Kind)
        {
            case RegKind.DWord:
                key.SetValue(valueName, unchecked((int)(uint)value.Number), RegistryValueKind.DWord);
                break;
            case RegKind.QWord:
                key.SetValue(valueName, unchecked((long)value.Number), RegistryValueKind.QWord);
                break;
            case RegKind.String:
                key.SetValue(valueName, value.Text ?? string.Empty, RegistryValueKind.String);
                break;
            case RegKind.ExpandString:
                key.SetValue(valueName, value.Text ?? string.Empty, RegistryValueKind.ExpandString);
                break;
            case RegKind.MultiString:
                key.SetValue(valueName, value.Items ?? [], RegistryValueKind.MultiString);
                break;
            case RegKind.Binary:
                key.SetValue(valueName, Convert.FromBase64String(value.Text ?? string.Empty), RegistryValueKind.Binary);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(value), value.Kind, "不支持的注册表值类型");
        }
    }

    public void DeleteValue(RegHive hive, string keyPath, string valueName)
    {
        using var root = OpenBase(hive);
        using var key = root.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public bool KeyExists(RegHive hive, string keyPath)
    {
        using var root = OpenBase(hive);
        using var key = root.OpenSubKey(keyPath, writable: false);
        return key is not null;
    }

    public IReadOnlyList<string> GetSubKeyNames(RegHive hive, string keyPath)
    {
        using var root = OpenBase(hive);
        using var key = root.OpenSubKey(keyPath, writable: false);
        return key?.GetSubKeyNames() ?? [];
    }
}
