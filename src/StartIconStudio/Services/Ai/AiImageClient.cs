using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace StartIconStudio.Services.Ai;

/// <summary>制图失败时抛的异常，Message 直接拿去给用户看。</summary>
public sealed class AiException : Exception
{
    public AiException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

/// <summary>
/// 制图接口客户端：三种协议（OpenAI 兼容 / Stability / 本地 SD WebUI）都收成「给提示词，回 PNG 字节」。
/// </summary>
public static class AiImageClient
{
    private static readonly Lazy<HttpClient> Lazy = new(
        () => NetClient.CreateClient(TimeSpan.FromMinutes(5)),
        LazyThreadSafetyMode.ExecutionAndPublication);

    private static HttpClient Http => Lazy.Value;

    /// <summary>生成一张 1024 见方的图，返回图片字节（PNG 或 JPEG，调用方用 Skia 解码）。</summary>
    public static async Task<byte[]> GenerateAsync(
        AiProfile profile,
        string prompt,
        string negativePrompt,
        CancellationToken token)
    {
        if (!profile.IsConfigured)
        {
            throw new AiException("还没配置 AI 服务：先到「设置 → AI 制图」里选服务商并填好地址与 Key。");
        }

        return profile.Protocol switch
        {
            AiProtocol.OpenAiCompatible => await GenerateOpenAiAsync(profile, prompt, token).ConfigureAwait(false),
            AiProtocol.Stability => await GenerateStabilityAsync(profile, prompt, negativePrompt, token).ConfigureAwait(false),
            AiProtocol.LocalStableDiffusion => await GenerateLocalSdAsync(profile, prompt, negativePrompt, token).ConfigureAwait(false),
            _ => throw new AiException("不支持的服务协议。"),
        };
    }

    /// <summary>只握手不下单：验证地址 / Key / 模型是否可用，不消耗生成额度。</summary>
    public static async Task<string> TestAsync(AiProfile profile, CancellationToken token)
    {
        if (profile.BaseUrl.Length == 0)
        {
            throw new AiException("Base URL 是空的。");
        }

        switch (profile.Protocol)
        {
            case AiProtocol.LocalStableDiffusion:
            {
                using var response = await Http
                    .GetAsync($"{profile.BaseUrl}/sdapi/v1/options", token)
                    .ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new AiException($"本地接口返回 HTTP {(int)response.StatusCode}，确认 WebUI 已经带 --api 启动。");
                }

                return "本地 WebUI 可访问。";
            }

            case AiProtocol.Stability:
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Get,
                    $"{profile.BaseUrl}/v1/user/account");
                request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {profile.ApiKey}");
                using var response = await Http.SendAsync(request, token).ConfigureAwait(false);
                if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                {
                    throw new AiException("Key 没通过校验（401/403）。");
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new AiException($"接口返回 HTTP {(int)response.StatusCode}。");
                }

                return "Key 可用。";
            }

