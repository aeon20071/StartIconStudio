using System.Text.Json;
using StartIconStudio.Models;

namespace StartIconStudio.Services;

/// <summary>
/// 在线图标搜索。
/// 数据源用 Iconify 的公开接口（免注册、无 key），它聚合了 Simple Icons、Logos、Devicon、
/// Skill Icons、Fluent、Tabler 等 200 多个开源图标集：查品牌标志和查通用符号都能命中，
/// 返回 SVG，正好能直接喂给现有的 ImagePipeline（支持 SVG 光栅化）生成多尺寸 ICO。
/// igoutu.cn / macosicons.com 这类站点没有开放接口（会 403），用“在网站中搜索”按钮把关键词带过去，
/// 再用“粘贴图标链接”把看中的图拉回来。
/// </summary>
public static class IconSearchService
{
    private const string ApiRoot = "https://api.iconify.design";

    /// <summary>排序偏好：品牌彩色标志优先，其次是常见 UI 图标集。</summary>
    private static readonly string[] PreferredPrefixes =
    {
        "logos", "devicon", "skill-icons", "simple-icons", "cib",
        "fluent-emoji-flat", "flat-color-icons", "noto",
        "fluent", "ph", "tabler", "mdi", "material-symbols", "ri", "solar",
    };

    public static string CacheDirectory
    {
        get
        {
            var dir = Path.Combine(AppPaths.CacheDirectory, "online");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>只有一个域名主体、没有页面路径时用它做搜索词：chrome.exe → chrome。</summary>
    public static IReadOnlyList<string> BuildQueries(StartApp app)
    {
        var list = new List<string>();

        void Add(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            var text = value.Trim();
            if (text.Length is < 2 or > 40)
            {
                return;
            }

            if (!list.Contains(text, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(text);
            }
        }

        try
        {
            if (!string.IsNullOrEmpty(app.Target))
            {
                Add(Path.GetFileNameWithoutExtension(app.Target));
            }
        }
        catch
        {
            // 目标路径可能带非法字符，忽略即可。
        }

        Add(app.PublisherLabel);
        Add(app.Name);

        return list.Take(4).ToList();
    }

    /// <summary>按关键词搜索，返回按“品牌优先 + 名称贴合度”排好序的结果。</summary>
    public static async Task<List<OnlineIcon>> SearchAsync(string query, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return new List<OnlineIcon>();
        }

        var url = $"{ApiRoot}/search?query={Uri.EscapeDataString(query.Trim())}&limit=64";
        var json = await NetClient.Instance.GetStringAsync(url, token);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        // collections 里带 palette 标记：true = 彩色图标，false = 单色（可换色）。
        var palettes = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (root.TryGetProperty("collections", out var collections) &&
            collections.ValueKind == JsonValueKind.Object)
        {
            foreach (var collection in collections.EnumerateObject())
            {
                var isPalette = collection.Value.TryGetProperty("palette", out var palette) &&
                    palette.ValueKind == JsonValueKind.True;
                palettes[collection.Name] = isPalette;

                if (collection.Value.TryGetProperty("name", out var name) &&
                    name.ValueKind == JsonValueKind.String)
                {
                    names[collection.Name] = name.GetString() ?? collection.Name;
                }
            }
        }

        if (!root.TryGetProperty("icons", out var icons) || icons.ValueKind != JsonValueKind.Array)
        {
            return new List<OnlineIcon>();
        }

        var keyword = query.Trim().ToLowerInvariant();
        var results = new List<(OnlineIcon Icon, int Score)>();

        foreach (var entry in icons.EnumerateArray())
        {
            var full = entry.GetString();
            if (string.IsNullOrEmpty(full))
            {
                continue;
            }

            var split = full.IndexOf(':');
            if (split <= 0 || split == full.Length - 1)
            {
                continue;
            }

            var prefix = full[..split];
            var name = full[(split + 1)..];

            var rank = Array.FindIndex(
                PreferredPrefixes,
                p => string.Equals(p, prefix, StringComparison.OrdinalIgnoreCase));
            if (rank < 0)
            {
                rank = PreferredPrefixes.Length + 10;
            }

            var lowered = name.ToLowerInvariant();
            var match = lowered == keyword ? 0 : lowered.StartsWith(keyword, StringComparison.Ordinal) ? 1 : 2;

            results.Add((new OnlineIcon
            {
                Prefix = prefix,
                Name = name,
                Collection = names.TryGetValue(prefix, out var display) ? display : prefix,
                License = ReadLicense(collections, prefix),
                IsColor = palettes.TryGetValue(prefix, out var isColor) && isColor,
            }, (rank * 10) + match));
        }

        return results
            .OrderBy(r => r.Score)
            .ThenBy(r => r.Icon.Name.Length)
            .Select(r => r.Icon)
            // 同名图标（mdi / ri / tabler / simple-icons 里的同一个 logo）只留排序最靠前的那个，
            // 不然一屏全是“看起来一样”的白圈，挑不出东西。
            .DistinctBy(i => i.Name.ToLowerInvariant())
            .DistinctBy(i => i.FullName)
            .ToList();
    }

    /// <summary>下拉到的 SVG 文本缓存：先批量取，缩略图和最终应用都复用，避免逐张请求被限流（429）。</summary>
    private static readonly Dictionary<string, string> SvgCache = new(StringComparer.OrdinalIgnoreCase);

    public static string? GetCachedSvg(OnlineIcon icon) =>
        SvgCache.TryGetValue(icon.FullName, out var svg) ? svg : null;

    /// <summary>
    /// 批量取图标：/prefix.json?icons=a,b,c 一次返回整个集合里这些图标的 body，
    /// 一个 prefix 只发一个请求（64 个结果通常十几个请求），比逐个取 .svg 稳得多。
    /// </summary>
    public static async Task<Dictionary<string, string>> FetchBatchAsync(
        IReadOnlyList<OnlineIcon> icons,
        CancellationToken token)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var icon in icons)
        {
            if (SvgCache.TryGetValue(icon.FullName, out var cached))
            {
                result[icon.FullName] = cached;
            }
        }

        var pending = icons
            .Where(i => !result.ContainsKey(i.FullName))
            .GroupBy(i => i.Prefix, StringComparer.OrdinalIgnoreCase);

        foreach (var group in pending)
        {
            token.ThrowIfCancellationRequested();

            var names = string.Join(",", group.Select(i => i.Name).Distinct(StringComparer.OrdinalIgnoreCase));
            var url = $"{ApiRoot}/{Uri.EscapeDataString(group.Key)}.json?icons={Uri.EscapeDataString(names)}";

            try
            {
                var json = await NetClient.Instance.GetStringAsync(url, token);
                using var document = JsonDocument.Parse(json);
                var root = document.RootElement;

                var baseWidth = ReadNumber(root, "width", 24);
                var baseHeight = ReadNumber(root, "height", 24);

                if (!root.TryGetProperty("icons", out var iconsNode) ||
                    iconsNode.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                foreach (var entry in iconsNode.EnumerateObject())
                {
                    if (entry.Value.ValueKind != JsonValueKind.Object ||
                        !entry.Value.TryGetProperty("body", out var body) ||
                        body.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    var markup = body.GetString();
                    if (string.IsNullOrWhiteSpace(markup))
                    {
                        continue;
                    }

                    var width = ReadNumber(entry.Value, "width", baseWidth);
                    var height = ReadNumber(entry.Value, "height", baseHeight);
                    var left = ReadNumber(entry.Value, "left", 0);
                    var top = ReadNumber(entry.Value, "top", 0);

                    var svg =
                        $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width}\" height=\"{height}\" " +
                        $"viewBox=\"{left} {top} {width} {height}\">{markup}</svg>";

                    SvgCache[group.Key + ":" + entry.Name] = svg;
                    result[group.Key + ":" + entry.Name] = svg;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // 某个集合取不到不影响其它集合，缩略图会显示占位。
                StartupDiagnostics.Write(ex);
            }
        }

        return result;
    }

    /// <summary>拿到一个图标的 SVG 文本（优先用批量缓存）。</summary>
    public static async Task<string> GetSvgTextAsync(OnlineIcon icon, CancellationToken token)
    {
        if (SvgCache.TryGetValue(icon.FullName, out var cached))
        {
            return cached;
        }

        var batch = await FetchBatchAsync(new[] { icon }, token);
        if (batch.TryGetValue(icon.FullName, out var svg))
        {
            return svg;
        }

        throw new InvalidOperationException($"这个图标集合里没有「{icon.FullName}」。");
    }

    /// <summary>
    /// 给 SVG 上色：单色图标（Simple Icons / Tabler 之类）用 currentColor 或干脆不写 fill，
    /// 所以既替换 currentColor，也在根节点补 fill/color，浅色和深色主题下都能看清。
    /// </summary>
    public static string ApplyColor(string svg, string? colorHex)
    {
        if (string.IsNullOrWhiteSpace(colorHex))
        {
            return svg;
        }

        var hex = "#" + colorHex.TrimStart('#');
        var result = svg.Replace("currentColor", hex, StringComparison.Ordinal);

        if (result.StartsWith("<svg", StringComparison.Ordinal))
        {
            result = result.Insert(4, $" fill=\"{hex}\" color=\"{hex}\"");
        }

        return result;
    }

    /// <summary>把选中的图标落盘到缓存目录，返回可以直接交给 ImagePipeline 的本地路径。</summary>
    public static async Task<string> SaveAsync(
        OnlineIcon icon,
        string? colorHex,
        CancellationToken token)
    {
        var svg = await GetSvgTextAsync(icon, token);

        // 彩色图标保持原配色；选了颜色才给单色图标上色。
        if (!icon.IsColor)
        {
            svg = ApplyColor(svg, colorHex);
        }

        var suffix = string.IsNullOrEmpty(colorHex) || icon.IsColor
            ? string.Empty
            : "_" + colorHex.TrimStart('#');
        var safe = icon.FullName.Replace(':', '_').Replace('/', '_');
        var path = Path.Combine(CacheDirectory, safe + suffix + ".svg");
        await File.WriteAllTextAsync(path, svg, token);
        return path;
    }

    /// <summary>直接下载一个图片链接（用于从 igoutu.cn / macosicons 复制来的图片地址）。</summary>
    public static async Task<string> DownloadUrlAsync(string url, CancellationToken token)
    {
        var trimmed = url.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("请填写 http(s) 开头的图片链接。");
        }

        using var response = await NetClient.Instance.GetAsync(uri, token);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(token);
        if (bytes.Length == 0)
        {
            throw new InvalidOperationException("链接里没有取到图片。");
        }

        var mediaType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
        var extension = ResolveExtension(mediaType, uri);

        var hash = Convert.ToHexString(
            System.Security.Cryptography.SHA1.HashData(
                System.Text.Encoding.UTF8.GetBytes(trimmed)))[..10].ToLowerInvariant();
        var path = Path.Combine(CacheDirectory, $"url_{hash}{extension}");
        await File.WriteAllBytesAsync(path, bytes, token);
        return path;
    }

    /// <summary>在 igoutu.cn（Icons8 中文站）里按关键词搜索。</summary>
    public static Uri Icons8SearchUri(string query) =>
        new($"https://igoutu.cn/icons/all?q={Uri.EscapeDataString(query)}");

    /// <summary>在 macosicons 里按关键词搜索。</summary>
    public static Uri MacOsIconsSearchUri(string query) =>
        new($"https://macosicons.com/#/?q={Uri.EscapeDataString(query)}");

    private static string ReadLicense(JsonElement collections, string prefix)
    {
        if (collections.ValueKind != JsonValueKind.Object ||
            !collections.TryGetProperty(prefix, out var collection) ||
            !collection.TryGetProperty("license", out var license))
        {
            return "开源";
        }

        if (license.TryGetProperty("spdx", out var spdx) && spdx.ValueKind == JsonValueKind.String)
        {
            return spdx.GetString() ?? "开源";
        }

        if (license.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String)
        {
            return title.GetString() ?? "开源";
        }

        return "开源";
    }

    private static double ReadNumber(JsonElement node, string name, double fallback)
    {
        if (!node.TryGetProperty(name, out var value))
        {
            return fallback;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => Math.Round(value.GetDouble(), 3),
            JsonValueKind.String when double.TryParse(
                value.GetString(),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out var parsed) => Math.Round(parsed, 3),
            _ => fallback,
        };
    }

    private static string ResolveExtension(string mediaType, Uri uri)
    {
        var known = mediaType.ToLowerInvariant() switch
        {
            "image/svg+xml" => ".svg",
            "image/png" => ".png",
            "image/jpeg" => ".jpg",
            "image/webp" => ".webp",
            "image/bmp" => ".bmp",
            "image/gif" => ".gif",
            "image/x-icon" or "image/vnd.microsoft.icon" => ".ico",
            _ => string.Empty,
        };

        if (known.Length > 0)
        {
            return known;
        }

        var fromPath = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        return ImagePipeline.SupportedExtensions.Contains(fromPath) ? fromPath : ".png";
    }
}
