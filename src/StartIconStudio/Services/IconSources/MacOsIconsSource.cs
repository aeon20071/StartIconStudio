using System.Text.Json;
using StartIconStudio.Models;

namespace StartIconStudio.Services.IconSources;

/// <summary>
/// macOSicons 官方 API（POST /api/v1/search，x-api-key）。
/// 每个账户自带一个免费 Key，免费额度是 50 次/月，所以要省着用：
/// 结果按关键词落盘缓存 7 天，另外每天最多真正打 6 次接口，额度用完后只吃缓存。
/// 没配 Key 时这个源不会出现在下拉框里。
/// </summary>
public sealed class MacOsIconsSource : IconSource
{
    private const string Endpoint = "https://api.macosicons.com/api/v1/search";
    private const int DailyCallLimit = 6;
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromDays(7);

    private static readonly Dictionary<string, List<OnlineIcon>> Memory = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>上一次搜索给用户的说明（未配置 / 额度用完 / Key 无效），没有则为 null。</summary>
    public string? Notice { get; private set; }

    public override string Id => "macosicons";

    public override string Label => "macOSicons";

    public override string Hint => "25000+ macOS 应用图标 · 需在设置里填 API Key（免费 50 次/月）";

    public override string Format => "png";

    public static string ApiKey =>
        AppSettings.Current.MacOsIconsApiKey?.Trim() ?? string.Empty;

    public static bool IsConfigured => ApiKey.Length > 0;

    private static string CacheRoot
    {
        get
        {
            var dir = Path.Combine(AppPaths.CacheDirectory, "macosicons");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public override async Task<List<OnlineIcon>> SearchAsync(string query, CancellationToken token)
    {
        Notice = null;

        var term = query.Trim();
        if (term.Length < 2)
        {
            return new List<OnlineIcon>();
        }

        if (!IsConfigured)
        {
            Notice = "macOSicons 需要 API Key：设置 → 在线图标 → 填入 macOSicons 的 Key。";
            return new List<OnlineIcon>();
        }

        if (Memory.TryGetValue(term, out var cachedMemory))
        {
            return cachedMemory;
        }

        var cachePath = Path.Combine(CacheRoot, Hash(term) + ".json");
        var cached = await TryReadCacheAsync(cachePath, token).ConfigureAwait(false);
        if (cached is not null)
        {
            Memory[term] = cached;
            return cached;
        }

        if (!TryConsumeQuota())
        {
            Notice = $"macOSicons 今天的调用额度（{DailyCallLimit} 次）用完了，明天再来；已缓存的关键词仍可用。";
            return new List<OnlineIcon>();
        }

        try
        {
            var list = await SearchRemoteAsync(term, token).ConfigureAwait(false);
            Memory[term] = list;
            await WriteCacheAsync(cachePath, list, token).ConfigureAwait(false);
            return list;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
        {
            Notice = "macOSicons 返回未授权：检查设置里的 API Key 是否填对、免费额度是否用完。";
            StartupDiagnostics.Write(ex);
            return new List<OnlineIcon>();
        }
        catch (Exception ex)
        {
            Notice = "macOSicons 搜索失败：" + ex.Message;
            StartupDiagnostics.Write(ex);
            return new List<OnlineIcon>();
        }
    }

    private static async Task<List<OnlineIcon>> SearchRemoteAsync(string term, CancellationToken token)
    {
        var payload = JsonSerializer.Serialize(new { query = term, limit = 20 });
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("x-api-key", ApiKey);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        using var response = await NetClient.Instance.SendAsync(request, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"macOSicons 接口返回 {(int)response.StatusCode}",
                null,
                response.StatusCode);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);

        if (!document.RootElement.TryGetProperty("hits", out var hits) ||
            hits.ValueKind != JsonValueKind.Array)
        {
            return new List<OnlineIcon>();
        }

        var list = new List<OnlineIcon>();
        foreach (var hit in hits.EnumerateArray())
        {
            var name = ReadString(hit, "appName");
            var url = ReadString(hit, "hiResPngUrl")
                      ?? ReadString(hit, "pngUrl")
                      ?? ReadString(hit, "lowResPngUrl")
                      ?? ReadString(hit, "iOSUrl");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            var category = ReadString(hit, "category") ?? "macOS";
            var credit = ReadString(hit, "credit") ?? "macOSicons";
            var id = ReadString(hit, "slug") ?? name;

            list.Add(new OnlineIcon
            {
                SourceId = "macosicons",
                SourceLabel = "macOSicons",
                Prefix = "macosicons",
                Name = id,
                Title = name,
                Collection = $"{category} · {credit}",
                License = "macOSicons 社区投稿（遵循站点条款）",
                IsColor = true,
                Format = "png",
                DownloadUrl = url,
            });
        }

        return list;
    }

    public override async Task<byte[]> FetchAsync(OnlineIcon icon, int size, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(icon.DownloadUrl))
        {
            throw new InvalidOperationException("这条结果没有图片地址。");
        }

        var bytes = await NetClient.Instance.GetByteArrayAsync(icon.DownloadUrl, token).ConfigureAwait(false);
        if (bytes.Length == 0)
        {
            throw new InvalidOperationException("图标取回来是空的。");
        }

        return bytes;
    }

    /// <summary>每天最多真正打几次接口，保护免费的 50 次/月额度。</summary>
    private static bool TryConsumeQuota()
    {
        try
        {
            var path = Path.Combine(CacheRoot, "usage.json");
            var today = DateTimeOffset.Now.ToString("yyyy-MM-dd");
            var count = 0;

            if (File.Exists(path))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                if (document.RootElement.TryGetProperty("date", out var dateNode) &&
                    dateNode.GetString() == today &&
                    document.RootElement.TryGetProperty("count", out var countNode) &&
                    countNode.TryGetInt32(out var saved))
                {
                    count = saved;
                }
            }

            if (count >= DailyCallLimit)
            {
                return false;
            }

            File.WriteAllText(path, JsonSerializer.Serialize(new { date = today, count = count + 1 }));
            return true;
        }
        catch (Exception ex)
        {
            // 计数文件坏了不该拖累搜索，放行。
            StartupDiagnostics.Write(ex);
            return true;
        }
    }