            default:
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"{profile.BaseUrl}/models");
                if (profile.ApiKey.Length > 0)
                {
                    request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {profile.ApiKey}");
                }

                using var response = await Http.SendAsync(request, token).ConfigureAwait(false);
                if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                {
                    throw new AiException("Key 没通过校验（401/403）。");
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new AiException(
                        $"接口返回 HTTP {(int)response.StatusCode}；有的网关不开放 /models，可跳过测试直接生成。");
                }

                return "地址与 Key 可用。";
            }
        }
    }

    private static async Task<byte[]> GenerateOpenAiAsync(AiProfile profile, string prompt, CancellationToken token)
    {
        var payload = new Dictionary<string, object>
        {
            ["model"] = profile.Model,
            ["prompt"] = prompt,
            ["n"] = 1,
            ["size"] = "1024x1024",
        };

        // DALL·E 需要显式要 b64；gpt-image-1 与多数兼容网关默认就回 b64 或 url，多传会报“未知参数”。
        if (profile.Model.StartsWith("dall-e", StringComparison.OrdinalIgnoreCase))
        {
            payload["response_format"] = "b64_json";
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{profile.BaseUrl}/images/generations");
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {profile.ApiKey}");
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload),
            Encoding.UTF8,
            "application/json");

        using var response = await Http.SendAsync(request, token).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new AiException(Explain(response, body));
        }

        using var document = JsonDocument.Parse(body);
        if (TryExtractImage(document.RootElement, out var base64, out var url))
        {
            if (!string.IsNullOrEmpty(base64))
            {
                return Convert.FromBase64String(base64);
            }

            if (!string.IsNullOrEmpty(url))
            {
                return await DownloadAsync(url, token).ConfigureAwait(false);
            }
        }

        throw new AiException("接口没有返回图片：" + Trim(body));
    }

    private static async Task<byte[]> GenerateStabilityAsync(
        AiProfile profile,
        string prompt,
        string negativePrompt,
        CancellationToken token)
    {
        var model = profile.Model.Length == 0 ? "core" : profile.Model;
        var endpoint = $"{profile.BaseUrl}/v2beta/stable-image/generate/{model}";

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(prompt), "prompt");
        form.Add(new StringContent("1:1"), "aspect_ratio");
        form.Add(new StringContent("png"), "output_format");
        if (negativePrompt.Length > 0)
        {
            form.Add(new StringContent(negativePrompt), "negative_prompt");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {profile.ApiKey}");
        request.Headers.TryAddWithoutValidation("Accept", "image/*");
        request.Content = form;

        using var response = await Http.SendAsync(request, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            throw new AiException(Explain(response, text));
        }

        return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
    }

    private static async Task<byte[]> GenerateLocalSdAsync(
        AiProfile profile,
        string prompt,
        string negativePrompt,
        CancellationToken token)
    {
        var payload = new Dictionary<string, object>
        {
            ["prompt"] = prompt,
            ["negative_prompt"] = negativePrompt,
            ["steps"] = 28,
            ["cfg_scale"] = 6.5,
            ["width"] = 1024,
            ["height"] = 1024,
            ["sampler_name"] = "DPM++ 2M",
        };

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{profile.BaseUrl}/sdapi/v1/txt2img");
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload),
            Encoding.UTF8,
            "application/json");

        using var response = await Http.SendAsync(request, token).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new AiException(Explain(response, body));
        }

        using var document = JsonDocument.Parse(body);
        if (document.RootElement.TryGetProperty("images", out var images) &&
            images.ValueKind == JsonValueKind.Array &&
            images.GetArrayLength() > 0)
        {
            var value = images[0].GetString();
            if (!string.IsNullOrWhiteSpace(value))
            {
                var comma = value.IndexOf(',');
                var payloadText = value.StartsWith("data:", StringComparison.Ordinal) && comma > 0
                    ? value[(comma + 1)..]
                    : value;
                return Convert.FromBase64String(payloadText);
            }
        }

        throw new AiException("本地 WebUI 没有返回图片（检查模型是否已加载）。");
    }

    private static async Task<byte[]> DownloadAsync(string url, CancellationToken token)
    {
        using var response = await Http.GetAsync(url, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new AiException($"图片下载失败：HTTP {(int)response.StatusCode}");
        }

        return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
    }

    /// <summary>在任意形状的 JSON 里找 b64_json / url（各家字段层级都不一样，统一递归找）。</summary>
    private static bool TryExtractImage(JsonElement element, out string? base64, out string? url)
    {
        base64 = null;
        url = null;

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Value.ValueKind != JsonValueKind.String)
                    {
                        if (TryExtractImage(property.Value, out base64, out url))
                        {
                            return true;
                        }

                        continue;
                    }

                    var text = property.Value.GetString();
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        continue;
                    }

                    if (property.NameEquals("b64_json") || property.NameEquals("b64") ||
                        property.NameEquals("image") || property.NameEquals("image_base64"))
                    {
                        base64 = NormalizeBase64(text);
                        if (base64.Length > 0)
                        {
                            return true;
                        }
                    }
                    else if (property.NameEquals("url") || property.NameEquals("image_url"))
                    {
                        url = text;
                        return true;
                    }
                }

                return false;

            case JsonValueKind.Array:
                foreach (var child in element.EnumerateArray())
                {
                    if (TryExtractImage(child, out base64, out url))
                    {
                        return true;
                    }
                }

                return false;

            default:
                return false;
        }
    }

    private static string NormalizeBase64(string text)
    {
        var comma = text.IndexOf(',');
        if (text.StartsWith("data:", StringComparison.Ordinal) && comma > 0)
        {
            return text[(comma + 1)..];
        }

        // 有的网关把 base64 当成普通字符串回，这里只做长度校验，避免把普通文本当图片。
        return text.Length > 256 ? text : string.Empty;
    }

    private static string Explain(HttpResponseMessage response, string body)
    {
        var code = (int)response.StatusCode;
        var reason = response.ReasonPhrase ?? string.Empty;

        var hint = response.StatusCode switch
        {
            System.Net.HttpStatusCode.Unauthorized => "Key 不对或没带上",
            System.Net.HttpStatusCode.Forbidden => "这个 Key 没有该模型的权限，或被地区限制",
            System.Net.HttpStatusCode.NotFound => "模型名或地址不对（404）",
            System.Net.HttpStatusCode.TooManyRequests => "触发限流 / 额度不足",
            System.Net.HttpStatusCode.BadRequest => "请求被拒（通常是模型名或参数不支持）",
            _ => code >= 500 ? "服务端错误，稍后重试" : "请求失败",
        };

        var detail = Trim(body);
        return $"HTTP {code} {reason}：{hint}。{detail}";
    }

    private static string Trim(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return string.Empty;
        }

        var text = body.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length <= 220 ? text : text[..220] + "…";
    }
}
