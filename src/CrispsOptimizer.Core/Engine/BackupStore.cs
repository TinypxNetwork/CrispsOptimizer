using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace CrispsOptimizer.Core.Engine;

/// <summary>某一项优化在第一次应用之前采集到的原始配置。</summary>
public sealed record BackupEntry
{
    public DateTime CapturedUtc { get; set; }

    /// <summary>优化项标题，仅用于人工查看备份文件时辨认。</summary>
    public string Title { get; set; } = string.Empty;

    public JsonElement Data { get; set; }
}

public sealed record PendingReboot
{
    /// <summary>做出需要重启的修改时，系统的开机时间。开机时间变了就说明已经重启过。</summary>
    public DateTime BootTimeUtc { get; set; }
}

public sealed record BackupFile
{
    public int Schema { get; set; } = 1;

    public DateTime CreatedUtc { get; set; }

    public DateTime UpdatedUtc { get; set; }

    public string AppVersion { get; set; } = string.Empty;

    public Dictionary<string, BackupEntry> Entries { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public PendingReboot? PendingReboot { get; set; }
}

/// <summary>
/// 原始配置备份的持久化。
/// <para>
/// 关键约束：某一项的原始快照只在“尚无快照”时写入，之后无论再点多少次优化都不会被覆盖——
/// 否则第二次优化会把“已经优化过的值”当成原始配置存下来，还原功能就失效了。
/// 快照在修改系统之前先落盘，程序中途崩溃也不会丢失原始配置。
/// </para>
/// </summary>
public sealed class BackupStore
{
    public const string FileName = "backup.json";
    private const string HistoryFolder = "history";
    private const int HistoryLimit = 20;

    private readonly object _gate = new();
    private readonly string _directory;
    private readonly string _appVersion;
    private BackupFile _file;

    public BackupStore(string directory, string appVersion)
    {
        _directory = directory;
        _appVersion = appVersion;
        _file = Load();
    }

    /// <summary>默认位置：%ProgramData%\CrispsOptimizer（整机设置的备份放在整机位置）。</summary>
    public static string DefaultDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "CrispsOptimizer");

    public string DirectoryPath => _directory;

    public string FilePath => Path.Combine(_directory, FileName);

