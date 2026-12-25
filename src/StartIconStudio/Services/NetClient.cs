using System.Net;
using System.Net.Http;
using Microsoft.Win32;

namespace StartIconStudio.Services;

/// <summary>
/// 所有联网请求共用的 HttpClient。
/// 关键点：.NET 的 HttpClient 默认只认环境变量代理，完全不看 Windows 的“Internet 选项”，
/// 所以在必须走系统代理的网络里（例如 127.0.0.1:10081）会全部超时。
/// 这里先读环境变量，再读注册表里的 WinINET 配置，两边都没有才直连。
/// </summary>
public static class NetClient
{
    private static readonly Lazy<HttpClient> LazyClient = new(Create, LazyThreadSafetyMode.ExecutionAndPublication);

    public static HttpClient Instance => LazyClient.Value;

    /// <summary>当前探测到的代理地址；直连时为 null。</summary>
    public static Uri? CurrentProxy => DetectProxy();

    private static HttpClient Create()
    {
        var client = CreateClient(TimeSpan.FromSeconds(25));
        return client;
    }

    /// <summary>
    /// 另建一个超时更长的客户端。制图接口（尤其本地 SD）一张图要几十秒，
    /// 用默认 25 秒的实例会直接超时。
    /// </summary>
    public static HttpClient CreateClient(TimeSpan timeout)
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };

        var proxy = DetectProxy();
        if (proxy is not null)
        {
            handler.Proxy = new WebProxy(proxy);
            handler.UseProxy = true;
        }

        var client = new HttpClient(handler) { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("StartIconStudio/1.2");
        client.DefaultRequestHeaders.Accept.ParseAdd("*/*");
        return client;
    }

    private static Uri? DetectProxy()
    {
        var fromEnvironment = ReadProxy(
            Environment.GetEnvironmentVariable("HTTPS_PROXY") ??
            Environment.GetEnvironmentVariable("https_proxy") ??
            Environment.GetEnvironmentVariable("HTTP_PROXY") ??
            Environment.GetEnvironmentVariable("http_proxy"));

        if (fromEnvironment is not null)
        {
            return fromEnvironment;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Internet Settings");

            if (key?.GetValue("ProxyEnable") is not int enabled || enabled == 0)
            {
                return null;
            }

            if (key.GetValue("ProxyServer") is not string server || string.IsNullOrWhiteSpace(server))
            {
                return null;
            }

            // 可能是 "127.0.0.1:10081"，也可能是 "http=host:8080;https=host:8443"
            if (server.Contains('='))
            {
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var part in server.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var pair = part.Split('=', 2);
                    if (pair.Length == 2)
                    {
                        map[pair[0].Trim()] = pair[1].Trim();
                    }
                }

                if (map.TryGetValue("https", out var https))
                {
                    return ReadProxy(https);
                }

                if (map.TryGetValue("http", out var http))
                {
                    return ReadProxy(http);
                }

                return null;
            }

            return ReadProxy(server);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return null;
        }
    }

    private static Uri? ReadProxy(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = value.Trim();
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "http://" + text;
        }

        return Uri.TryCreate(text, UriKind.Absolute, out var uri) ? uri : null;
    }
}
