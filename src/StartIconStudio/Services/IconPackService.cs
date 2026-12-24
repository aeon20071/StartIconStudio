using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using StartIconStudio.Models;

namespace StartIconStudio.Services;

/// <summary>pack.json 里的一条映射。</summary>
public sealed class IconPackEntry
{
    /// <summary>开始菜单显示名，支持 * 与 ? 通配。</summary>
    public string? Name { get; set; }

    /// <summary>目标程序：可写完整路径，也可只写 exe 文件名。</summary>
    public string? Target { get; set; }

    /// <summary>开始菜单中的子文件夹（可选，用于同名条目）。</summary>
    public string? Folder { get; set; }

    /// <summary>图标文件（相对图标包根目录）。</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>解析后的绝对路径，运行时填充。</summary>
    public string ImagePath { get; set; } = string.Empty;
}

public sealed class IconPackManifest
{
    public string? Name { get; set; }

    /// <summary>图标绘制安全区，0.8–1.0；不填按铺满处理。</summary>
    public double ContentScale { get; set; } = 1.0;

    /// <summary>输出尺寸，不填用设置页里选中的推荐尺寸。</summary>
    public List<int>? Sizes { get; set; }

    public List<IconPackEntry> Icons { get; set; } = new();
}

public sealed class IconPack
{
    public string Name { get; set; } = "未命名图标包";

    public string SourcePath { get; set; } = string.Empty;

    public string BaseDirectory { get; set; } = string.Empty;

    public double ContentScale { get; set; } = 1.0;

    public List<int>? Sizes { get; set; }

    public bool HasManifest { get; set; }

    public int ImageCount { get; set; }

    public List<IconPackEntry> Entries { get; } = new();
}

public sealed class IconPackMatch
{
    public StartApp App { get; init; } = null!;

    public string ImagePath { get; init; } = string.Empty;

    public string FileCaption { get; init; } = string.Empty;

    /// <summary>图标包里这张图的缩略图（PNG 字节），用于列表预览。</summary>
    public byte[]? PreviewPng { get; set; }

    public Microsoft.UI.Xaml.Media.ImageSource? PreviewSource { get; set; }
}

/// <summary>
/// 图标包：一个文件夹（或 .zip），里面是若干图片，加一个可选的 pack.json 映射表。
/// 没有 pack.json 时按“文件名 = 应用名 / exe 文件名”自动匹配，做包的人不用写配置。
/// </summary>
public static class IconPackService
{
    public const string ManifestFileName = "pack.json";

