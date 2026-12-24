using System.Text.Json;
using StartIconStudio.Models;

namespace StartIconStudio.Services.IconSources;

/// <summary>
/// 以 GitHub 仓库为数据源的应用图标集（Dashboard Icons、selfh.st 这类）。
/// 文件清单用 GitHub 的 tree 接口取一次（几千到上万条），落盘缓存 7 天；
/// 命中之后按名字从 jsDelivr CDN 直接取 SVG —— 不在页面上翻，也不逐张请求搜索接口。
/// </summary>
public sealed class RepoIconSource : IconSource
{
    private sealed record Entry(string Raw, string Normalized, string[] Words);

    private readonly string _id;
    private readonly string _label;
    private readonly string _hint;
    private readonly string _repo;
    private readonly string _branch;
    private readonly string _folder;
    private readonly string _cdnPrefix;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private List<Entry>? _entries;

    public RepoIconSource(
        string id,
        string label,
        string hint,
        string repo,
        string branch,
        string folder,
        string cdnPrefix)
    {
        _id = id;
        _label = label;
        _hint = hint;
        _repo = repo;
        _branch = branch;
        _folder = folder;
        _cdnPrefix = cdnPrefix.TrimEnd('/');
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
            if (entry.Normalized == q)
            {
                score = 0;
            }
            else if (entry.Normalized.StartsWith(q, StringComparison.Ordinal))
            {
                score = 1;
            }
            else if (tokens.Length > 1 && tokens.All(t =>
                         entry.Words.Any(w => w.StartsWith(t, StringComparison.Ordinal))))
            {
                score = 2;
            }
            else if (entry.Normalized.Contains(q, StringComparison.Ordinal))
            {
                score = 3;
            }
            else if (tokens.Length == 1 &&
                     entry.Normalized.Contains(tokens[0], StringComparison.Ordinal))
            {
                score = tokens[0].Length >= 3 ? 4 : 99;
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
            .ThenBy(s => s.Entry.Normalized.Length)
            .ThenBy(s => s.Entry.Normalized, StringComparer.Ordinal)
            .Take(30)
            .Select(s => new OnlineIcon
            {
                SourceId = _id,
                SourceLabel = _label,
                // 仓库源用一个固定前缀，Name 就是文件名，取图只用 DownloadUrl。
                Prefix = _id,
                Name = s.Entry.Raw,
                Title = Prettify(s.Entry.Raw),
                Collection = _repo,
                License = "开源（仓库自带许可证）",
                IsColor = true,
                Format = "svg",
                DownloadUrl = $"{_cdnPrefix}/{s.Entry.Raw}.svg",
            })
            .ToList();
    }

    public override async Task<byte[]> FetchAsync(OnlineIcon icon, int size, CancellationToken token)
    {
        var name = icon.Name;
        var cdn = string.IsNullOrEmpty(icon.DownloadUrl)
            ? $"{_cdnPrefix}/{name}.svg"
            : icon.DownloadUrl;

        // jsDelivr 对个别文件会返回 403/404（CDN 上没有、仓库里却有），
        // 所以再挂一条 raw.githubusercontent 的兜底，别让某张图直接消失。
        var fallbacks = new[]
        {
            cdn,
            $"https://raw.githubusercontent.com/{_repo}/{_branch}/{_folder.Trim('/')}/{name}.svg",
        };

        Exception? last = null;
        foreach (var url in fallbacks.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var bytes = await NetClient.Instance.GetByteArrayAsync(url, token).ConfigureAwait(false);
                if (bytes.Length == 0 || LooksLikeHtml(bytes))
                {
                    throw new InvalidOperationException("这个图标取回来不是 SVG。");
                }

                return bytes;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
            }
        }

        throw last ?? new InvalidOperationException("这个图标取不到。");
    }

