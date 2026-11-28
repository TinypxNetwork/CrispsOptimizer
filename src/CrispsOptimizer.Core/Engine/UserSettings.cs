using System.Text.Json;
using CrispsOptimizer.Core.Tweaks;

namespace CrispsOptimizer.Core.Engine;

/// <summary>当前用户的偏好设置（不涉及任何系统配置）。</summary>
public sealed record UserSettings
{
    /// <summary>System / Light / Dark。</summary>
    public string Theme { get; set; } = "System";

    /// <summary>用户对“是否包含在一键优化中”的显式选择；没有记录的项按其默认档位处理。</summary>
    public Dictionary<string, bool> OneClick { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>程序运行期间保持系统最高时钟分辨率（0.5 ms）。</summary>
    public bool HoldTimerResolution { get; set; }

    /// <summary>一键优化前先创建系统还原点。</summary>
    public bool CreateRestorePoint { get; set; }

    /// <summary>某一项是否包含在一键优化中：推荐项默认包含，可选项默认不包含。</summary>
    public bool IsIncluded(TweakDescriptor descriptor) =>
        OneClick.TryGetValue(descriptor.Id, out var included)
            ? included
            : descriptor.Tier == TweakTier.Recommended;

    public UserSettings WithIncluded(TweakDescriptor descriptor, bool included)
    {
        var map = new Dictionary<string, bool>(OneClick, StringComparer.OrdinalIgnoreCase);
        if (included == (descriptor.Tier == TweakTier.Recommended))
        {
            map.Remove(descriptor.Id);
        }
        else
        {
            map[descriptor.Id] = included;
        }

        return this with { OneClick = map };
    }
}

public sealed class UserSettingsStore(string directory)
{
    private const string FileName = "settings.json";

    public static string DefaultDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CrispsOptimizer");

    public UserSettings Load()
    {
        try
        {
            var path = Path.Combine(directory, FileName);
            if (File.Exists(path))
            {
                var settings = JsonSerializer.Deserialize(File.ReadAllText(path), CoreJsonContext.Default.UserSettings);
                if (settings is not null)
                {
                    return settings with { OneClick = new Dictionary<string, bool>(settings.OneClick ?? [], StringComparer.OrdinalIgnoreCase) };
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // 设置文件损坏时回到默认值。
        }

        return new UserSettings();
    }

    public void Save(UserSettings settings)
    {
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, FileName), JsonSerializer.Serialize(settings, CoreJsonContext.Readable.UserSettings));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // 偏好保存失败不影响功能。
        }
    }
}
