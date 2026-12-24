using System.Runtime.InteropServices;
using SkiaSharp;
using Svg.Skia;

namespace StartIconStudio.Services;

/// <summary>
/// 图像管线：解码（PNG/JPEG/BMP/GIF/WebP/ICO/SVG）→ 面积平均重采样 → 方形画布合成 → PNG 编码。
/// 全部像素以 32 位 BGRA、直通 alpha 表示，避免不同来源的 alpha 预乘差异导致边缘发黑。
/// </summary>
public static class ImagePipeline
{
    /// <summary>Windows 开始菜单 / 资源管理器的推荐图标尺寸（像素）。</summary>
    public static readonly int[] RecommendedSizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };

    public const int MasterSize = 1024;

    public static readonly string[] SupportedExtensions =
    {
        ".png", ".ico", ".svg", ".jpg", ".jpeg", ".bmp", ".gif", ".webp",
    };

    public static bool IsSvg(string path) =>
        Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase);

    /// <summary>把任意支持的格式解码为方形母版（透明背景，居中适配）。</summary>
    public static RasterImage? LoadMaster(string path, out string? error)
    {
        error = null;
        try
        {
            if (!File.Exists(path))
            {
                error = "文件不存在。";
                return null;
            }

            var ext = Path.GetExtension(path).ToLowerInvariant();
            RasterImage? raw;

            if (ext == ".svg")
            {
                raw = RenderSvg(path, MasterSize);
            }
            else if (ext == ".ico")
            {
                var bytes = File.ReadAllBytes(path);
                raw = IcoCodec.Decode(bytes, MasterSize);
            }
            else
            {
                raw = DecodeRaster(path);
            }

            if (raw is null || raw.Width <= 0 || raw.Height <= 0)
            {
                error = "无法解析该图片，请更换文件。";
                return null;
            }

            // 统一裁掉四周多余的透明留白，再按同一比例留边：
            // 不同来源的图标本来留白多少不一，裁齐之后看起来才差不多大。
            return NormalizeContent(raw);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            error = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// 按不透明像素的包围盒裁切，并让内容占据画布的 <paramref name="contentRatio"/>（默认 92%），
    /// 四周留出相等边距。全透明的图原样返回。
    /// </summary>
    public static RasterImage NormalizeContent(
        RasterImage source,
        byte alphaThreshold = 10,
        double contentRatio = 0.92)
    {
        if (source.Width <= 0 || source.Height <= 0 || source.Pixels.Length < 4)
        {
            return source;
        }

        var minX = int.MaxValue;
        var minY = int.MaxValue;
        var maxX = -1;
        var maxY = -1;

        for (var y = 0; y < source.Height; y++)
        {
            var row = y * source.Width * 4;
            for (var x = 0; x < source.Width; x++)
            {
                if (source.Pixels[row + x * 4 + 3] <= alphaThreshold)
                {
                    continue;
                }

                if (x < minX)
                {
                    minX = x;
                }

                if (x > maxX)
                {
                    maxX = x;
                }

                if (y < minY)
                {
                    minY = y;
                }

                maxY = y;
            }
        }

        if (maxX < minX || maxY < minY)
        {
            return source;
        }

        if (contentRatio is <= 0.2 or > 1)
        {
            contentRatio = 0.92;
        }

        var contentWidth = maxX - minX + 1;
        var contentHeight = maxY - minY + 1;
        var side = Math.Max(1, (int)Math.Ceiling(Math.Max(contentWidth, contentHeight) / contentRatio));

        var canvas = new RasterImage(side, side);

        // 以内容中心为画布中心，多出来的部分全是透明边距。
        var offsetX = (minX + maxX + 1) / 2 - side / 2;
        var offsetY = (minY + maxY + 1) / 2 - side / 2;

        for (var y = 0; y < contentHeight; y++)
        {
            var dy = minY + y - offsetY;
            if (dy < 0 || dy >= side)
            {
                continue;
            }

            var dx = minX - offsetX;
            if (dx < 0)
            {
                continue;
            }

            Buffer.BlockCopy(
                source.Pixels,
                (minY + y) * source.Width * 4 + minX * 4,
                canvas.Pixels,
                (dy * side + dx) * 4,
                contentWidth * 4);
        }

        return canvas;
    }

    private static RasterImage? DecodeRaster(string path)
    {
        using var data = SKData.Create(path);
        if (data is null)
        {
            return null;
        }

        using var bitmap = SKBitmap.Decode(data);
        if (bitmap is null || bitmap.Width == 0)
        {
            return null;
        }

        return ToStraight(bitmap);
    }

    /// <summary>解码内存中的 PNG / JPEG 等位图字节。</summary>
    public static RasterImage? DecodeBytes(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            using var data = SKData.Create(stream);
            if (data is null)
            {
                return null;
            }

            using var bitmap = SKBitmap.Decode(data);
            return bitmap is null ? null : ToStraight(bitmap);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return null;
        }
    }

    private static RasterImage? RenderSvg(string path, int size)
    {
        var svg = new SKSvg();
        svg.Load(path);
        return DrawSvg(svg, size);
    }

    /// <summary>
    /// 直接从 SVG 字节流渲染（在线图标缩略图用，避免为每张图写一个临时文件）。
    /// 解码失败返回 null，由调用方显示占位。
    /// </summary>
    public static RasterImage? RenderSvgBytes(byte[] svgBytes, int size)
    {
        if (svgBytes is null || svgBytes.Length == 0 || size <= 0)
        {
            return null;
        }

        try
        {
            using var stream = new MemoryStream(svgBytes, writable: false);
            var svg = new SKSvg();
            svg.Load(stream);
            return DrawSvg(svg, size);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return null;
        }
    }

    private static RasterImage? DrawSvg(SKSvg svg, int size)
    {
        var picture = svg.Picture;
        if (picture is null)
        {
            return null;
        }

        var bounds = picture.CullRect;
        var width = Math.Max(1f, bounds.Width);
        var height = Math.Max(1f, bounds.Height);

        using var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            var scale = Math.Min(size / width, size / height);
            canvas.Translate((size - width * scale) / 2f, (size - height * scale) / 2f);
            canvas.Scale(scale);
            canvas.Translate(-bounds.Left, -bounds.Top);
            canvas.DrawPicture(picture);
        }

        return ToStraight(bitmap);
    }

    /// <summary>把 Skia 位图转换为直通 alpha 的 BGRA 字节数组。</summary>
    internal static RasterImage ToStraight(SKBitmap bitmap)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var pixels = new byte[width * height * 4];

        var converted = false;
        try
        {
            var pixmap = bitmap.PeekPixels();
            if (pixmap is not null)
            {
                var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
                try
                {
                    converted = pixmap.ReadPixels(info, handle.AddrOfPinnedObject(), width * 4, 0, 0);
                }
                finally
                {
                    handle.Free();
                }
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }

        if (!converted)
        {
            // 兜底：直接取原始像素，再手工反预乘。
            var raw = bitmap.Bytes;
            var premultiplied = bitmap.AlphaType == SKAlphaType.Premul;
            var count = Math.Min(pixels.Length, raw.Length);
            Array.Copy(raw, pixels, count);
            if (premultiplied)
            {
                for (var i = 0; i + 3 < pixels.Length; i += 4)
                {
                    var a = pixels[i + 3];
                    if (a is > 0 and < 255)
                    {
                        pixels[i] = (byte)Math.Min(255, pixels[i] * 255 / a);
                        pixels[i + 1] = (byte)Math.Min(255, pixels[i + 1] * 255 / a);
                        pixels[i + 2] = (byte)Math.Min(255, pixels[i + 2] * 255 / a);
                    }
                }
            }
        }

        return new RasterImage(width, height, pixels);
    }

    /// <summary>按目标边长输出一个正方形图标（透明补边，可选内容安全区缩放）。</summary>
    public static RasterImage RenderSquare(RasterImage source, int size, double contentScale = 1.0)
    {
        if (contentScale is <= 0 or > 1)
        {
            contentScale = 1.0;
        }

        var inner = Math.Max(1, (int)Math.Round(size * contentScale));
        var scale = Math.Min((double)inner / source.Width, (double)inner / source.Height);
        var w = Math.Max(1, (int)Math.Round(source.Width * scale));
        var h = Math.Max(1, (int)Math.Round(source.Height * scale));

        var resized = source.Width == w && source.Height == h ? source : Resample(source, w, h);
        var canvas = new RasterImage(size, size);

        var offsetX = (size - w) / 2;
        var offsetY = (size - h) / 2;
        for (var y = 0; y < h; y++)
        {
            var dy = y + offsetY;
            if (dy < 0 || dy >= size)
            {
                continue;
            }

            Buffer.BlockCopy(
                resized.Pixels,
                y * w * 4,
                canvas.Pixels,
                (dy * size + offsetX) * 4,
                w * 4);
        }

        return canvas;
    }

    /// <summary>缩短时用面积平均（保细节、抗锯齿），放大时用双线性。</summary>
    public static RasterImage Resample(RasterImage source, int dstWidth, int dstHeight)
    {
        if (dstWidth <= 0 || dstHeight <= 0)
        {
            return new RasterImage(1, 1);
        }

        return dstWidth <= source.Width && dstHeight <= source.Height
            ? Downsample(source, dstWidth, dstHeight)
            : Bilinear(source, dstWidth, dstHeight);
    }

    private static RasterImage Downsample(RasterImage src, int dw, int dh)
    {
        var dst = new RasterImage(dw, dh);
        var sx = (double)src.Width / dw;
        var sy = (double)src.Height / dh;

        for (var y = 0; y < dh; y++)
        {
            var y0 = y * sy;
            var y1 = y0 + sy;
            var iy0 = Math.Max(0, (int)Math.Floor(y0));
            var iy1 = Math.Min(src.Height, (int)Math.Ceiling(y1));

            for (var x = 0; x < dw; x++)
            {
                var x0 = x * sx;
                var x1 = x0 + sx;
                var ix0 = Math.Max(0, (int)Math.Floor(x0));
                var ix1 = Math.Min(src.Width, (int)Math.Ceiling(x1));

                double wSum = 0, aSum = 0, bSum = 0, gSum = 0, rSum = 0;
                for (var yy = iy0; yy < iy1; yy++)
                {
                    var wy = Math.Min(y1, yy + 1) - Math.Max(y0, yy);
                    if (wy <= 0)
                    {
                        continue;
                    }

                    for (var xx = ix0; xx < ix1; xx++)
                    {
                        var wx = Math.Min(x1, xx + 1) - Math.Max(x0, xx);
                        if (wx <= 0)
                        {
                            continue;
                        }

                        var w = wx * wy;
                        var i = (yy * src.Width + xx) * 4;
                        var a = src.Pixels[i + 3] / 255.0;
                        wSum += w;
                        aSum += a * w;
                        bSum += src.Pixels[i] * a * w;
                        gSum += src.Pixels[i + 1] * a * w;
                        rSum += src.Pixels[i + 2] * a * w;
                    }
                }

                var di = (y * dw + x) * 4;
                if (wSum <= 0 || aSum <= 0)
                {
                    continue;
                }

                dst.Pixels[di] = Clamp(bSum / aSum);
                dst.Pixels[di + 1] = Clamp(gSum / aSum);
                dst.Pixels[di + 2] = Clamp(rSum / aSum);
                dst.Pixels[di + 3] = Clamp(aSum / wSum * 255.0);
            }
        }

        return dst;
    }

    private static RasterImage Bilinear(RasterImage src, int dw, int dh)
    {
        var dst = new RasterImage(dw, dh);
        for (var y = 0; y < dh; y++)
        {
            var fy = (y + 0.5) * src.Height / dh - 0.5;
            var y0 = (int)Math.Floor(fy);
            var ty = fy - y0;
            y0 = Math.Clamp(y0, 0, src.Height - 1);
            var y1 = Math.Clamp(y0 + 1, 0, src.Height - 1);

            for (var x = 0; x < dw; x++)
            {
                var fx = (x + 0.5) * src.Width / dw - 0.5;
                var x0 = (int)Math.Floor(fx);
                var tx = fx - x0;
                x0 = Math.Clamp(x0, 0, src.Width - 1);
                var x1 = Math.Clamp(x0 + 1, 0, src.Width - 1);

                double a = 0, b = 0, g = 0, r = 0;
                Accumulate(src, x0, y0, (1 - tx) * (1 - ty), ref a, ref b, ref g, ref r);
                Accumulate(src, x1, y0, tx * (1 - ty), ref a, ref b, ref g, ref r);
                Accumulate(src, x0, y1, (1 - tx) * ty, ref a, ref b, ref g, ref r);
                Accumulate(src, x1, y1, tx * ty, ref a, ref b, ref g, ref r);

                var di = (y * dw + x) * 4;
                if (a <= 0)
                {
                    continue;
                }

                dst.Pixels[di] = Clamp(b / a);
                dst.Pixels[di + 1] = Clamp(g / a);
                dst.Pixels[di + 2] = Clamp(r / a);
                dst.Pixels[di + 3] = Clamp(a);
            }
        }

        return dst;
    }

    private static void Accumulate(
        RasterImage src, int x, int y, double weight,
        ref double a, ref double b, ref double g, ref double r)
    {
        var i = (y * src.Width + x) * 4;
        var pa = src.Pixels[i + 3] / 255.0;
        a += pa * weight;
        b += src.Pixels[i] * pa * weight;
        g += src.Pixels[i + 1] * pa * weight;
        r += src.Pixels[i + 2] * pa * weight;
    }

    private static byte Clamp(double value) =>
        value <= 0 ? (byte)0 : value >= 255 ? (byte)255 : (byte)Math.Round(value);

    /// <summary>编码为 PNG（预乘后交给 Skia）。</summary>
    public static byte[] EncodePng(RasterImage image)
    {
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var pixels = new byte[image.Pixels.Length];
        for (var i = 0; i + 3 < image.Pixels.Length; i += 4)
        {
            var a = image.Pixels[i + 3];
            pixels[i] = (byte)(image.Pixels[i] * a / 255);
            pixels[i + 1] = (byte)(image.Pixels[i + 1] * a / 255);
            pixels[i + 2] = (byte)(image.Pixels[i + 2] * a / 255);
            pixels[i + 3] = a;
        }

        using var bitmap = new SKBitmap(info);
        var target = bitmap.GetPixels();
        if (target == IntPtr.Zero)
        {
            return Array.Empty<byte>();
        }

        Marshal.Copy(pixels, 0, target, pixels.Length);
        using var skImage = SKImage.FromBitmap(bitmap);
        using var data = skImage.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>按推荐尺寸批量生成 ICO 字节流。</summary>
    public static byte[] BuildIco(RasterImage master, IEnumerable<int> sizes, double contentScale = 1.0)
    {
        var frames = sizes
            .Where(s => s is > 0 and <= 256)
            .Distinct()
            .OrderBy(s => s)
            .Select(s => EncodePng(RenderSquare(master, s, contentScale)))
            .ToList();

        return IcoCodec.Build(frames);
    }
}
