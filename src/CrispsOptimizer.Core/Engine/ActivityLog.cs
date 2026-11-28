using System.Globalization;
using System.Text;

namespace CrispsOptimizer.Core.Engine;

public enum LogLevel
{
    Info,
    Warning,
    Error,
}

public sealed record LogEntry(DateTime Time, LogLevel Level, string Message)
{
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"[{Time:yyyy-MM-dd HH:mm:ss}] [{Level.ToString().ToUpperInvariant()}] {Message}");
}

/// <summary>操作记录：每一次读取之外的动作（改了什么、成功还是失败）都会留痕。</summary>
public interface IActivityLog
{
    void Write(LogLevel level, string message);
}

public static class ActivityLogExtensions
{
    public static void Info(this IActivityLog log, string message) => log.Write(LogLevel.Info, message);

    public static void Warn(this IActivityLog log, string message) => log.Write(LogLevel.Warning, message);

    public static void Error(this IActivityLog log, string message) => log.Write(LogLevel.Error, message);
}

/// <summary>
/// 按天写入文本日志（%LocalAppData%\CrispsOptimizer\logs），并在内存里保留最近的条目供界面查看。
/// 写日志失败绝不影响主流程。
/// </summary>
public sealed class FileActivityLog(string directory) : IActivityLog
{
    private const int MemoryLimit = 500;
    private const int RetainDays = 30;

    private readonly object _gate = new();
    private readonly List<LogEntry> _recent = [];
    private bool _pruned;

    public static string DefaultDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CrispsOptimizer",
        "logs");

    public string DirectoryPath => directory;

    public event EventHandler<LogEntry>? EntryWritten;

    public IReadOnlyList<LogEntry> Recent
    {
        get
        {
            lock (_gate)
            {
                return [.. _recent];
            }
        }
    }

    public void Write(LogLevel level, string message)
    {
        var entry = new LogEntry(DateTime.Now, level, message);
        lock (_gate)
        {
            _recent.Add(entry);
            if (_recent.Count > MemoryLimit)
            {
                _recent.RemoveRange(0, _recent.Count - MemoryLimit);
            }

            try
            {
                Directory.CreateDirectory(directory);
                PruneOnce();
                var path = Path.Combine(directory, $"crisps-{entry.Time:yyyyMMdd}.log");
                File.AppendAllText(path, entry + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // 磁盘只读、目录被占用等情况下只保留内存记录。
            }
        }

        EntryWritten?.Invoke(this, entry);
    }

    private void PruneOnce()
    {
        if (_pruned)
        {
            return;
        }

        _pruned = true;
        var cutoff = DateTime.Now.AddDays(-RetainDays);
        foreach (var file in new DirectoryInfo(directory).GetFiles("crisps-*.log"))
        {
            if (file.LastWriteTime < cutoff)
            {
                file.Delete();
            }
        }
    }
}

/// <summary>不记录任何内容（测试用）。</summary>
public sealed class NullActivityLog : IActivityLog
{
    public void Write(LogLevel level, string message)
    {
    }
}
