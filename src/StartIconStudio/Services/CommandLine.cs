using System.Text;
using StartIconStudio.Models;

namespace StartIconStudio.Services;

/// <summary>
/// 命令行入口，便于批量处理与自动化：
///   StartIconStudio.exe --list
///   StartIconStudio.exe --apply --match &lt;.lnk 路径 | 名称&gt; [--name 新名称] [--icon 图片路径] [--scale 0.95] [--sizes 16,24,32,48,64,96,128,256]
///   StartIconStudio.exe --revert --match &lt;.lnk 路径 | 名称&gt;
///   StartIconStudio.exe --pack &lt;图标包目录 | .zip&gt; [--dry-run]
/// </summary>
internal static class CommandLine
{
    private static readonly string[] Commands = { "--list", "--apply", "--revert", "--pack", "--search-test" };

    public static bool TryHandle()
    {
        var argv = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (argv.Length == 0 || !Commands.Contains(argv[0].ToLowerInvariant()))
        {
            return false;
        }

        var command = argv[0].ToLowerInvariant();
        var options = Parse(argv.Skip(1));

        // 裸参数（不带 -- 头）会被 Parse 跳过，--pack 与 --search-test 习惯直接跟路径/关键词，这里补回来。
        if ((command == "--pack" || command == "--search-test") && !options.ContainsKey(command))
        {
            var positional = argv.Skip(1).FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
            if (!string.IsNullOrWhiteSpace(positional))
            {
                options[command] = positional;
            }
        }

        try
        {
            switch (command)
            {
                case "--list":
                    List(options);
                    break;
                case "--apply":
                    Apply(options);
                    break;
                case "--revert":
                    Revert(options);
                    break;
                case "--pack":
                    ApplyPack(options);
                    break;
                case "--search-test":
                    SearchTest(options);
                    break;
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            Emit("错误：" + ex.Message);
            Environment.ExitCode = 1;
        }

        return true;
    }

    /// <summary>调试命令：--search-test "关键词"，列出各源命中数与取图成功数，结果写到 search-test.txt。</summary>
    private static void SearchTest(Dictionary<string, string?> options)
    {
        var lines = new List<string>();
        void Log(string text)
        {
            lock (lines)
            {
                lines.Add(text);
            }

            Emit(text);
        }

        var query = options.GetValueOrDefault("--search-test") ?? "chrome";
        var okCount = 0;

        // 必须离开 UI 线程：WinUI 的同步上下文会让 GetResult() 死锁。
        Task.Run(async () =>
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            var icons = await IconSearchService.SearchAsync(query, null, 60, cts.Token);

            foreach (var group in icons.GroupBy(i => i.SourceId))
            {
                Log($"[源] {group.Key} = {group.Count()} 条");
            }

            Log($"合计 {icons.Count} 条，通知：{IconSearchService.LastNotice ?? "（无）"}");

            var fetched = await IconSearchService.FetchManyAsync(icons, 256, cts.Token);
            okCount = fetched.Count;
            Log($"取图成功 {fetched.Count}/{icons.Count}");
            foreach (var group in icons.GroupBy(i => i.SourceId))
            {
                Log($"[取图] {group.Key} = {group.Count(i => fetched.ContainsKey(i.FullName))}/{group.Count()}");
            }

            foreach (var icon in icons.Take(14))
            {
                Log($"  {icon.SourceId,-10} {icon.Label,-28} {icon.DownloadUrl}");
            }
        }).GetAwaiter().GetResult();

        try
        {
            File.WriteAllLines(Path.Combine(AppPaths.Bootstrap, "search-test.txt"), lines);
        }
        catch
        {
            // 写不下就算了，控制台还有输出。
        }

        Environment.Exit(okCount > 0 ? 0 : 2);
    }

    private static void List(Dictionary<string, string?> options)    {
        var apps = StartMenuScanner.Scan();
        var customized = apps.Count(a => a.IsCustomized);
        Emit($"共 {apps.Count} 项，其中已自定义 {customized} 项。");
        foreach (var app in apps)
        {
            var flag = app.IsCustomized ? "*" : " ";
            Emit($"{flag} {app.KindLabel}\t{app.Name}\t{app.Subtitle}");
        }

        Environment.ExitCode = 0;
    }

    private static void Apply(Dictionary<string, string?> options)
    {
        var app = Resolve(options);
        if (app is null)
        {
            return;
        }

        var sizes = ParseSizes(options.GetValueOrDefault("--sizes"));
        var scale = 1.0;
        if (double.TryParse(options.GetValueOrDefault("--scale"), out var parsedScale) &&
            parsedScale is > 0.2 and <= 1.0)
        {
            scale = parsedScale;
        }

        var result = CustomizeService.Apply(
            app,
            options.GetValueOrDefault("--name"),
            options.GetValueOrDefault("--icon"),
            sizes,
            scale);

        Emit(result.Success ? "成功：" + result.Message : "失败：" + result.Message);
        Environment.ExitCode = result.Success ? 0 : (result.NeedsElevation ? 3 : 1);
    }

