using System.Text.Json;
using StartIconStudio.Models;

namespace StartIconStudio.Services.IconSources;

/// <summary>
/// Svgl（svgl.app）：约 700 个精挑的品牌矢量 logo，全部由人工整理成干净的单主体构图，
/// 官方提供免 key 的 JSON 接口和静态 SVG 托管，直接就能在应用里出结果。
/// 个别品牌是 light/dark 双色版本，这种当单色处理，可以跟着主题或自选颜色换色。
/// </summary>
public sealed class SvglSource : IconSource
{
    private const string ApiRoot = "https://api.svgl.app";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<Entry>? _entries;

    private sealed record Entry(string Title, string Key, string[] Words, string LightUrl, string? DarkUrl, bool IsColor);

    public override string Id => "svgl";

    public override string Label => "Svgl 品牌库";

    public override string Hint => "700 个精选品牌矢量 · 构图干净 · 部分品牌带深浅双色";

    public override string Format => "svg";

    public override async Task<List<OnlineIcon>> SearchAsync(string query, CancellationToken token)
    {
        var entries = await GetIndexAsync(token);
        var q = RepoIconSource.Normalize(query);
        if (q.Length == 0)
        {
            return new List<OnlineIcon>();
        }

        var tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var scored = new List<(Entry Entry, int Score)>();

        foreach (var entry in entries)
        {
            int score;
            if (entry.Key == q)
            {
                score = 0;
            }
            else if (entry.Key.StartsWith(q, StringComparison.Ordinal))
            {
                score = 1;
            }
            else if (tokens.Length > 1 && tokens.All(t =>
                         entry.Words.Any(w => w.StartsWith(t, StringComparison.Ordinal))))
            {
                score = 2;
            }
            else if (tokens.Length == 1 &&
                     entry.Words.Any(w => string.Equals(w, tokens[0], StringComparison.Ordinal)))
            {
                score = 3;
            }
            else if (tokens.Length == 1 && tokens[0].Length >= 3 &&
                     entry.Words.Any(w => w.StartsWith(tokens[0], StringComparison.Ordinal)))
            {
                // 只按单词前缀命中，避免「mercado」被当成「cad」。
                score = 4;
            }
            else
            {
                continue;
            }

            scored.Add((entry, score));
        }

        return scored
            .OrderBy(s => s.Score)
            .ThenBy(s => s.Entry.Key.Length)
            .ThenBy(s => s.Entry.Key, StringComparer.Ordinal)
            .Take(24)
            .Select(s => new OnlineIcon
            {
                SourceId = Id,
                SourceLabel = Label,
                Prefix = Id,
                Name = s.Entry.Title,
                Title = s.Entry.Title,
                Collection = "svgl.app",
                License = "各品牌商标（仅供个人美化使用）",
                IsColor = s.Entry.IsColor,
                Format = "svg",
                DownloadUrl = s.Entry.LightUrl,
            })
            .ToList();
    }

    public override async Task<byte[]> FetchAsync(OnlineIcon icon, int size, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(icon.DownloadUrl))
        {
            throw new InvalidOperationException("这条结果没有图片地址。");
        }

        var bytes = await NetClient.Instance.GetByteArrayAsync(icon.DownloadUrl!, token).ConfigureAwait(false);
        if (bytes.Length == 0 || GhCdn.LooksLikeHtml(bytes))
        {
            throw new InvalidOperationException("这个图标取回来不是 SVG。");
        }

        return bytes;
    }

    private async Task<List<Entry>> GetIndexAsync(CancellationToken token)
    {
        if (_entries is not null)
        {
            return _entries;
        }

        await _gate.WaitAsync(token);
        try
        {
            if (_entries is not null)
            {
                return _entries;
            }

            var cached = await ReadCacheAsync(token);
            if (cached is null)
            {
                cached = await DownloadAsync(token);
                await WriteCacheAsync(cached, token);
            }
            else if (IconIndexCache.IsStale(Id))
            {
                _ = RefreshAsync();
            }

            _entries = cached
                .Select(item =>
                {
                    var key = RepoIconSource.Normalize(item.Title);
                    return new Entry(
                        item.Title,
                        key,
                        key.Split(' ', StringSplitOptions.RemoveEmptyEntries),
                        item.LightUrl,
                        item.DarkUrl,
                        item.DarkUrl is null);
                })
                .ToList();

            return _entries;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RefreshAsync()
    {
        try
        {
            var items = await DownloadAsync(CancellationToken.None);
            await WriteCacheAsync(items, CancellationToken.None);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }

    private static async Task<List<CachedEntry>> DownloadAsync(CancellationToken token)
    {
        var json = await NetClient.Instance.GetStringAsync(ApiRoot, token).ConfigureAwait(false);

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("Svgl 接口格式不对。");
        }

        var list = new List<CachedEntry>();
        foreach (var node in document.RootElement.EnumerateArray())
        {
            if (!node.TryGetProperty("title", out var titleNode) ||
                titleNode.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var title = titleNode.GetString();
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            // route 可能是字符串（彩色版），也可能是 {light,dark}（双色版）。
            if (!node.TryGetProperty("route", out var route))
            {
                continue;
            }

            string? light = null;
            string? dark = null;
            switch (route.ValueKind)
            {
                case JsonValueKind.String:
                    light = route.GetString();
                    break;
                case JsonValueKind.Object:
                    light = ReadUrl(route, "light");
                    dark = ReadUrl(route, "dark");
                    break;
            }

            if (string.IsNullOrWhiteSpace(light))
            {
                continue;
            }

            list.Add(new CachedEntry(title, light!, dark));
        }

        if (list.Count == 0)
        {
            throw new InvalidOperationException("Svgl 里没找到图标。");
        }

        return list;
    }

    private static string? ReadUrl(JsonElement node, string name)
    {
        if (!node.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return value.GetString();
    }

    private record CachedEntry(string Title, string LightUrl, string? DarkUrl);

    private string CachePath => IconIndexCache.PathFor(Id);

    private async Task<List<CachedEntry>?> ReadCacheAsync(CancellationToken token)
    {
        try
        {
            var path = CachePath;
            if (!File.Exists(path))
            {
                return null;
            }

            await using var stream = File.OpenRead(path);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
            if (!document.RootElement.TryGetProperty("items", out var items) ||
                items.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var list = new List<CachedEntry>(items.GetArrayLength());
            foreach (var node in items.EnumerateArray())
            {
                var title = node.TryGetProperty("title", out var t) ? t.GetString() : null;
                var light = node.TryGetProperty("light", out var l) ? l.GetString() : null;
                var dark = node.TryGetProperty("dark", out var d) ? d.GetString() : null;
                if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(light))
                {
                    list.Add(new CachedEntry(title!, light!, dark));
                }
            }

            return list.Count == 0 ? null : list;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return null;
        }
    }

    private async Task WriteCacheAsync(IReadOnlyList<CachedEntry> items, CancellationToken token)
    {
        try
        {
            var path = CachePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            await using var stream = File.Create(path);
            using var writer = new Utf8JsonWriter(stream);
            writer.WriteStartObject();
            writer.WriteString("repo", "svgl.app");
            writer.WriteString("updatedAt", DateTimeOffset.UtcNow.ToString("O"));
            writer.WriteStartArray("items");
            foreach (var item in items)
            {
                writer.WriteStartObject();
                writer.WriteString("title", item.Title);
                writer.WriteString("light", item.LightUrl);
                if (!string.IsNullOrWhiteSpace(item.DarkUrl))
                {
                    writer.WriteString("dark", item.DarkUrl);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            await writer.FlushAsync(token);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }
}
