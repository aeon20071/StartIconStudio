using System.Net.Http;
using StartIconStudio.Models;
using StartIconStudio.Services.IconSources;

namespace StartIconStudio.Services;

/// <summary>
/// 在线图标搜索的总调度：把几个源的结果合并、按相关度交错排列，
/// 再统一取原图（SVG 光栅化 / 位图直接解码），最后落盘交给 ImagePipeline。
/// </summary>
public static class IconSearchService
{
    /// <summary>“全部”在下拉框里的占位 id。</summary>
    public const string AllSourcesId = "";

    /// <summary>macOSicons 需要 API Key，是可选源（没配 Key 就不出现在下拉框里）。</summary>
    public const string MacOsIconsId = "macosicons";

    private static readonly IconifySource Iconify = new();

    private static readonly MacOsIconsSource MacOsIcons = new();

    private static readonly IconSource Dashboard = new RepoIconSource(
        "dashboard",
        "Dashboard Icons",
        "4000+ 应用与服务图标 · SVG",
        "homarr-labs/dashboard-icons",
        "main",
        "svg",
        "https://cdn.jsdelivr.net/gh/homarr-labs/dashboard-icons@main/svg");

    private static readonly IconSource SelfHosted = new RepoIconSource(
        "selfhst",
        "selfh.st 图标库",
        "7700+ 应用图标 · SVG",
        "selfhst/icons",
        "main",
        "svg",
        "https://cdn.jsdelivr.net/gh/selfhst/icons@main/svg");

    private static readonly IconSource AppStore = new AppStoreIconSource();

    private static IconSource[]? _sources;

    /// <summary>下拉框里的源列表（设置里改了 macOSicons 的 Key 之后要调用 RefreshSources）。</summary>
    public static IReadOnlyList<IconSource> Sources => _sources ??= BuildSources();

    /// <summary>上一个源在这次搜索前后想告诉用户的事（未配置 Key / 额度用完等）。</summary>
    public static string? LastNotice { get; private set; }

    public static void RefreshSources() => _sources = null;

    /// <summary>
    /// 顺序有讲究：真实应用 logo 排在前面，Iconify 那种一套里十几个单色变体的放最后，
    /// “全部来源”下第一屏才像应用图标。
    /// </summary>
    private static IconSource[] BuildSources()
    {
        var list = new List<IconSource> { Dashboard, SelfHosted, AppStore };

        if (MacOsIconsSource.IsConfigured)
        {
            list.Add(MacOsIcons);
        }

        list.Add(Iconify);

        return list.ToArray();
    }

    public static string CacheDirectory
    {
        get
        {
            var dir = Path.Combine(AppPaths.CacheDirectory, "online");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>搜索结果缓存（key 为 图标 FullName + 尺寸），同一批图不重复下载。</summary>
    private static readonly Dictionary<string, byte[]> ContentCache = new(StringComparer.OrdinalIgnoreCase);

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

    /// <summary>
    /// 搜索。sourceId 为空表示“全部”：各源并行搜，再按名次交错合并，
    /// 这样每个源都有机会出现在第一屏，而不是被一个大源全部占满。
    /// </summary>
    public static async Task<List<OnlineIcon>> SearchAsync(
        string query,
        string? sourceId,
        int limit,
        CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return new List<OnlineIcon>();
        }

        var all = Sources;
        var selected = string.IsNullOrEmpty(sourceId)
            ? all.ToArray()
            : all.Where(s => string.Equals(s.Id, sourceId, StringComparison.OrdinalIgnoreCase)).ToArray();

        LastNotice = null;

        var tasks = selected.Select(async source =>
        {
            try
            {
                return await source.SearchAsync(query, token);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                StartupDiagnostics.Write(ex);
                return new List<OnlineIcon>();
            }
        }).ToArray();

        var sets = await Task.WhenAll(tasks);
        if (token.IsCancellationRequested)
        {
            return new List<OnlineIcon>();
        }

        LastNotice = selected.Any(s => s is MacOsIconsSource) ? MacOsIcons.Notice : null;

        if (sets.Length == 1)
        {
            return sets[0].Take(limit).ToList();
        }

        // 每个源最多贡献 18 条：不然 Iconify 一个源就能把 60 条占满。
        var perSource = sets.Select(s => s.Take(18).ToList()).ToArray();

        var merged = new List<OnlineIcon>(limit);
        var maxCount = perSource.Max(s => s.Count);
        for (var index = 0; index < maxCount && merged.Count < limit; index++)
        {
            foreach (var set in perSource)
            {
                if (index < set.Count)
                {
                    merged.Add(set[index]);
                    if (merged.Count >= limit)
                    {
                        break;
                    }
                }
            }
        }

        // 同名条目只保留一条（Dashboard / selfh.st / App Store 里是同一个软件）。
        // 取舍顺序：App Store 的真实应用大图 > Dashboard > selfh.st > Iconify。
        var winners = new Dictionary<string, OnlineIcon>(StringComparer.Ordinal);
        foreach (var icon in merged)
        {
            var key = NormalizeLabel(icon.Title ?? icon.Name);
            if (!winners.TryGetValue(key, out var current) ||
                SourcePriority(icon) < SourcePriority(current))
            {
                winners[key] = icon;
            }
        }

        return merged
            .Where(icon => ReferenceEquals(winners[NormalizeLabel(icon.Title ?? icon.Name)], icon))
            .ToList();
    }

    private static int SourcePriority(OnlineIcon icon) => icon.SourceId switch
    {
        "appstore" => 0,
        "macosicons" => 1,
        "dashboard" => 2,
        "selfhst" => 3,
        _ => 4,
    };

    /// <summary>chrome-fill / Chrome Fill / Chrome_Fill 视为同一个名字。</summary>
    private static string NormalizeLabel(string value)
    {
        var buffer = new System.Text.StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsLetterOrDigit(ch))
            {
                buffer.Append(char.ToLowerInvariant(ch));
            }
        }

