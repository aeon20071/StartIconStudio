using System.Text.Json;
using StartIconStudio.Models;

namespace StartIconStudio.Services.IconSources;

/// <summary>
/// LobeHub Icons（lobehub.com/icons）：1000+ 现代品牌图标，重点覆盖 AI / 开发者工具
/// （OpenAI、Claude、Gemini、DeepSeek、Midjourney、各种国产大模型…），
/// 每个品牌都有单色版和彩色版，彩色版直接就是官方配色。
/// </summary>
public sealed class LobeHubIconSource : IconSource
{
    private const string Repo = "lobehub/lobe-icons";
    private const string Branch = "master";
    private const string Folder = "packages/static-svg/icons";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<Entry>? _entries;

    /// <summary>File 是真实文件名（含 -color），IsColor 决定能不能换色。</summary>
    private sealed record Entry(string File, string Title, string Key, string[] Words, bool IsColor);

    public override string Id => "lobehub";

    public override string Label => "LobeHub Icons";

    public override string Hint => "1000+ 现代品牌图标 · 彩色/单色双版本 · AI 与开发者工具最全";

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
            else if (entry.Key.Contains(q, StringComparison.Ordinal))
            {
                score = 3;
            }
            else if (tokens.Length == 1 && tokens[0].Length >= 3 &&
                     entry.Key.Contains(tokens[0], StringComparison.Ordinal))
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
                Name = s.Entry.File,
                Title = s.Entry.Title,
                Collection = "lobehub/icons",
                License = "MIT（图标版权归各品牌）",
                IsColor = s.Entry.IsColor,
                Format = "svg",
                DownloadUrl = $"{Folder}/{s.Entry.File}.svg",
            })
            .ToList();
    }

    public override async Task<byte[]> FetchAsync(OnlineIcon icon, int size, CancellationToken token)
    {
        var file = string.IsNullOrWhiteSpace(icon.DownloadUrl)
            ? $"{Folder}/{icon.Name}.svg"
            : icon.DownloadUrl!;

        return await GhCdn.GetFirstAsync(GhCdn.GhUrls(Repo, Branch, file), token)
            .ConfigureAwait(false);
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

            var files = await IconIndexCache.TryReadAsync(Id, token);
            if (files is null)
            {
                files = await DownloadAsync(token);
                await IconIndexCache.WriteAsync(Id, Repo, files, token);
            }
            else if (IconIndexCache.IsStale(Id))
            {
                _ = RefreshAsync();
            }

            _entries = BuildEntries(files);
            return _entries;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>同一品牌通常有三个文件：openai.svg（单色）、openai-color.svg、openai-text.svg（字标）。</summary>
    private static List<Entry> BuildEntries(List<string> files)
    {
        var map = new Dictionary<string, (string File, bool IsColor)>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            if (file.EndsWith("-text", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var isColor = file.EndsWith("-color", StringComparison.OrdinalIgnoreCase);
            var baseName = isColor ? file[..^"-color".Length] : file;
            if (baseName.Length == 0)
            {
                continue;
            }

            // 有彩色版就用彩色版：同一品牌只留一条。
            if (!map.TryGetValue(baseName, out var current) || (isColor && !current.IsColor))
            {
                map[baseName] = (file, isColor);
            }
        }

        var entries = new List<Entry>(map.Count);
        foreach (var pair in map)
        {
            var title = RepoIconSource.Prettify(pair.Key);
            var key = RepoIconSource.Normalize(title);
            entries.Add(new Entry(
                pair.Value.File,
                title,
                key,
                key.Split(' ', StringSplitOptions.RemoveEmptyEntries),
                pair.Value.IsColor));
        }

        return entries;
    }

    private async Task RefreshAsync()
    {
        try
        {
            var files = await DownloadAsync(CancellationToken.None);
            await IconIndexCache.WriteAsync(Id, Repo, files, CancellationToken.None);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }

    private static async Task<List<string>> DownloadAsync(CancellationToken token)
    {
        var url = $"https://api.github.com/repos/{Repo}/contents/{Folder}?ref={Branch}";
        var json = await NetClient.Instance.GetStringAsync(url, token).ConfigureAwait(false);

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("LobeHub 图标清单格式不对。");
        }

        var files = new List<string>();
        foreach (var node in document.RootElement.EnumerateArray())
        {
            if (!node.TryGetProperty("name", out var nameNode) ||
                nameNode.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var name = nameNode.GetString();
            if (name is not null && name.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                files.Add(name[..^".svg".Length]);
            }
        }

        if (files.Count == 0)
        {
            throw new InvalidOperationException("LobeHub 里没找到图标文件。");
        }

        return files;
    }
}
