using System.Text.Json;
using StartIconStudio.Models;

namespace StartIconStudio.Services.IconSources;

/// <summary>
/// App Store 图标：走 Apple 的公开 iTunes 搜索接口（免 key），
/// 拿到的是真实应用的 macOS 大图标（默认 1024px），比矢量 logo 更“就是那个软件”。
/// 同一个接口也覆盖 Mac App Store 里的国产软件（微信、网易云、WPS…）。
/// </summary>
public sealed class AppStoreIconSource : IconSource
{
    private const string SearchRoot = "https://itunes.apple.com/search";

    public override string Id => "appstore";

    public override string Label => "App Store 应用图标";

    public override string Hint => "真实应用大图 · 1024px · macOS 圆角风格";

    public override string Format => "png";

    public override async Task<List<OnlineIcon>> SearchAsync(string query, CancellationToken token)
    {
        var term = query.Trim();
        if (term.Length == 0)
        {
            return new List<OnlineIcon>();
        }

        var tokens = term.ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 2)
            .ToArray();

        // 同时查国区与美区：中文应用只有国区有中文名，英文查询又在美区命中率高。
        var stores = new[] { "cn", "us" };
        var tasks = stores.Select(async country =>
        {
            try
            {
                return await QueryStoreAsync(term, country, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                StartupDiagnostics.Write(ex);
                return new List<(OnlineIcon Icon, string Haystack)>();
            }
        });

        var sets = await Task.WhenAll(tasks).ConfigureAwait(false);
        if (token.IsCancellationRequested)
        {
            return new List<OnlineIcon>();
        }

        // iTunes 的模糊搜索会把“chrome”搜出微信、QQ 这类东西，
        // 所以这里只留名字/开发者里真的出现过查询词的结果，宁缺毋滥。
        var list = sets
            .SelectMany(s => s)
            .Where(i => tokens.Length == 0 || tokens.All(t => i.Haystack.Contains(t, StringComparison.Ordinal)))
            .GroupBy(i => i.Icon.Name)
            .Select(g => g.First().Icon)
            .ToList();

        var keyword = term.ToLowerInvariant();
        return list
            .OrderBy(i => i.Title!.ToLowerInvariant() == keyword ? 0 :
                          i.Title!.ToLowerInvariant().StartsWith(keyword, StringComparison.Ordinal) ? 1 : 2)
            .ThenBy(i => i.Title!.Length)
            .Take(16)
            .ToList();
    }

    private async Task<List<(OnlineIcon Icon, string Haystack)>> QueryStoreAsync(
        string term,
        string country,
        CancellationToken token)
    {
        var url = $"{SearchRoot}?term={Uri.EscapeDataString(term)}&entity=macSoftware" +
                  $"&limit=24&country={country}&media=software";

        var json = await NetClient.Instance.GetStringAsync(url, token).ConfigureAwait(false);

        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("results", out var results) ||
            results.ValueKind != JsonValueKind.Array)
        {
            return new List<(OnlineIcon, string)>();
        }

        var list = new List<(OnlineIcon Icon, string Haystack)>();

        foreach (var item in results.EnumerateArray())
        {
            var artwork = ReadString(item, "artworkUrl512") ?? ReadString(item, "artworkUrl100");
            if (string.IsNullOrWhiteSpace(artwork))
            {
                continue;
            }

            var title = ReadString(item, "trackName");
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            var artist = ReadString(item, "artistName") ?? "App Store";
            var id = ReadString(item, "trackId") ?? title;
            var censored = ReadString(item, "trackCensoredName") ?? string.Empty;

            list.Add((
                new OnlineIcon
                {
                    SourceId = Id,
                    SourceLabel = Label,
                    Prefix = Id,
                    Name = id,
                    Title = title,
                    Collection = artist,
                    License = "App Store 商店图（仅供个人美化使用）",
                    IsColor = true,
                    Format = Format,
                    DownloadUrl = artwork,
                },
                (title + " " + artist + " " + censored).ToLowerInvariant()));
        }

        return list;
    }

    public override async Task<byte[]> FetchAsync(OnlineIcon icon, int size, CancellationToken token)
    {
        var url = ResizeArtwork(icon.DownloadUrl, size);
        var bytes = await NetClient.Instance.GetByteArrayAsync(url, token);
        if (bytes.Length == 0)
        {
            throw new InvalidOperationException("商店图取回来是空的。");
        }

        return bytes;
    }

    /// <summary>把 .../512x512bb.png 改成 .../{size}x{size}bb.png，用多大的图就只下多大的。</summary>
    private static string ResizeArtwork(string? url, int size)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new InvalidOperationException("这条结果没有图片地址。");
        }

        var target = Math.Clamp(size, 64, 1024);
        var slash = url.LastIndexOf('/');
        if (slash < 0)
        {
            return url;
        }

        var file = url[(slash + 1)..];
        var dot = file.IndexOf('.');
        var name = dot > 0 ? file[..dot] : file;
        var ext = dot > 0 ? file[dot..] : ".png";

        // 原图名字通常是 512x512bb.png / 100x100bb.jpg
        if (name.Contains('x', StringComparison.Ordinal))
        {
            return url[..(slash + 1)] + $"{target}x{target}bb{ext}";
        }

        return url;
    }

    private static string? ReadString(JsonElement node, string name)
    {
        if (!node.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.ToString(),
            _ => null,
        };
    }
}

