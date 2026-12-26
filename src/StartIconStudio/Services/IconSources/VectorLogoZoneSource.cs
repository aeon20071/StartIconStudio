using System.Text.Json;
using StartIconStudio.Models;

namespace StartIconStudio.Services.IconSources;

/// <summary>
/// VectorLogoZone（vectorlogo.zone）：1700+ 个品牌方图，全部是矢量、等比方形构图，
/// 每个品牌专门做了 -icon.svg（去掉了横版 wordmark），当应用图标比一般 logo 库更整齐。
/// 官方站点本身能直连，所以主地址用官方域名；仓库镜像只是兜底。
/// </summary>
public sealed class VectorLogoZoneSource : IconSource
{
    private const string Repo = "VectorLogoZone/vectorlogozone";
    private const string Branch = "main";
    private const string Folder = "src/content/logos";
    private const string OfficialRoot = "https://www.vectorlogo.zone/logos";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<Entry>? _entries;

    private sealed record Entry(string Slug, string Title, string Key, string[] Words);

    public override string Id => "vlz";

    public override string Label => "VectorLogoZone";

    public override string Hint => "1700+ 品牌方图 · 全矢量 · 专门裁好的方形图标";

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
            .Take(30)
            .Select(s => new OnlineIcon
            {
                SourceId = Id,
                SourceLabel = Label,
                Prefix = Id,
                Name = s.Entry.Slug,
                Title = s.Entry.Title,
                Collection = "vectorlogo.zone",
                License = "各品牌商标（仅供个人美化使用）",
                IsColor = true,
                Format = "svg",
                DownloadUrl = $"{Folder}/{s.Entry.Slug}/{s.Entry.Slug}-icon.svg",
            })
            .ToList();
    }

    public override async Task<byte[]> FetchAsync(OnlineIcon icon, int size, CancellationToken token)
    {
        var slug = icon.Name;
        var urls = new List<string> { $"{OfficialRoot}/{slug}/{slug}-icon.svg" };
        urls.AddRange(GhCdn.GhUrls(Repo, Branch, $"{Folder}/{slug}/{slug}-icon.svg"));

        return await GhCdn.GetFirstAsync(urls, token).ConfigureAwait(false);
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

            var names = await IconIndexCache.TryReadAsync(Id, token);
            if (names is null)
            {
                names = await DownloadAsync(token);
                await IconIndexCache.WriteAsync(Id, Repo, names, token);
            }
            else if (IconIndexCache.IsStale(Id))
            {
                _ = RefreshAsync();
            }

            _entries = names
                .Select(slug =>
                {
                    var title = RepoIconSource.Prettify(slug);
                    var key = RepoIconSource.Normalize(title);
                    return new Entry(slug, title, key, key.Split(' ', StringSplitOptions.RemoveEmptyEntries));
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
            var names = await DownloadAsync(CancellationToken.None);
            await IconIndexCache.WriteAsync(Id, Repo, names, CancellationToken.None);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }

    /// <summary>递归树里只挑 src/content/logos/{品牌}/{品牌}-icon.svg，横版 -ar21 不要。</summary>
    private static async Task<List<string>> DownloadAsync(CancellationToken token)
    {
        var url = $"https://api.github.com/repos/{Repo}/git/trees/{Branch}?recursive=1";
        using var response = await NetClient.Instance
            .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);

        if (!document.RootElement.TryGetProperty("tree", out var tree) ||
            tree.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("VectorLogoZone 清单格式不对。");
        }

        var prefix = Folder + "/";
        var slugs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var node in tree.EnumerateArray())
        {
            if (!node.TryGetProperty("path", out var pathNode) ||
                pathNode.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var path = pathNode.GetString();
            if (path is null || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var rest = path[prefix.Length..];
            var parts = rest.Split('/');
            if (parts.Length != 2 ||
                !string.Equals(parts[1], parts[0] + "-icon.svg", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (seen.Add(parts[0]))
            {
                slugs.Add(parts[0]);
            }
        }

        if (slugs.Count == 0)
        {
            throw new InvalidOperationException("VectorLogoZone 里没找到图标文件。");
        }

        slugs.Sort(StringComparer.OrdinalIgnoreCase);
        return slugs;
    }
}
