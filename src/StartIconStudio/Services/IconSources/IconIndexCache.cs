using System.Text.Json;

namespace StartIconStudio.Services.IconSources;

/// <summary>
/// 仓库图标清单的落盘缓存（cache/index/{源 id}.json，格式 {"repo","updatedAt","names"}）。
/// 几千到上万条文件名只下载一次，7 天过期后后台静默换新。
/// </summary>
internal static class IconIndexCache
{
    public static string PathFor(string id) =>
        Path.Combine(AppPaths.CacheDirectory, "index", id + ".json");

    public static bool IsStale(string id)
    {
        try
        {
            var path = PathFor(id);
            return File.Exists(path) &&
                   DateTimeOffset.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromDays(7);
        }
        catch
        {
            return false;
        }
    }

    public static async Task<List<string>?> TryReadAsync(string id, CancellationToken token)
    {
        try
        {
            var path = PathFor(id);
            if (!File.Exists(path))
            {
                return null;
            }

            await using var stream = File.OpenRead(path);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
            if (!document.RootElement.TryGetProperty("names", out var names) ||
                names.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var list = new List<string>(names.GetArrayLength());
            foreach (var item in names.EnumerateArray())
            {
                var raw = item.GetString();
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    list.Add(raw);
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

    public static async Task WriteAsync(
        string id,
        string repo,
        IReadOnlyList<string> names,
        CancellationToken token)
    {
        try
        {
            var path = PathFor(id);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            await using var stream = File.Create(path);
            using var writer = new Utf8JsonWriter(stream);
            writer.WriteStartObject();
            writer.WriteString("repo", repo);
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
}
