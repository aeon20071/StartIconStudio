using System.Text.Json;
using StartIconStudio.Models;

namespace StartIconStudio.Services.IconSources;

/// <summary>
/// 以 GitHub 仓库为数据源的应用图标集（Dashboard Icons、selfh.st、SVG Logos 这类）。
/// 文件清单取一次（几千到上万条），落盘缓存 7 天；命中之后从 jsDelivr 镜像直接取 SVG。
///
/// 可选两个小钩子：
/// <paramref name="nameFilter"/> 只保留符合命名规则的文件（例如 SVG Logos 只取 *-icon.svg 的方形图标，
/// 同目录里还有大量横版 wordmark）；<paramref name="displayName"/> 把文件名转成人看的名字。
/// </summary>
public sealed class RepoIconSource : IconSource
{
    private sealed record Entry(string File, string Title, string Key, string[] Words);

    private readonly string _id;
    private readonly string _label;
    private readonly string _hint;
    private readonly string _repo;
    private readonly string _branch;
    private readonly string _folder;
    private readonly Func<string, bool>? _nameFilter;
    private readonly Func<string, string>? _displayName;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private List<Entry>? _entries;

    public RepoIconSource(
        string id,
        string label,
        string hint,
        string repo,
        string branch,
        string folder,
        Func<string, bool>? nameFilter = null,
        Func<string, string>? displayName = null)
    {
        _id = id;
        _label = label;
        _hint = hint;
        _repo = repo;
        _branch = branch;
        _folder = folder.Trim('/');
        _nameFilter = nameFilter;
        _displayName = displayName;
    }

    public override string Id => _id;

    public override string Label => _label;

    public override string Hint => _hint;

    public override string Format => "svg";

    public override async Task<List<OnlineIcon>> SearchAsync(string query, CancellationToken token)
    {
        var entries = await GetIndexAsync(token);
        var q = Normalize(query);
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
            else if (tokens.Length > 1 &&
                     tokens.All(t => entry.Words.Any(w => w.Contains(t, StringComparison.Ordinal))))
            {
                score = 3;
            }
            else if (tokens.Length == 1 &&
                     entry.Words.Any(w => string.Equals(w, tokens[0], StringComparison.Ordinal)))
            {
                score = 3;
            }
            else if (tokens.Length == 1 &&
                     tokens[0].Length >= 3 &&
                     entry.Words.Any(w => w.StartsWith(tokens[0], StringComparison.Ordinal)))
            {
                // 「monochrome」里也含「chrome」，所以只允许按单词前缀命中，不按任意子串命中。
                score = 4;
            }
            else
            {
                continue;
            }

            if (score < 99)
            {
                scored.Add((entry, score));
            }
        }