    private static void Revert(Dictionary<string, string?> options)
    {
        var app = Resolve(options);
        if (app is null)
        {
            return;
        }

        var result = CustomizeService.Revert(app);
        Emit(result.Success ? "成功：" + result.Message : "失败：" + result.Message);
        Environment.ExitCode = result.Success ? 0 : (result.NeedsElevation ? 3 : 1);
    }

    /// <summary>按图标包批量替换；--dry-run 只列出匹配结果，不改任何文件。</summary>
    private static void ApplyPack(Dictionary<string, string?> options)
    {
        var path = options.GetValueOrDefault("--pack");
        if (string.IsNullOrWhiteSpace(path) || (!Directory.Exists(path) && !File.Exists(path)))
        {
            Emit("缺少 --pack 参数，或该图标包路径不存在。");
            Environment.ExitCode = 2;
            return;
        }

        var pack = IconPackService.Load(path, out var error);
        if (pack is null)
        {
            Emit("读取图标包失败：" + error);
            Environment.ExitCode = 1;
            return;
        }

        var apps = StartMenuScanner.Scan();
        var matches = IconPackService.Plan(pack, apps, out var unmatched);
        Emit($"图标包「{pack.Name}」：{pack.Entries.Count} 条规则，命中 {matches.Count} 个条目，{unmatched.Count} 张图没有命中。");

        foreach (var match in matches)
        {
            Emit($"  {match.App.Name}\t{match.FileCaption}\t{match.App.LnkPath}");
        }

        if (options.ContainsKey("--dry-run"))
        {
            Environment.ExitCode = 0;
            return;
        }

        var sizes = pack.Sizes is { Count: > 0 } ? pack.Sizes : AppSettings.Current.SelectedSizes;
        var succeeded = 0;
        var failed = 0;

        foreach (var match in matches)
        {
            var result = CustomizeService.Apply(match.App, null, match.ImagePath, sizes, pack.ContentScale);
            if (result.Success)
            {
                succeeded++;
            }
            else
            {
                failed++;
                Emit($"  失败：{match.App.Name} - {result.Message}");
            }
        }

        Emit($"已替换 {succeeded} 个，失败 {failed} 个。");
        Environment.ExitCode = failed == 0 ? 0 : 1;
    }

    /// <summary>按 .lnk 完整路径或名称定位条目；找不到时打印候选。</summary>
    private static StartApp? Resolve(Dictionary<string, string?> options)
    {
        var match = options.GetValueOrDefault("--match");
        if (string.IsNullOrWhiteSpace(match))
        {
            Emit("缺少 --match 参数。");
            Environment.ExitCode = 2;
            return null;
        }

        var apps = StartMenuScanner.Scan();
        var byPath = apps.FirstOrDefault(a =>
            string.Equals(a.LnkPath, match, StringComparison.OrdinalIgnoreCase));
        if (byPath is not null)
        {
            return byPath;
        }

        var byAumid = apps.FirstOrDefault(a =>
            !string.IsNullOrEmpty(a.Aumid) &&
            string.Equals(a.Aumid, match, StringComparison.OrdinalIgnoreCase));
        if (byAumid is not null)
        {
            return byAumid;
        }

        var byName = apps
            .Where(a => string.Equals(a.Name, match, StringComparison.CurrentCultureIgnoreCase))
            .ToList();
        if (byName.Count == 1)
        {
            return byName[0];
        }

        if (byName.Count > 1)
        {
            Emit($"名称「{match}」匹配到 {byName.Count} 项，请改用 .lnk 完整路径：");
            foreach (var item in byName)
            {
                Emit($"  {item.LnkPath ?? item.Aumid}");
            }
        }
        else
        {
            Emit($"未找到与「{match}」匹配的开始菜单条目。");
        }

        Environment.ExitCode = 2;
        return null;
    }

    private static List<int>? ParseSizes(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var sizes = new List<int>();
        foreach (var part in raw.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(part, out var size) && size is >= 8 and <= 1024)
            {
                sizes.Add(size);
            }
        }

        return sizes.Count > 0 ? sizes : null;
    }

    private static Dictionary<string, string?> Parse(IEnumerable<string> argv)
    {
        var options = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        string? pending = null;

        foreach (var token in argv)
        {
            if (token.StartsWith("--", StringComparison.Ordinal))
            {
                if (pending is not null)
                {
                    options[pending] = null;
                }

                pending = token;
            }
            else if (pending is not null)
            {
                options[pending] = token;
                pending = null;
            }
        }

        if (pending is not null)
        {
            options[pending] = null;
        }

        return options;
    }

    private static void Emit(string message)
    {
        // WinExe 在管道下仍可写入标准输出；显式使用 UTF-8，避免控制台代码页造成乱码。
        try
        {
            StdOut?.WriteLine(message);
        }
        catch
        {
            // 无控制台时忽略。
        }

        StartupDiagnostics.Log("[CLI] " + message);
    }

    private static readonly StreamWriter? StdOut = CreateStdOut();

    private static StreamWriter? CreateStdOut()
    {
        try
        {
            var stream = Console.OpenStandardOutput();
            return stream is null
                ? null
                : new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        }
        catch
        {
            return null;
        }
    }
}
