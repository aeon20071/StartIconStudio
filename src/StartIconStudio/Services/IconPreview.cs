using StartIconStudio.Models;

namespace StartIconStudio.Services;

public static class IconPreview
{
    /// <summary>解析条目“当前应显示”的图标 PNG 字节。自定义图标优先。</summary>
    public static byte[]? Resolve(StartApp app, int size = 64)
    {
        try
        {
            if (!string.IsNullOrEmpty(app.CustomIconPath) && File.Exists(app.CustomIconPath))
            {
                var frame = IcoCodec.Decode(File.ReadAllBytes(app.CustomIconPath), size);
                if (frame is not null)
                {
                    return ImagePipeline.EncodePng(ImagePipeline.RenderSquare(frame, size));
                }
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }

        return app.Kind == AppKind.Desktop
            ? IconExtractor.ExtractPng(app.LnkPath ?? app.Target, size)
            : IconExtractor.ExtractPng($"shell:AppsFolder\\{app.Aumid}", size);
    }
}