    private static async Task<List<OnlineIcon>?> TryReadCacheAsync(string path, CancellationToken token)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > CacheLifetime)
            {
                return null;
            }

            await using var stream = File.OpenRead(path);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
            if (!document.RootElement.TryGetProperty("items", out var items) ||
                items.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var list = new List<OnlineIcon>();
            foreach (var item in items.EnumerateArray())
            {
                var name = item.TryGetProperty("title", out var t) ? t.GetString() : null;
                var url = item.TryGetProperty("url", out var u) ? u.GetString() : null;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
                {
                    continue;
                }

                list.Add(new OnlineIcon
                {
                    SourceId = "macosicons",
                    SourceLabel = "macOSicons",
                    Prefix = "macosicons",
                    Name = item.TryGetProperty("id", out var id) ? id.GetString() ?? name : name,
                    Title = name,
                    Collection = item.TryGetProperty("collection", out var c) ? c.GetString() ?? "macOS" : "macOS",
                    License = "macOSicons 社区投稿（遵循站点条款）",
                    IsColor = true,
                    Format = "png",
                    DownloadUrl = url,
                });
            }

            return list;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return null;
        }
    }

    private static async Task WriteCacheAsync(string path, List<OnlineIcon> list, CancellationToken token)
    {
        try
        {
            var payload = new
            {
                savedAt = DateTimeOffset.UtcNow.ToString("O"),
                items = list.Select(i => new
                {
                    id = i.Name,
                    title = i.Title,
                    url = i.DownloadUrl,
                    collection = i.Collection,
                }).ToArray(),
            };

            await using var stream = File.Create(path);
            await JsonSerializer.SerializeAsync(stream, payload, cancellationToken: token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }

    private static string Hash(string value) =>
        Convert.ToHexString(
            System.Security.Cryptography.SHA1.HashData(
                System.Text.Encoding.UTF8.GetBytes(value.ToLowerInvariant())))[..16].ToLowerInvariant();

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
