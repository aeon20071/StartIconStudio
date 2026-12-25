using StartIconStudio.Models;

namespace StartIconStudio.Services.Ai;

/// <summary>一次「画 + 应用」的结果。</summary>
public sealed record AiIconResult(bool Success, string Message, string? PngPath, byte[]? Png);

/// <summary>
/// 把「风格预设 + 应用信息」拼成提示词，调接口出图，落盘成 PNG 后再走既有的 CustomizeService 落到 .lnk。
/// 画出来的图标和其它页拿到的一样进备份与还原，可以随时撤回。
/// </summary>
public static class AiIconService
{
    public static string BuildPrompt(StartApp app, IconStylePreset style)
    {
        var name = string.IsNullOrWhiteSpace(app.Name) ? app.OriginalName : app.Name;
        var english = Path.GetFileNameWithoutExtension(app.Target ?? string.Empty);
        var publisher = app.PublisherLabel;

        var subject = new System.Text.StringBuilder();
        subject.Append("Icon subject: the logo / emblem of the application \"").Append(name).Append('"');

        if (!string.IsNullOrWhiteSpace(english) &&
            !english.Contains(name, StringComparison.OrdinalIgnoreCase) &&
            english.Length <= 32)
        {
            subject.Append(" (English name: ").Append(english).Append(')');
        }

        if (!string.IsNullOrWhiteSpace(publisher) && publisher != PublisherResolver.Unknown)
        {
            subject.Append(", made by ").Append(publisher);
        }

        subject.Append('.');

        return style.Prompt + ". " + subject +
               " Square 1:1 canvas, subject centered with about 10% margin, bold silhouette that stays readable at 32 pixels, " +
               "professional app icon artwork, no text, no letters, no watermark, no device frame.";
    }

    /// <summary>画一张并用它替换该应用的图标。</summary>
    public static async Task<AiIconResult> DrawAndApplyAsync(
        StartApp app,
        IconStylePreset style,
        AiProfile profile,
        CancellationToken token)
    {
        var prompt = BuildPrompt(app, style);

        byte[] png;
        try
        {
            png = await AiImageClient.GenerateAsync(profile, prompt, style.Negative, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (AiException ex)
        {
            return new AiIconResult(false, ex.Message, null, null);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return new AiIconResult(false, "调用失败：" + ex.Message, null, null);
        }

        var path = SavePng(app, png, out var normalized);
        if (path is null)
        {
            return new AiIconResult(false, "图片保存失败（数据目录不可写？）", null, null);
        }

        try
        {
            var result = await Task.Run(
                () => StaRunner.Run(() => CustomizeService.Apply(
                    app,
                    null,
                    path,
                    AppSettings.Current.SelectedSizes,
                    AppSettings.Current.ContentScale)),
                token).ConfigureAwait(false);

            return result.Success
                ? new AiIconResult(true, result.Message, path, normalized)
                : new AiIconResult(false, result.Message, path, normalized);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return new AiIconResult(false, "应用失败：" + ex.Message, path, normalized);
        }
    }

    /// <summary>
    /// 落盘到 &lt;数据目录&gt;\ai\。同时把图缩到 512 见方的 PNG 供界面预览，
    /// 免得把 4MB 的原图直接塞进 Image 控件。
    /// </summary>
    private static string? SavePng(StartApp app, byte[] bytes, out byte[]? preview)
    {
        preview = null;

        try
        {
            var directory = Path.Combine(AppPaths.Root, "ai");
            Directory.CreateDirectory(directory);

            var safeId = new string(app.Id.Where(char.IsLetterOrDigit).Take(24).ToArray());
            var file = Path.Combine(
                directory,
                $"{DateTime.Now:yyyyMMdd-HHmmss}-{(safeId.Length == 0 ? "icon" : safeId)}.png");

            var decoded = ImagePipeline.DecodeBytes(bytes);
            if (decoded is not null)
            {
                var master = ImagePipeline.NormalizeContent(decoded);
                File.WriteAllBytes(file, ImagePipeline.EncodePng(master));
                preview = ImagePipeline.EncodePng(ImagePipeline.RenderSquare(master, 512));
                return file;
            }

            // 解码不了就按原样存，后面 CustomizeService 会给用户明确报错。
            File.WriteAllBytes(file, bytes);
            preview = bytes;
            return file;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return null;
        }
    }
}
