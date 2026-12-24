using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using StartIconStudio.Models;

namespace StartIconStudio.Services;

public sealed class CustomRecord
{
    public string Id { get; set; } = string.Empty;

    public string Kind { get; set; } = nameof(AppKind.Desktop);

    /// <summary>用户自定义的显示名称。</summary>
    public string? DisplayName { get; set; }

    /// <summary>生成的多尺寸 .ico 绝对路径。</summary>
    public string? IconPath { get; set; }

    /// <summary>商店应用的代理快捷方式路径。</summary>
    public string? ProxyLnkPath { get; set; }

    /// <summary>被就地修改的原始 .lnk 路径。</summary>
    public string? OriginalLnkPath { get; set; }

    /// <summary>改名后当前生效的 .lnk 路径（用于跨扫描匹配）。</summary>
    public string? CurrentLnkPath { get; set; }

    public string? OriginalName { get; set; }

    public string? OriginalIconLocation { get; set; }

    public int OriginalIconIndex { get; set; }

    /// <summary>原始 .lnk 的字节备份路径。</summary>
    public string? BackupLnkPath { get; set; }

    public string? Target { get; set; }

    public string? Aumid { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;

    [JsonIgnore]
    public bool HasIcon => !string.IsNullOrEmpty(IconPath) && File.Exists(IconPath);
}

/// <summary>
/// 自定义记录与备份的落盘管理：
/// %LOCALAPPDATA%\StartIconStudio\{icons, backups, state.json}
/// </summary>
public static class CustomizationStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static Dictionary<string, CustomRecord> _records = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>数据目录可配置，因此这里始终跟随 AppPaths 的当前值，不能在类型初始化时固定下来。</summary>
    public static string Root => AppPaths.Root;

    public static string IconsDirectory => AppPaths.IconsDirectory;

    public static string BackupsDirectory => AppPaths.BackupsDirectory;

    private static string StatePath => AppPaths.StatePath;

    public static IReadOnlyDictionary<string, CustomRecord> Records => _records;

    public static void Load()
    {
        try
        {
            Directory.CreateDirectory(IconsDirectory);
            Directory.CreateDirectory(BackupsDirectory);

            if (!File.Exists(StatePath))
            {
                _records = new Dictionary<string, CustomRecord>(StringComparer.OrdinalIgnoreCase);
                return;
            }

            var json = File.ReadAllText(StatePath);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, CustomRecord>>(json, JsonOptions);
            _records = loaded is null
                ? new Dictionary<string, CustomRecord>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, CustomRecord>(loaded, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            _records = new Dictionary<string, CustomRecord>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Root);
            var json = JsonSerializer.Serialize(_records, JsonOptions);
            var temp = StatePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Copy(temp, StatePath, true);
            File.Delete(temp);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }

    public static CustomRecord? TryGet(string id) =>
        _records.TryGetValue(id, out var record) ? record : null;

    public static void Upsert(CustomRecord record)
    {
        record.UpdatedAt = DateTimeOffset.Now;
        _records[record.Id] = record;
        Save();
    }

    public static void RemoveRecord(string id)
    {
        _records.Remove(id);
        Save();
    }

    /// <summary>数据目录搬移后，把记录里的绝对路径改写到新根目录。</summary>
    public static void Rebase(string oldRoot, string newRoot)
    {
        var changed = false;
        foreach (var record in _records.Values)
        {
            var icon = RebasePath(record.IconPath, oldRoot, newRoot, "icons");
            if (!string.Equals(icon, record.IconPath, StringComparison.OrdinalIgnoreCase))
            {
                record.IconPath = icon;
                changed = true;
            }

            var backup = RebasePath(record.BackupLnkPath, oldRoot, newRoot, "backups");
            if (!string.Equals(backup, record.BackupLnkPath, StringComparison.OrdinalIgnoreCase))
            {
                record.BackupLnkPath = backup;
                changed = true;
            }
        }

        if (changed)
        {
            Save();
        }
    }

    private static string? RebasePath(string? path, string oldRoot, string newRoot, string folder)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        var fileName = Path.GetFileName(path);
        var candidate = Path.Combine(newRoot, folder, fileName);
        if (File.Exists(candidate))
        {
            return candidate;
        }

        // 新目录里没有同名文件时保留原路径，避免把可用记录改成不存在的路径。
        return path;
    }

