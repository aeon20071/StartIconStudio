using System.Threading;

namespace StartIconStudio.Services.IconSources;

/// <summary>
/// GitHub 仓库素材的多路 CDN。
/// cdn.jsdelivr.net 在国内不少宽带上会被直接重置（TLS 握手后连接被断），
/// 而同源的 fastly / gcore / testingcf / jsd.onmicrosoft.cn 镜像都能通，
/// 所以这里把镜像排成一个候选列表，按「上次成功的镜像优先」逐个试，
/// 避免一个域名不可达就让整个源一条结果都出不来。
/// </summary>
internal static class GhCdn
{
    private static readonly string[] Hosts =
    {
        "fastly.jsdelivr.net",
        "gcore.jsdelivr.net",
        "testingcf.jsdelivr.net",
        "jsd.onmicrosoft.cn",
        "cdn.jsdelivr.net",
    };

    /// <summary>上一次取图成功的镜像下标，下次优先用它。</summary>
    private static int _preferred;

    /// <summary>一条仓库内文件的候选地址：镜像们 + raw 兜底。</summary>
    public static IReadOnlyList<string> GhUrls(string repo, string branch, string path)
    {
        var start = Volatile.Read(ref _preferred);
        var list = new List<string>(Hosts.Length + 1);
        for (var i = 0; i < Hosts.Length; i++)
        {
            list.Add($"https://{Hosts[(start + i) % Hosts.Length]}/gh/{repo}@{branch}/{path}");
        }

        list.Add($"https://raw.githubusercontent.com/{repo}/{branch}/{path}");
        return list;
    }

    /// <summary>按顺序试这些地址，返回第一个真正拿到内容的结果。</summary>
    public static async Task<byte[]> GetFirstAsync(IEnumerable<string> urls, CancellationToken token)
    {
        Exception? last = null;
        foreach (var url in urls)
        {
            try
            {
                var bytes = await NetClient.Instance.GetByteArrayAsync(url, token).ConfigureAwait(false);
                if (bytes.Length == 0 || LooksLikeHtml(bytes))
                {
                    throw new InvalidOperationException("这个文件取回来不是图标。");
                }

                MarkWorking(url);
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

    /// <summary>记住能用的镜像，下次少试几次。</summary>
    public static void MarkWorking(string url)
    {
        for (var i = 0; i < Hosts.Length; i++)
        {
            if (url.Contains(Hosts[i], StringComparison.OrdinalIgnoreCase))
            {
                Volatile.Write(ref _preferred, i);
                return;
            }
        }
    }

    /// <summary>有些 CDN 对不存在的路径返回的是错误页而不是 404，这里挡一下。</summary>
    public static bool LooksLikeHtml(byte[] bytes)
    {
        if (bytes.Length < 16 || bytes[0] != (byte)'<')
        {
            return false;
        }

        var head = System.Text.Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 200));
        return head.Contains("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) ||
               head.Contains("<html", StringComparison.OrdinalIgnoreCase);
    }
}
