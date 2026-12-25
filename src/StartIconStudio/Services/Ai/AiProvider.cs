namespace StartIconStudio.Services.Ai;

/// <summary>各家制图接口的协议差异只有三种，客户端按这三种分派。</summary>
public enum AiProtocol
{
    /// <summary>OpenAI 的 /images/generations 形状（OpenAI 官方、硅基流动、各类兼容网关）。</summary>
    OpenAiCompatible,

    /// <summary>Stability AI 的 v2beta stable-image/generate（multipart，直接回图片字节）。</summary>
    Stability,

    /// <summary>本地 Stable Diffusion WebUI（AUTOMATIC1111 / Forge）的 /sdapi/v1/txt2img。</summary>
    LocalStableDiffusion,
}

/// <summary>一个可选的服务商：默认地址、默认模型、是否需要 Key。</summary>
public sealed record AiProviderInfo(
    string Id,
    string Label,
    string Hint,
    AiProtocol Protocol,
    string DefaultBaseUrl,
    string DefaultModel,
    string[] Models,
    bool NeedsKey);

/// <summary>解析后的实际调用参数（设置里填了什么就用什么，没填就用服务商默认值）。</summary>
public sealed record AiProfile(
    AiProviderInfo Provider,
    string BaseUrl,
    string ApiKey,
    string Model)
{
    public AiProtocol Protocol => Provider.Protocol;

    public bool HasKey => ApiKey.Length > 0 || !Provider.NeedsKey;

    public bool IsConfigured =>
        BaseUrl.Length > 0 && HasKey && Model.Length > 0;
}

public static class AiProviders
{
    public const string OpenAi = "openai";
    public const string Compatible = "compatible";
    public const string SiliconFlow = "siliconflow";
    public const string Stability = "stability";
    public const string LocalSd = "local-sd";

    public static readonly AiProviderInfo[] All =
    {
        new(
            OpenAi,
            "OpenAI 官方",
            "gpt-image-1 / DALL·E 3，需要 OpenAI 的 API Key",
            AiProtocol.OpenAiCompatible,
            "https://api.openai.com/v1",
            "gpt-image-1",
            new[] { "gpt-image-1", "dall-e-3" },
            true),
        new(
            SiliconFlow,
            "硅基流动 SiliconFlow",
            "国内直连，Kolors / Qwen-Image 等模型，便宜",
            AiProtocol.OpenAiCompatible,
            "https://api.siliconflow.cn/v1",
            "Kwai-Kolors/Kolors",
            new[] { "Kwai-Kolors/Kolors", "Qwen/Qwen-Image", "stabilityai/stable-diffusion-3-5-large" },
            true),
        new(
            Compatible,
            "OpenAI 兼容网关",
            "任何兼容 /v1/images/generations 的服务：自建网关、Azure 代理、其他云厂商",
            AiProtocol.OpenAiCompatible,
            "",
            "",
            Array.Empty<string>(),
            true),
        new(
            Stability,
            "Stability AI",
            "SD 3.5 / Core，质量高，按张计费",
            AiProtocol.Stability,
            "https://api.stability.ai",
            "core",
            new[] { "core", "sd3" },
            true),
        new(
            LocalSd,
            "本地 Stable Diffusion WebUI",
            "本机跑的 A1111 / Forge，启动时加 --api，免 Key、免联网",
            AiProtocol.LocalStableDiffusion,
            "http://127.0.0.1:7860",
            "sd",
            new[] { "sd" },
            false),
    };

    public static AiProviderInfo ById(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    /// <summary>某个服务商在设置里存下来的地址 / Key / 模型（没填过就是空）。</summary>
    public static AiSavedProfile Saved(string providerId)
    {
        var settings = AppSettings.Current;
        settings.AiProfiles ??= new Dictionary<string, AiSavedProfile>(StringComparer.OrdinalIgnoreCase);
        return settings.AiProfiles.TryGetValue(providerId, out var saved) && saved is not null
            ? saved
            : new AiSavedProfile();
    }

    public static void Store(string providerId, AiSavedProfile profile)
    {
        var settings = AppSettings.Current;
        settings.AiProfiles ??= new Dictionary<string, AiSavedProfile>(StringComparer.OrdinalIgnoreCase);
        settings.AiProfiles[providerId] = profile;
    }

    /// <summary>按服务商 id + 已保存的值，补上默认值后得到能直接调用的 profile。</summary>
    public static AiProfile Resolve(string? providerId)
    {
        var provider = ById(providerId);
        var saved = Saved(provider.Id);

        var url = string.IsNullOrWhiteSpace(saved.BaseUrl) ? provider.DefaultBaseUrl : saved.BaseUrl.Trim();
        var key = string.IsNullOrWhiteSpace(saved.ApiKey) ? string.Empty : saved.ApiKey.Trim();
        var model = string.IsNullOrWhiteSpace(saved.Model) ? provider.DefaultModel : saved.Model.Trim();

        return new AiProfile(provider, url.TrimEnd('/'), key, model);
    }

    /// <summary>当前选中的服务商。</summary>
    public static AiProfile Current() => Resolve(AppSettings.Current.AiProvider);
}

/// <summary>设置里落盘的一条服务商配置。</summary>
public sealed class AiSavedProfile
{
    public string? BaseUrl { get; set; }

    public string? ApiKey { get; set; }

    public string? Model { get; set; }
}