    /// <summary>所有代理快捷方式路径（扫描时需要排除，避免出现重复条目）。</summary>
    public static HashSet<string> ProxyPaths()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in _records.Values)
        {
            if (!string.IsNullOrEmpty(record.ProxyLnkPath))
            {
                set.Add(record.ProxyLnkPath);
            }
        }

        return set;
    }

    /// <summary>把扫描结果与历史记录对齐：恢复稳定的 Id 与自定义状态。</summary>
    public static void Reconcile(IEnumerable<Models.StartApp> apps)
    {
        var byPath = new Dictionary<string, CustomRecord>(StringComparer.OrdinalIgnoreCase);
        var byAumid = new Dictionary<string, CustomRecord>(StringComparer.OrdinalIgnoreCase);

        foreach (var record in _records.Values)
        {
            if (!string.IsNullOrEmpty(record.CurrentLnkPath))
            {
                byPath[record.CurrentLnkPath] = record;
            }

            if (!string.IsNullOrEmpty(record.Aumid))
            {
                byAumid[record.Aumid] = record;
            }
        }

        foreach (var app in apps)
        {
            CustomRecord? record = null;
            if (!string.IsNullOrEmpty(app.LnkPath))
            {
                byPath.TryGetValue(app.LnkPath, out record);
            }

            if (record is null && !string.IsNullOrEmpty(app.Aumid))
            {
                byAumid.TryGetValue(app.Aumid, out record);
            }

            if (record is null)
            {
                continue;
            }

            app.Id = record.Id;

            // 已改名的条目：文件名已被改写，扫描得到的原名是“新名字”。
            // 必须从记录里取回真正的原名，否则还原时会把新名字当成原名留在开始菜单里。
            if (!string.IsNullOrEmpty(record.OriginalName))
            {
                app.OriginalName = record.OriginalName;
            }

            app.Name = record.DisplayName ?? app.Name;
            app.CustomName = record.DisplayName;
            app.CustomIconPath = record.IconPath;
            app.State = app.Kind == Models.AppKind.Desktop
                ? Models.CustomState.Customized
                : Models.CustomState.Proxy;
            app.RebuildSearchIndex();
        }
    }

    public static string KeyFor(string id)
    {
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(id));
        return Convert.ToHexString(hash)[..12].ToLowerInvariant();
    }

    /// <summary>写入生成的多尺寸 ICO，返回绝对路径。</summary>
    public static string WriteIcon(string id, byte[] icoBytes)
    {
        Directory.CreateDirectory(IconsDirectory);
        var key = KeyFor(id);
        var target = Path.Combine(IconsDirectory, $"{key}_{DateTime.Now:yyyyMMddHHmmss}.ico");
        File.WriteAllBytes(target, icoBytes);

        // 清理该条目的旧图标，避免堆积。
        foreach (var stale in Directory.EnumerateFiles(IconsDirectory, $"{key}_*.ico"))
        {
            if (!string.Equals(stale, target, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    File.Delete(stale);
                }
                catch
                {
                    // 忽略占用中的旧文件。
                }
            }
        }

        return target;
    }

    public static string BackupShortcut(string id, string lnkPath)
    {
        Directory.CreateDirectory(BackupsDirectory);
        var target = Path.Combine(BackupsDirectory, $"{KeyFor(id)}.lnk");
        File.Copy(lnkPath, target, true);
        return target;
    }

    public static void PurgeEntryArtifacts(CustomRecord record)
    {
        foreach (var file in new[] { record.IconPath, record.BackupLnkPath })
        {
            if (!string.IsNullOrEmpty(file) && File.Exists(file))
            {
                try
                {
                    File.Delete(file);
                }
                catch
                {
                    // 忽略。
                }
            }
        }
    }
}
