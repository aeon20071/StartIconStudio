using StartIconStudio.Models;

namespace StartIconStudio.Services;

/// <summary>扫描开始菜单里的桌面程序条目：当前用户 .lnk 与所有用户 .lnk。</summary>
public static class StartMenuScanner
{
    private static readonly string[] AuxiliaryKeywords =
    {
        "卸载", "uninstall", "readme", "自述", "帮助", "help", "许可", "license",
        "网站", "website", "在线文档", "用户手册", "manual", "更新", "updater",
        "documentation", "发行说明", "release notes",
    };

    public static List<StartApp> Scan()
    {
        var apps = new List<StartApp>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var userPrograms = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs");
        var commonPrograms = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs");

        var proxies = CustomizationStore.ProxyPaths();
        CollectShortcuts(userPrograms, false, apps, names, proxies);
        CollectShortcuts(commonPrograms, true, apps, names, proxies);

        // 说明：应用商店 / MSIX（AUMID）条目不在此列出。
        // 它们的图标与名称写在受签名保护的包清单里，只能在开始菜单里额外建一个带自定义外观的
        // 代理快捷方式，原条目删不掉，结果必然是两项同名。本工具选择不展示这类条目，
        // 从而保证“开始菜单里不会出现重复项”。
        CustomizationStore.Reconcile(apps);

        return apps
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static void CollectShortcuts(
        string root, bool allUsers, List<StartApp> apps, HashSet<string> names, HashSet<string> proxies)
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
            try
            {
                if (proxies.Contains(path))
                {
                    continue;
                }

                var stem = Path.GetFileNameWithoutExtension(path);
                if (string.IsNullOrWhiteSpace(stem))
                {
                    continue;
                }

                var info = ShortcutFile.Read(path);
                var folder = Path.GetRelativePath(root, Path.GetDirectoryName(path) ?? root);
                if (folder == ".")
                {
                    folder = string.Empty;
                }

                var app = new StartApp
                {
                    Id = "lnk:" + path.ToLowerInvariant(),
                    Kind = AppKind.Desktop,
                    LnkPath = path,
                    Name = stem,
                    OriginalName = stem,
                    Target = info?.TargetPath ?? string.Empty,
                    Arguments = info?.Arguments ?? string.Empty,
                    WorkingDirectory = info?.WorkingDirectory ?? string.Empty,
                    Folder = folder,
                    IsAllUsers = allUsers,
                };
                app.RebuildSearchIndex();
                apps.Add(app);
                names.Add(stem);
            }
            catch (Exception ex)
            {
                StartupDiagnostics.Write(ex);
            }
        }
    }

    public static bool IsAuxiliary(StartApp app, bool includeAuxiliary)
    {
        if (includeAuxiliary)
        {
            return false;
        }

        var name = app.OriginalName.ToLowerInvariant();
        return AuxiliaryKeywords.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>在后台线程为条目补全图标与开发者（并行提取，加速启动）。</summary>
    public static void LoadDetails(IReadOnlyList<StartApp> apps, int size = 64)
    {
        try
        {
            Parallel.ForEach(
                apps,
                new ParallelOptions { MaxDegreeOfParallelism = 10 },
                app =>
                {
                    app.IconPng = IconExtractor.ExtractPng(app.LnkPath ?? app.Target, size);
                    app.Publisher = PublisherResolver.Resolve(app.Target, app.Folder);
                    app.RebuildSearchIndex();
                });
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }
}