    /// <summary>加载时发现的问题（例如备份文件损坏已被隔离），供界面提示。</summary>
    public string? LoadWarning { get; private set; }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _file.Entries.Count;
            }
        }
    }

    public IReadOnlyList<string> Keys
    {
        get
        {
            lock (_gate)
            {
                return [.. _file.Entries.Keys];
            }
        }
    }

    /// <summary>最早一项备份的时间，即“原始配置”的采集时间。</summary>
    public DateTime? EarliestCaptureUtc
    {
        get
        {
            lock (_gate)
            {
                return _file.Entries.Count == 0 ? null : _file.Entries.Values.Min(e => e.CapturedUtc);
            }
        }
    }

    public bool Contains(string key)
    {
        lock (_gate)
        {
            return _file.Entries.ContainsKey(key);
        }
    }

    public BackupEntry? Get(string key)
    {
        lock (_gate)
        {
            return _file.Entries.TryGetValue(key, out var entry) ? entry : null;
        }
    }

    public void Set(string key, BackupEntry entry)
    {
        lock (_gate)
        {
            var entries = new Dictionary<string, BackupEntry>(_file.Entries, StringComparer.OrdinalIgnoreCase) { [key] = entry };
            Save(_file with { Entries = entries });
        }
    }

    public void Remove(string key)
    {
        lock (_gate)
        {
            if (!_file.Entries.ContainsKey(key))
            {
                return;
            }

            var entries = new Dictionary<string, BackupEntry>(_file.Entries, StringComparer.OrdinalIgnoreCase);
            entries.Remove(key);
            Save(_file with { Entries = entries });
        }
    }

    public DateTime? PendingRebootBootTimeUtc
    {
        get
        {
            lock (_gate)
            {
                return _file.PendingReboot?.BootTimeUtc;
            }
        }
    }

    public void SetPendingReboot(DateTime bootTimeUtc)
    {
        lock (_gate)
        {
            Save(_file with { PendingReboot = new PendingReboot { BootTimeUtc = bootTimeUtc } });
        }
    }

    public void ClearPendingReboot()
    {
        lock (_gate)
        {
            if (_file.PendingReboot is not null)
            {
                Save(_file with { PendingReboot = null });
            }
        }
    }

    /// <summary>
    /// 还原之前把当前备份另存一份到 history 目录。还原成功后条目会被删除，
    /// 这份存档是万一还原出错时人工找回原始配置的最后依据。
    /// </summary>
    public string? Archive()
    {
        lock (_gate)
        {
            if (_file.Entries.Count == 0 || !File.Exists(FilePath))
            {
                return null;
            }

            var history = Path.Combine(_directory, HistoryFolder);
            Directory.CreateDirectory(history);
            var target = Path.Combine(history, $"backup-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json");
            File.Copy(FilePath, target, overwrite: true);

            foreach (var stale in new DirectoryInfo(history).GetFiles("backup-*.json").OrderByDescending(f => f.Name).Skip(HistoryLimit))
            {
                stale.Delete();
            }

            return target;
        }
    }

    /// <summary>
    /// 创建并加固备份目录（需已提权）：仅 SYSTEM / Administrators 可写，普通用户只读。
    /// 提权进程会按备份内容修改系统，因此不能让非管理员进程有机会伪造或篡改备份。
    /// 目录若已存在但所有者不是管理员（可能是被预先放置的），整个目录会被改名隔离。
    /// </summary>
    public static void EnsureSecuredDirectory(string directory)
    {
        var info = new DirectoryInfo(directory);
        if (info.Exists && !IsOwnedByAdministrators(info))
        {
            info.MoveTo($"{directory}.untrusted-{DateTime.Now:yyyyMMdd-HHmmss}");
            info = new DirectoryInfo(directory);
        }

        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));

        if (info.Exists)
        {
            info.SetAccessControl(security);
        }
        else
        {
            info.Create(security);
        }
    }

    private static bool IsOwnedByAdministrators(DirectoryInfo directory)
    {
        try
        {
            var owner = directory.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            return owner is not null
                && (owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || owner.IsWellKnown(WellKnownSidType.LocalSystemSid));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException)
        {
            return false;
        }
    }

    private BackupFile Load()
    {
        var path = FilePath;
        if (!File.Exists(path))
        {
            return NewFile();
        }

        try
        {
            var file = JsonSerializer.Deserialize(File.ReadAllText(path), CoreJsonContext.Default.BackupFile);
            if (file is null)
            {
                return NewFile();
            }

            // 反序列化出来的字典不带比较器，这里统一成不区分大小写。
            return file with { Entries = new Dictionary<string, BackupEntry>(file.Entries ?? [], StringComparer.OrdinalIgnoreCase) };
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            LoadWarning = $"备份文件无法读取（{ex.Message}），已按“没有备份”处理。";
            TryQuarantine(path);
            return NewFile();
        }
    }

    private BackupFile NewFile() => new()
    {
        CreatedUtc = DateTime.UtcNow,
        UpdatedUtc = DateTime.UtcNow,
        AppVersion = _appVersion,
    };

    private static void TryQuarantine(string path)
    {
        try
        {
            File.Move(path, $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 未提权时没有写权限，保持原样即可。
        }
    }

    private void Save(BackupFile file)
    {
        file = file with { UpdatedUtc = DateTime.UtcNow, AppVersion = _appVersion };
        Directory.CreateDirectory(_directory);

        // 先写临时文件再原子替换，断电或崩溃不会留下写了一半的备份。
        var path = FilePath;
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(file, CoreJsonContext.Readable.BackupFile));
        File.Move(temp, path, overwrite: true);
        _file = file;
    }
}