        return scored
            .OrderBy(s => s.Score)
            .ThenBy(s => s.Entry.Key.Length)
            .ThenBy(s => s.Entry.Key, StringComparer.Ordinal)
            .Take(30)
            .Select(s => new OnlineIcon
            {
                SourceId = _id,
                SourceLabel = _label,
                // 仓库源用一个固定前缀，Name 就是文件名，取图只用 DownloadUrl。
                Prefix = _id,
                Name = s.Entry.File,
                Title = s.Entry.Title,
                Collection = _repo,
                License = "开源（仓库自带许可证）",
                IsColor = true,
                Format = "svg",
                DownloadUrl = PathOf(s.Entry.File),
            })
            .ToList();
    }

    public override async Task<byte[]> FetchAsync(OnlineIcon icon, int size, CancellationToken token)
    {
        var path = string.IsNullOrWhiteSpace(icon.DownloadUrl)
            ? PathOf(icon.Name)
            : icon.DownloadUrl!;

        return await GhCdn.GetFirstAsync(GhCdn.GhUrls(_repo, _branch, path), token)
            .ConfigureAwait(false);
    }

    private string PathOf(string file) => $"{_folder}/{file}.svg";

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

            var cached = await IconIndexCache.TryReadAsync(_id, token);
            if (cached is null)
            {
                cached = await DownloadNamesAsync(token);
                await IconIndexCache.WriteAsync(_id, _repo, cached, token);
            }
            else if (IconIndexCache.IsStale(_id))
            {
                _ = RefreshInBackgroundAsync();
            }

            _entries = BuildEntries(cached);
            return _entries;
        }
        finally
        {
            _gate.Release();
        }
    }

    private List<Entry> BuildEntries(List<string> files)
    {
        var list = new List<Entry>(files.Count);
        foreach (var file in files)
        {
            if (_nameFilter is not null && !_nameFilter(file))
            {
                continue;
            }

            var title = _displayName is not null ? _displayName(file) : Prettify(file);
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            var key = Normalize(title);
            list.Add(new Entry(file, title, key, key.Split(' ', StringSplitOptions.RemoveEmptyEntries)));
        }

        return list;
    }

    private async Task RefreshInBackgroundAsync()
    {
        try
        {
            var names = await DownloadNamesAsync(CancellationToken.None);
            await IconIndexCache.WriteAsync(_id, _repo, names, CancellationToken.None);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }

    private async Task<List<string>> DownloadNamesAsync(CancellationToken token)
    {
        // 依次尝试三条路，任意一条成功就用它（结果都会落盘缓存 7 天）：
        // 1. GitHub API 两段式树：只列一个目录（约 2 个请求、1~2 秒），但共享匿名额度 60 次/小时；
        // 2. ungh.cc：无需 token、单独一个 JSON 列出全仓文件（2~5MB），额度用光时的替补；
        // 3. GitHub API 递归整仓：最后兜底。
        var names = await TryDownloadFromSubtreeAsync(token);
        if (names is not null)
        {
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        names = await TryDownloadFromUnghAsync(token);
        if (names is not null)
        {
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        names = await DownloadFromFullTreeAsync(token);
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    /// <summary>ungh.cc 的免费 GitHub 代理：一次拿到全仓文件清单，不需要 token，也不吃 API 额度。</summary>
    private async Task<List<string>?> TryDownloadFromUnghAsync(CancellationToken token)
    {
        try
        {
            var url = $"https://ungh.cc/repos/{_repo}/files/{_branch}";
            using var response = await NetClient.Instance
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"ungh.cc 返回 {(int)response.StatusCode}（{url}）");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);

            if (!document.RootElement.TryGetProperty("files", out var files) ||
                files.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var prefix = _folder + "/";
            var names = new List<string>();

            foreach (var node in files.EnumerateArray())
            {
                string? path = node.ValueKind switch
                {
                    JsonValueKind.String => node.GetString(),
                    JsonValueKind.Object when node.TryGetProperty("path", out var pathNode) => pathNode.GetString(),
                    _ => null,
                };

                if (path is null ||
                    !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                    !path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // 只取该目录这一层，子目录里的不算（ungh 给的是全仓路径）。
                var rest = path[prefix.Length..];
                if (rest.Contains('/'))
                {
                    continue;
                }

                var name = Path.GetFileNameWithoutExtension(rest);
                if (!string.IsNullOrEmpty(name))
                {
                    names.Add(name);
                }
            }

            return names.Count == 0 ? null : names;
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

    private async Task<List<string>?> TryDownloadFromSubtreeAsync(CancellationToken token)
    {
        try
        {
            var segments = _folder.Split('/', StringSplitOptions.RemoveEmptyEntries);

            var url = $"https://api.github.com/repos/{_repo}/git/trees/{_branch}";
            string? sha = null;

            for (var i = 0; i < segments.Length; i++)
            {
                using var doc = await GetJsonAsync(url, token).ConfigureAwait(false);
                if (doc is null ||
                    !doc.RootElement.TryGetProperty("tree", out var tree) ||
                    tree.ValueKind != JsonValueKind.Array)
                {
                    return null;
                }

                string? next = null;
                foreach (var node in tree.EnumerateArray())
                {
                    if (node.TryGetProperty("path", out var pathNode) &&
                        string.Equals(pathNode.GetString(), segments[i], StringComparison.OrdinalIgnoreCase) &&
                        node.TryGetProperty("sha", out var shaNode))
                    {
                        next = shaNode.GetString();
                        break;
                    }
                }

                if (string.IsNullOrEmpty(next))
                {
                    return null;
                }

                sha = next;
                url = $"https://api.github.com/repos/{_repo}/git/trees/{sha}";
            }

            if (string.IsNullOrEmpty(sha))
            {
                return null;
            }

            using var dir = await GetJsonAsync(url, token).ConfigureAwait(false);
            if (dir is null ||
                !dir.RootElement.TryGetProperty("tree", out var dirTree) ||
                dirTree.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            return CollectNames(dirTree, true);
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

    private async Task<List<string>> DownloadFromFullTreeAsync(CancellationToken token)
    {
        var url = $"https://api.github.com/repos/{_repo}/git/trees/{_branch}?recursive=1";

        // 响应头一到就开始读流，避免 25s 的总超时卡在大文件下载上。
        using var response = await NetClient.Instance.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);

        if (!document.RootElement.TryGetProperty("tree", out var tree) ||
            tree.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("仓库清单格式不对。");
        }

        return CollectNames(tree, false);
    }

    private List<string> CollectNames(JsonElement tree, bool relativePaths)
    {
        var prefix = _folder + "/";
        var names = new List<string>();

        foreach (var node in tree.EnumerateArray())
        {
            if (!node.TryGetProperty("path", out var pathNode) ||
                pathNode.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var path = pathNode.GetString();
            if (path is null || !path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // 子目录列表里的 path 是相对该目录的；整仓列表里则带目录前缀。
            if (!relativePaths && !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var name = Path.GetFileNameWithoutExtension(relativePaths ? path : path[prefix.Length..]);
            if (!string.IsNullOrEmpty(name))
            {
                names.Add(name);
            }
        }

        if (names.Count == 0)
        {
            throw new InvalidOperationException("仓库里没找到图标文件。");
        }

        return names;
    }

    private static async Task<JsonDocument?> GetJsonAsync(string url, CancellationToken token)
    {
        using var response = await NetClient.Instance.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"GitHub 接口返回 {(int)response.StatusCode}（{url}）");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
    }

    internal static string Normalize(string value)
    {
        var buffer = new System.Text.StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (ch is '-' or '_' or '.' or '+')
            {
                buffer.Append(' ');
            }
            else
            {
                buffer.Append(char.ToLowerInvariant(ch));
            }
        }

        return string.Join(' ', buffer.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>google-chrome → Google Chrome；chrome_canary → Chrome Canary。</summary>
    internal static string Prettify(string raw)
    {
        var parts = raw.Replace('_', ' ').Replace('-', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts.Select(p => p.Length <= 1 ? p.ToUpperInvariant() : char.ToUpperInvariant(p[0]) + p[1..]));
    }
}
