using System.Text.Json;
using StartIconStudio.Models;

namespace StartIconStudio.Services.IconSources;

/// <summary>
/// Iconify：聚合 200+ 开源图标集（Simple Icons、Logos、Devicon、Skill Icons、Fluent、Tabler…）。
/// 搜索走 /search，取图走 /prefix.json?icons=a,b,c —— 一个集合一个请求，
/// 逐张拉 .svg 会被限流打成 429，这里刻意不用那条路。
/// </summary>
public sealed class IconifySource : IconSource
{
    private const string ApiRoot = "https://api.iconify.design";

    /// <summary>排序偏好：品牌彩色标志优先，其次是常见 UI 图标集。</summary>
    private static readonly string[] PreferredPrefixes =
    {
        "logos", "devicon", "skill-icons", "simple-icons", "cib",
        "fluent-emoji-flat", "flat-color-icons", "noto",
        "fluent", "ph", "tabler", "mdi", "material-symbols", "ri", "solar",
    };

    public override string Id => "iconify";

    public override string Label => "Iconify 开源图标集";

    public override string Hint => "200+ 集合 · 品牌 logo、线框、扁平图标";

    public override string Format => "svg";

    public override async Task<List<OnlineIcon>> SearchAsync(string query, CancellationToken token)
    {
        var url = $"{ApiRoot}/search?query={Uri.EscapeDataString(query.Trim())}&limit=64";
        var json = await NetClient.Instance.GetStringAsync(url, token);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        // collections 里带 palette 标记：true = 彩色图标，false = 单色（可以换色）。
        var palettes = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (root.TryGetProperty("collections", out var collections) &&
            collections.ValueKind == JsonValueKind.Object)
        {
            foreach (var collection in collections.EnumerateObject())
            {
                palettes[collection.Name] =
                    collection.Value.TryGetProperty("palette", out var palette) &&
                    palette.ValueKind == JsonValueKind.True;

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
                SourceId = Id,
                SourceLabel = Label,
                Prefix = prefix,
                Name = name,
                Collection = names.TryGetValue(prefix, out var display) ? display : prefix,
                License = ReadLicense(collections, prefix),
                IsColor = palettes.TryGetValue(prefix, out var isColor) && isColor,
                Format = Format,
                DownloadUrl = $"{ApiRoot}/{prefix}.json?icons={Uri.EscapeDataString(name)}",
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

    /// <summary>批量取一组图标的 SVG 文本：一个 prefix 只发一个请求。</summary>
    public async Task<Dictionary<string, string>> FetchManyAsync(
        IReadOnlyList<OnlineIcon> icons,
        CancellationToken token)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in icons.GroupBy(i => i.Prefix, StringComparer.OrdinalIgnoreCase))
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

                    result[group.Key + ":" + entry.Name] =
                        $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width}\" height=\"{height}\" " +
                        $"viewBox=\"{left} {top} {width} {height}\">{markup}</svg>";
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // 某个集合取不到不影响其它集合。
                StartupDiagnostics.Write(ex);
            }
        }

        return result;
    }

    public override async Task<byte[]> FetchAsync(OnlineIcon icon, int size, CancellationToken token)
    {
        var batch = await FetchManyAsync(new[] { icon }, token);
        if (batch.TryGetValue(icon.Prefix + ":" + icon.Name, out var svg))
        {
            return System.Text.Encoding.UTF8.GetBytes(svg);
        }

        throw new InvalidOperationException($"图标集里已经没有「{icon.Prefix}:{icon.Name}」了。");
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
}