        return buffer.ToString();
    }

    public static IconSource? SourceFor(OnlineIcon icon) =>
        Sources.FirstOrDefault(s => string.Equals(s.Id, icon.SourceId, StringComparison.OrdinalIgnoreCase));

    /// <summary>批量取原图，返回 FullName → 字节（SVG 文本或位图文件）。</summary>
    public static async Task<Dictionary<string, byte[]>> FetchManyAsync(
        IReadOnlyList<OnlineIcon> icons,
        int size,
        CancellationToken token)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        foreach (var icon in icons)
        {
            if (ContentCache.TryGetValue(CacheKey(icon, size), out var cached))
            {
                result[icon.FullName] = cached;
            }
        }

        var pending = icons.Where(i => !result.ContainsKey(i.FullName)).ToList();
        if (pending.Count == 0)
        {
            return result;
        }

        // Iconify 用批量接口，一个集合一个请求；其余源并发逐个取（都是 CDN，压力不大）。
        var iconifyBatch = pending.Where(i => i.SourceId == Iconify.Id).ToList();
        var others = pending.Where(i => i.SourceId != Iconify.Id).ToList();

        if (iconifyBatch.Count > 0)
        {
            var texts = await Iconify.FetchManyAsync(iconifyBatch, token);
            foreach (var icon in iconifyBatch)
            {
                if (texts.TryGetValue(icon.Prefix + ":" + icon.Name, out var svg))
                {
                    var bytes = System.Text.Encoding.UTF8.GetBytes(svg);
                    ContentCache[CacheKey(icon, size)] = bytes;
                    result[icon.FullName] = bytes;
                }
            }
        }

        if (others.Count > 0)
        {
            using var gate = new SemaphoreSlim(8, 8);
            var tasks = others.Select(async icon =>
            {
                await gate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    var bytes = await FetchOneAsync(icon, size, token).ConfigureAwait(false);
                    lock (result)
                    {
                        ContentCache[CacheKey(icon, size)] = bytes;
                        result[icon.FullName] = bytes;
                    }
                }
                catch (OperationCanceledException)
                {
                    // 交给上层处理取消。
                }
                catch (Exception ex)
                {
                    StartupDiagnostics.Write(ex);
                }
                finally
                {
                    gate.Release();
                }
            });

            await Task.WhenAll(tasks);
        }

        return result;
    }

    private static async Task<byte[]> FetchOneAsync(OnlineIcon icon, int size, CancellationToken token)
    {
        var source = SourceFor(icon) ?? throw new InvalidOperationException("未知的图标源。");
        return await source.FetchAsync(icon, size, token);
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
        var bytes = await FetchOneAsync(icon, 1024, token);

        var suffix = string.Empty;
        var extension = "." + (string.IsNullOrEmpty(icon.Format) ? "png" : icon.Format);

        if (extension == ".svg")
        {
            var svg = System.Text.Encoding.UTF8.GetString(bytes);

            // 彩色图标保持原配色；选了颜色才给单色图标上色。
            if (!icon.IsColor)
            {
                var colored = ApplyColor(svg, colorHex);
                if (!string.IsNullOrEmpty(colorHex) && !ReferenceEquals(colored, svg))
                {
                    suffix = "_" + colorHex.TrimStart('#');
                }

                svg = colored;
            }

            bytes = System.Text.Encoding.UTF8.GetBytes(svg);
        }

        var safe = icon.FullName
            .Replace('|', '_')
            .Replace(':', '_')
            .Replace('/', '_');
        var path = Path.Combine(CacheDirectory, safe + suffix + extension);
        await File.WriteAllBytesAsync(path, bytes, token);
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

    private static string CacheKey(OnlineIcon icon, int size) => icon.FullName + "#" + size;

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