    private static bool LooksLikeHtml(byte[] bytes)
    {
        if (bytes.Length < 16 || bytes[0] != (byte)'<')
        {
            return false;
        }

        var head = System.Text.Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 200));
        return head.Contains("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) ||
               head.Contains("<html", StringComparison.OrdinalIgnoreCase);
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

            var cached = await TryReadCacheAsync(token);
            if (cached is not null)
            {
                _entries = cached;
                return _entries;
            }

            var names = await DownloadNamesAsync(token);
            _entries = names
                .Select(raw =>
                    {
                        var normalized = Normalize(raw);
                        return new Entry(raw, normalized, normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                    })
                .ToList();

            await WriteCacheAsync(names, token);
            return _entries;
        }
        finally
        {
            _gate.Release();
        }
    }

    private string CachePath => Path.Combine(
        AppPaths.CacheDirectory,
        "index",
        _id + ".json");

    private async Task<List<Entry>?> TryReadCacheAsync(CancellationToken token)
    {
        try
        {
            var path = CachePath;
            if (!File.Exists(path))
            {
                return null;
            }

            var entries = await ReadCacheFileAsync(path, token);
            if (entries is null)
            {
                return null;
            }

            // 7 天过期：过期的清单照样先用（总比搜不出东西强），同时后台悄悄换成新的。
            var age = DateTimeOffset.UtcNow - File.GetLastWriteTimeUtc(path);
            if (age > TimeSpan.FromDays(7))
            {
                _ = RefreshInBackgroundAsync();
            }

            return entries;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return null;
        }
    }

    private async Task RefreshInBackgroundAsync()
    {
        try
        {
            var names = await DownloadNamesAsync(CancellationToken.None);
            await WriteCacheAsync(names, CancellationToken.None);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }

    private static async Task<List<Entry>?> ReadCacheFileAsync(string path, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        if (!document.RootElement.TryGetProperty("names", out var names) ||
            names.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var list = new List<Entry>(names.GetArrayLength());
        foreach (var item in names.EnumerateArray())
        {
            var raw = item.GetString();
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var normalized = Normalize(raw);
            list.Add(new Entry(raw, normalized, normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries)));
        }

        return list.Count == 0 ? null : list;
    }

    private async Task WriteCacheAsync(List<string> names, CancellationToken token)
    {
        try
        {
            var path = CachePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            await using var stream = File.Create(path);
            using var writer = new Utf8JsonWriter(stream);
            writer.WriteStartObject();
            writer.WriteString("repo", _repo);
            writer.WriteString("updatedAt", DateTimeOffset.UtcNow.ToString("O"));
            writer.WriteStartArray("names");
            foreach (var name in names)
            {
                writer.WriteStringValue(name);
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

    private async Task<List<string>> DownloadNamesAsync(CancellationToken token)
    {
        // 依次尝试三条路，任意一条成功就用它（结果都会落盘缓存 7 天）：
        // 1. GitHub API 两段式树：只列 svg 这一个目录（约 2 个请求、1~2 秒），但共享匿名额度 60 次/小时；
        // 2. ungh.cc：无需 token、单独一个 JSON 列出全仓文件（约 2~5MB、2~5 秒），额度用光时的替补；
        // 3. GitHub API 递归整仓：最后兜底（selfh.st 有 11MB，慢）。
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

            var prefix = _folder.Trim('/') + "/";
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

                var name = Path.GetFileNameWithoutExtension(path);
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
            var folder = _folder.Trim('/');
            var rootUrl = $"https://api.github.com/repos/{_repo}/git/trees/{_branch}";
            using var root = await GetJsonAsync(rootUrl, token).ConfigureAwait(false);
            if (root is null ||
                !root.RootElement.TryGetProperty("tree", out var rootTree) ||
                rootTree.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            string? sha = null;
            foreach (var node in rootTree.EnumerateArray())
            {
                if (node.TryGetProperty("path", out var pathNode) &&
                    string.Equals(pathNode.GetString(), folder, StringComparison.OrdinalIgnoreCase) &&
                    node.TryGetProperty("sha", out var shaNode))
                {
                    sha = shaNode.GetString();
                    break;
                }
            }

            if (string.IsNullOrEmpty(sha))
            {
                return null;
            }

            var dirUrl = $"https://api.github.com/repos/{_repo}/git/trees/{sha}";
            using var dir = await GetJsonAsync(dirUrl, token).ConfigureAwait(false);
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
        var prefix = _folder.Trim('/') + "/";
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

            var name = Path.GetFileNameWithoutExtension(path);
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

    private static string Normalize(string value)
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
    private static string Prettify(string raw)
    {
        var parts = raw.Replace('_', ' ').Replace('-', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts.Select(p => p.Length <= 1 ? p.ToUpperInvariant() : char.ToUpperInvariant(p[0]) + p[1..]));
    }
}

