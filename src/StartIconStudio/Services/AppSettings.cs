using System.Text.Json;
using System.Text.Json.Serialization;

namespace StartIconStudio.Services;

/// <summary>
/// 轻量本地设置（非打包应用无法使用 ApplicationData，落到本地 JSON）。
/// 文件固定在引导目录：数据目录本身可以被换掉，设置不能跟着走丢。
/// </summary>
public sealed class AppSettings
{
    private static AppSettings? _current;

    public static AppSettings Current => _current ??= Load();

    /// <summary>0 = 跟随系统，1 = 浅色，2 = 深色。</summary>
    public int Theme { get; set; }

    /// <summary>是否在列表中保留“卸载 / 帮助 / 说明”等辅助项。</summary>
    public bool IncludeAuxiliary { get; set; }

    /// <summary>生成图标时内容缩放（安全区），1.0 表示铺满。</summary>
    public double ContentScale { get; set; } = 1.0;

    public List<int> SelectedSizes { get; set; } = new(ImagePipeline.RecommendedSizes);

    /// <summary>自定义数据目录；null 表示用默认目录。</summary>
    public string? DataRoot { get; set; }

    /// <summary>上次使用的图标包路径，下次打开图标包页时自动载入。</summary>
    public string? LastIconPack { get; set; }

    /// <summary>macOSicons 官方 API 的 Key（免费账户自带，50 次/月）；为空表示不启用该源。</summary>
    public string? MacOsIconsApiKey { get; set; }

    /// <summary>是否把 macOSicons 放进在线查找的来源列表（关掉后省额度，其它源照常）。</summary>
    public bool MacOsIconsEnabled { get; set; } = true;

    /// <summary>当前使用的 AI 制图服务商 id（见 <see cref="Ai.AiProviders"/>）。</summary>
    public string AiProvider { get; set; } = Ai.AiProviders.OpenAi;

    /// <summary>每个服务商各自的地址 / Key / 模型，切换服务商时不用重填。</summary>
    public Dictionary<string, Ai.AiSavedProfile>? AiProfiles { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>上次用的风格预设 id。</summary>
    public string AiStyle { get; set; } = Ai.IconStyles.Fluent2;

    /// <summary>上次窗口宽度（物理像素），0 表示用默认尺寸。</summary>
    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }

    public bool WindowMaximized { get; set; }

    /// <summary>启动时先把设置读出来，再据 DataRoot 切换数据目录，最后才加载 state.json。</summary>
    public static void Initialize()
    {
        var settings = Current;
        if (!string.IsNullOrWhiteSpace(settings.DataRoot) &&
            !string.Equals(settings.DataRoot, AppPaths.DefaultRoot, StringComparison.OrdinalIgnoreCase))
        {
            AppPaths.SetRoot(settings.DataRoot);
        }
        else
        {
            AppPaths.EnsureDirectories();
        }
    }

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsPath))
            {
                var json = File.ReadAllText(AppPaths.SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded is not null)
                {
                    if (loaded.SelectedSizes.Count == 0)
                    {
                        loaded.SelectedSizes = new List<int>(ImagePipeline.RecommendedSizes);
                    }

                    if (loaded.ContentScale is <= 0 or > 1)
                    {
                        loaded.ContentScale = 1.0;
                    }

                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }

        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Bootstrap);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions
            {
                WriteIndented = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            });
            File.WriteAllText(AppPaths.SettingsPath, json);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }
}
