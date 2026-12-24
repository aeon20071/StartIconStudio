using StartIconStudio.Models;

namespace StartIconStudio.Services;

public sealed class CleanupReport
{
    /// <summary>可以删掉的重复快捷方式（每组已剔除保留项）。</summary>
    public List<CleanupItem> Duplicates { get; } = new();

    /// <summary>可以删掉的卸载程序快捷方式。</summary>
    public List<CleanupItem> Uninstallers { get; } = new();

    public int DuplicateGroups { get; set; }

    /// <summary>因为正在被“替换图标”功能使用而跳过的条目数（删掉会破坏还原）。</summary>
    public int ProtectedCount { get; set; }

    public IEnumerable<CleanupItem> All =>
        Duplicates.Concat(Uninstallers);

    public int AutoDeletableCount => Duplicates.Count + Uninstallers.Count;
}

/// <summary>
/// 整理：找出“同一个程序的多份快捷方式”和“卸载程序自己的快捷方式”。
/// 只读磁盘信息，不做任何删除；删除走 ShellRecycle（回收站）。
/// </summary>
public static class CleanupService
{
    private static readonly string[] UninstallKeywords =
    {
        "卸载", "uninstall", "unins", "unwise", "remove program", "添加或删除程序",
    };

    /// <summary>文档类目标（帮助、更新说明）即使重复也不删：删了用户可能真找不到。</summary>
    private static readonly string[] DocumentExtensions =
    {
        ".txt", ".chm", ".chw", ".pdf", ".htm", ".html", ".url", ".rtf", ".hlp",
        ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".md",
    };

    private sealed class Entry
    {
        public string Path = string.Empty;
        public string Name = string.Empty;
        public string Folder = string.Empty;
        public string Target = string.Empty;
        public string Arguments = string.Empty;
        public bool IsAllUsers;

        public string GroupKey =>
            $"{Environment.ExpandEnvironmentVariables(Target).ToLowerInvariant()}|{Arguments.ToLowerInvariant()}";
    }

    public static CleanupReport Scan()
    {
        var report = new CleanupReport();
        var protectedPaths = ProtectedPaths();
        var entries = new List<Entry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var userRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs");
        var machineRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs");

        Collect(userRoot, false, entries, seen);
        Collect(machineRoot, true, entries, seen);

        // 1) 重复：同一目标程序（含参数）出现多份 → 保留路径最短的一份，其余列出。
        var groups = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Target))
            .Where(e => !IsDocumentTarget(e.Target))
            .GroupBy(e => e.GroupKey, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .ToList();

        foreach (var group in groups)
        {
            var ordered = group
                .OrderBy(e => e.Path.Length)
                .ThenBy(e => e.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (ordered.Any(e => protectedPaths.Contains(e.Path)))
            {
                report.ProtectedCount += ordered.Count;
                continue;
            }

            report.DuplicateGroups++;
            var keep = ordered[0];
            foreach (var extra in ordered.Skip(1))
            {
                report.Duplicates.Add(new CleanupItem
                {
                    LnkPath = extra.Path,
                    Name = extra.Name,
                    Target = extra.Target,
                    Folder = extra.Folder,
                    IsAllUsers = extra.IsAllUsers,
                    Reason = CleanupReason.Duplicate,
                    KeepNote = $"保留同名目标：{keep.Path}",
                });
            }
        }

        // 2) 卸载入口：名字或目标程序本身是卸载程序。
        var dupePaths = new HashSet<string>(report.Duplicates.Select(d => d.LnkPath), StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (dupePaths.Contains(entry.Path))
            {
                continue;
            }

            if (!LooksLikeUninstaller(entry))
            {
                continue;
            }

            if (protectedPaths.Contains(entry.Path))
            {
                report.ProtectedCount++;
                continue;
            }

            report.Uninstallers.Add(new CleanupItem
            {
                LnkPath = entry.Path,
                Name = entry.Name,
                Target = entry.Target,
                Folder = entry.Folder,
                IsAllUsers = entry.IsAllUsers,
                Reason = CleanupReason.Uninstaller,
            });
        }

        report.Duplicates.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        report.Uninstallers.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return report;
    }

    private static void Collect(string root, bool allUsers, List<Entry> entries, HashSet<string> seen)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return;
        }

        foreach (var path in files)
        {
            if (!seen.Add(path))
            {
                continue;
            }

            try
            {
                var info = ShortcutFile.Read(path);
                var folder = Path.GetRelativePath(root, Path.GetDirectoryName(path) ?? root);
                entries.Add(new Entry
                {
                    Path = path,
                    Name = Path.GetFileNameWithoutExtension(path),
                    Folder = folder == "." ? string.Empty : folder,
                    Target = info?.TargetPath ?? string.Empty,
                    Arguments = info?.Arguments ?? string.Empty,
                    IsAllUsers = allUsers,
                });
            }
            catch (Exception ex)
            {
                StartupDiagnostics.Write(ex);
            }
        }
    }

    private static bool IsDocumentTarget(string target)
    {
        try
        {
            var ext = Path.GetExtension(Environment.ExpandEnvironmentVariables(target));
            return DocumentExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool LooksLikeUninstaller(Entry entry)    {
        var name = entry.Name.ToLowerInvariant();
        var targetFile = string.Empty;
        try
        {
            targetFile = Path.GetFileNameWithoutExtension(entry.Target).ToLowerInvariant();
        }
        catch
        {
            // 目标路径异常时只用名字判断。
        }

        return UninstallKeywords.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase)) ||
               (targetFile.Length > 0 && UninstallKeywords.Any(k => targetFile.Contains(k, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>正在被自定义记录引用的 .lnk：删掉会让“还原”失效，因此一律跳过。</summary>
    private static HashSet<string> ProtectedPaths()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in CustomizationStore.Records.Values)
        {
            foreach (var path in new[] { record.CurrentLnkPath, record.OriginalLnkPath })
            {
                if (!string.IsNullOrWhiteSpace(path))
                {
                    set.Add(path);
                }
            }
        }

        return set;
    }

    /// <summary>后台并行取图标（32 px 足够），UI 线程再把字节转成位图。</summary>
    public static void LoadIcons(IEnumerable<CleanupItem> items, int size = 32)
    {
        var list = items.ToList();
        try
        {
            Parallel.ForEach(
                list,
                new ParallelOptions { MaxDegreeOfParallelism = 8 },
                item => item.IconPng = IconExtractor.ExtractPng(item.LnkPath, size));
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }
}
