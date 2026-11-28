using System.Text.RegularExpressions;

namespace CrispsOptimizer.Core.Platform;

/// <summary>
/// 当前启动项（{current}）的 BCD 元素读写。读取 BCD 需要管理员权限。
/// </summary>
public interface IBootConfig
{
    /// <returns>元素名 → 值（如 useplatformclock → Yes）。无权读取时返回 null。</returns>
    Task<IReadOnlyDictionary<string, string>?> GetCurrentEntryAsync(bool forceRefresh = false, CancellationToken cancellationToken = default);

    Task SetAsync(string element, bool value, CancellationToken cancellationToken = default);

    Task DeleteAsync(string element, CancellationToken cancellationToken = default);

    void Invalidate();
}

public static class BcdElements
{
    /// <summary>强制使用 HPET 作为系统时钟源（负优化）。</summary>
    public const string UsePlatformClock = "useplatformclock";

    /// <summary>禁用动态时钟节拍。</summary>
    public const string DisableDynamicTick = "disabledynamictick";

    public static bool IsKnown(string element) => element is UsePlatformClock or DisableDynamicTick;

    /// <summary>bcdedit 以 Yes / No 显示布尔元素。</summary>
    public static bool IsYes(string? value) =>
        value is not null && (value.Equals("Yes", StringComparison.OrdinalIgnoreCase)
            || value.Equals("True", StringComparison.OrdinalIgnoreCase)
            || value.Equals("On", StringComparison.OrdinalIgnoreCase));
}

public sealed partial class BcdEditBootConfig(SystemTools tools, bool isElevated) : IBootConfig
{
    private IReadOnlyDictionary<string, string>? _cached;

    public async Task<IReadOnlyDictionary<string, string>?> GetCurrentEntryAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        if (!isElevated)
        {
            return null;
        }

        if (_cached is not null && !forceRefresh)
        {
            return _cached;
        }

        var result = await tools.RunAsync("bcdedit.exe", "/enum {current}", cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            return null;
        }

        _cached = Parse(result.StdOut);
        return _cached;
    }

    public async Task SetAsync(string element, bool value, CancellationToken cancellationToken = default)
    {
        EnsureKnown(element);
        try
        {
            var result = await tools.RunAsync("bcdedit.exe", $"/set {{current}} {element} {(value ? "yes" : "no")}", cancellationToken).ConfigureAwait(false);
            if (!result.Success)
            {
                throw new CommandFailedException($"bcdedit 设置 {element} 失败：{result.Describe()}");
            }
        }
        finally
        {
            Invalidate();
        }
    }

    public async Task DeleteAsync(string element, CancellationToken cancellationToken = default)
    {
        EnsureKnown(element);
        try
        {
            var result = await tools.RunAsync("bcdedit.exe", $"/deletevalue {{current}} {element}", cancellationToken).ConfigureAwait(false);
            if (!result.Success)
            {
                throw new CommandFailedException($"bcdedit 删除 {element} 失败：{result.Describe()}");
            }
        }
        finally
        {
            Invalidate();
        }
    }

    public void Invalidate() => _cached = null;

    /// <summary>
    /// 解析 <c>bcdedit /enum {current}</c>。元素名（useplatformclock 等）在任何显示语言下都是英文小写，
    /// 只有“identifier”这一行的标签会被本地化，这里按“小写英文名 + 至少两个空格 + 值”匹配即可。
    /// </summary>
    internal static IReadOnlyDictionary<string, string> Parse(string output)
    {
        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in ElementRegex().Matches(output))
        {
            entries[match.Groups[1].Value] = match.Groups[2].Value.Trim();
        }

        return entries;
    }

    [GeneratedRegex(@"^([a-z][a-z0-9]+)[ \t]{2,}(\S.*?)[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ElementRegex();

    private static void EnsureKnown(string element)
    {
        if (!BcdElements.IsKnown(element))
        {
            throw new ArgumentException($"不允许修改的 BCD 元素：{element}", nameof(element));
        }
    }
}
