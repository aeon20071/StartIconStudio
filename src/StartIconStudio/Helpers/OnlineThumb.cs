using StartIconStudio.Models;
using StartIconStudio.Services;

namespace StartIconStudio.Helpers;

/// <summary>
/// 在线图标缩略图的渲染：编辑对话框里的面板和「在线图标」页共用。
/// 走的是和最终生成图标完全一样的流程（光栅化 → 裁白边 → 缩到 96），
/// 所以列表里看到的比例就是落到开始菜单后的比例。
/// </summary>
public static class OnlineThumb
{
    /// <summary>缩略图边长（像素）。瓦片里的显示尺寸是 30，留大一点给高 DPI。</summary>
    public const int Size = 96;

    public static (byte[]? Png, bool Blank) Render(OnlineIcon icon, byte[] bytes, string ink)
    {
        RasterImage? raster;

        if (icon.Format == "svg" || LooksLikeSvg(bytes))
        {
            var text = System.Text.Encoding.UTF8.GetString(bytes);

            // 单色图标按当前主题的正文色渲染，不然深色主题下一片黑、看不出来。
            var markup = icon.IsColor ? text : IconSearchService.ApplyColor(text, ink);
            raster = ImagePipeline.RenderSvgBytes(System.Text.Encoding.UTF8.GetBytes(markup), 256);
        }
        else
        {
            raster = ImagePipeline.DecodeBytes(bytes);
        }

        if (raster is null)
        {
            return (null, false);
        }

        if (IsNearlyBlank(raster))
        {
            return (null, true);
        }

        var normalized = ImagePipeline.NormalizeContent(raster);
        return (ImagePipeline.EncodePng(ImagePipeline.RenderSquare(normalized, Size)), false);
    }

    /// <summary>有内容的像素不到 1% 就当作空白（BGRA，alpha 在每像素第 4 字节）。</summary>
    public static bool IsNearlyBlank(RasterImage image)
    {
        var pixels = image.Pixels;
        var visible = 0;
        var total = image.Width * image.Height;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] > 24)
            {
                visible++;
            }
        }

        return total == 0 || visible * 100 < total;
    }

    public static bool LooksLikeSvg(byte[] bytes)
    {
        foreach (var b in bytes.AsSpan(0, Math.Min(bytes.Length, 512)))
        {
            if (b is (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t' or 0xEF or 0xBB or 0xBF)
            {
                continue;
            }

            return b == (byte)'<';
        }

        return false;
    }
}