    public static IconPack? Load(string path, out string error)
    {
        error = string.Empty;
        try
        {
            var baseDirectory = path;
            if (File.Exists(path))
            {
                if (!Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    error = "只支持文件夹或 .zip 图标包。";
                    return null;
                }

                baseDirectory = ExtractZip(path);
            }

            if (!Directory.Exists(baseDirectory))
            {
                error = "图标包目录不存在。";
                return null;
            }

            var pack = new IconPack
            {
                SourcePath = path,
                BaseDirectory = baseDirectory,
                Name = new DirectoryInfo(baseDirectory).Name,
            };

            var manifestPath = Path.Combine(baseDirectory, ManifestFileName);
            IconPackManifest? manifest = null;
            if (File.Exists(manifestPath))
            {
                try
                {
                    manifest = JsonSerializer.Deserialize<IconPackManifest>(
                        File.ReadAllText(manifestPath),
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                }
                catch (Exception ex)
                {
                    StartupDiagnostics.Write(ex);
                    error = "pack.json 解析失败：" + ex.Message;
                    return null;
                }
            }

            var images = Directory
                .EnumerateFiles(baseDirectory, "*", SearchOption.AllDirectories)
                .Where(f => ImagePipeline.SupportedExtensions.Contains(
                    Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .ToList();

            pack.ImageCount = images.Count;
            if (images.Count == 0)
            {
                error = "图标包里没有找到图片（支持 png / ico / svg / jpg / bmp / gif / webp）。";
                return null;
            }

            if (manifest is not null)
            {
                pack.HasManifest = true;
                if (!string.IsNullOrWhiteSpace(manifest.Name))
                {
                    pack.Name = manifest.Name.Trim();
                }

                pack.ContentScale = manifest.ContentScale is > 0.5 and <= 1.0 ? manifest.ContentScale : 1.0;
                pack.Sizes = manifest.Sizes?.Where(s => s is >= 8 and <= 256).Distinct().OrderBy(s => s).ToList();

                foreach (var entry in manifest.Icons)
                {
                    if (string.IsNullOrWhiteSpace(entry.File))
                    {
                        continue;
                    }

                    var imagePath = Path.GetFullPath(Path.Combine(baseDirectory, entry.File.Replace('/', '\\')));
                    if (!File.Exists(imagePath))
                    {
                        StartupDiagnostics.Log($"[PACK] 缺少文件：{entry.File}");
                        continue;
                    }

                    entry.ImagePath = imagePath;
                    pack.Entries.Add(entry);
                }

                if (pack.Entries.Count == 0)
                {
                    error = "pack.json 里没有可用的图标项（检查 file 是否指向包内图片）。";
                    return null;
                }
            }
            else
            {
                // 无清单：文件名即匹配关键字。
                foreach (var image in images)
                {
                    pack.Entries.Add(new IconPackEntry
                    {
                        Name = Path.GetFileNameWithoutExtension(image),
                        File = Path.GetRelativePath(baseDirectory, image),
                        ImagePath = image,
                    });
                }
            }

            return pack;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            error = ex.Message;
            return null;
        }
    }

    private static string ExtractZip(string zipPath)
    {
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(zipPath + File.GetLastWriteTimeUtc(zipPath).Ticks)))
            [..12].ToLowerInvariant();
        var target = Path.Combine(AppPaths.Bootstrap, "packcache", key);

        try
        {
            if (Directory.Exists(target))
            {
                Directory.Delete(target, true);
            }
        }
        catch
        {
            // 删不掉就换个目录名继续。
            target += "-" + Guid.NewGuid().ToString("N")[..6];
        }

        Directory.CreateDirectory(target);
        ZipFile.ExtractToDirectory(zipPath, target, true);
        return target;
    }

    /// <summary>把图标包映射到实际条目：一个应用只取第一条命中的规则。</summary>
    public static List<IconPackMatch> Plan(
        IconPack pack,
        IReadOnlyList<StartApp> apps,
        out List<string> unmatchedImages)
    {
        var matches = new List<IconPackMatch>();
        var usedApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedImages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in pack.Entries)
        {
            var found = new List<StartApp>();
            foreach (var app in apps)
            {
                if (usedApps.Contains(app.Id))
                {
                    continue;
                }

                if (Matches(entry, app))
                {
                    found.Add(app);
                }
            }

            if (found.Count == 0)
            {
                continue;
            }

            foreach (var app in found)
            {
                usedApps.Add(app.Id);
                matches.Add(new IconPackMatch
                {
                    App = app,
                    ImagePath = entry.ImagePath,
                    FileCaption = Path.GetFileName(entry.ImagePath),
                });
            }

            usedImages.Add(entry.ImagePath);
        }

        unmatchedImages = pack.Entries
            .Select(e => e.ImagePath)
            .Where(p => !usedImages.Contains(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return matches;
    }

    private static bool Matches(IconPackEntry entry, StartApp app)
    {
        var hasName = !string.IsNullOrWhiteSpace(entry.Name);
        var hasTarget = !string.IsNullOrWhiteSpace(entry.Target);
        var hasFolder = !string.IsNullOrWhiteSpace(entry.Folder);

        if (!hasName && !hasTarget)
        {
            return false;
        }

        if (hasFolder && !Contains(app.Folder, entry.Folder!))
        {
            return false;
        }

        if (hasName)
        {
            var name = entry.Name!.Trim();
            if (!WildcardMatch(app.Name, name) && !WildcardMatch(app.OriginalName, name))
            {
                return false;
            }
        }

        if (hasTarget && !TargetMatches(entry.Target!.Trim(), app))
        {
            return false;
        }

        return true;
    }

    private static bool TargetMatches(string pattern, StartApp app)
    {
        var target = app.Target;
        if (string.IsNullOrWhiteSpace(target))
        {
            return false;
        }

        var normalized = pattern.Replace('/', '\\');
        if (normalized.Contains('\\'))
        {
            if (WildcardMatch(target, normalized))
            {
                return true;
            }

            try
            {
                return string.Equals(
                    Path.GetFullPath(target),
                    Path.GetFullPath(normalized),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        var fileName = Path.GetFileName(target);
        var stem = Path.GetFileNameWithoutExtension(target);
        return WildcardMatch(fileName, normalized) ||
               WildcardMatch(stem, normalized) ||
               WildcardMatch(fileName, normalized + ".exe");
    }

    private static bool Contains(string value, string part) =>
        value.Contains(part, StringComparison.OrdinalIgnoreCase);

    private static bool WildcardMatch(string input, string pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return false;
        }

        if (pattern.IndexOfAny(new[] { '*', '?' }) < 0)
        {
            return string.Equals(input, pattern, StringComparison.OrdinalIgnoreCase);
        }

        var regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
        return Regex.IsMatch(input, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>给匹配结果生成缩略图（后台线程调用）。</summary>
    public static void RenderPreviews(IEnumerable<IconPackMatch> matches, int size = 40)
    {
        foreach (var match in matches)
        {
            try
            {
                var master = ImagePipeline.LoadMaster(match.ImagePath, out _);
                if (master is null)
                {
                    continue;
                }

                match.PreviewPng = ImagePipeline.EncodePng(ImagePipeline.RenderSquare(master, size));
            }
            catch (Exception ex)
            {
                StartupDiagnostics.Write(ex);
            }
        }
    }
}
