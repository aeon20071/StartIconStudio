namespace StartIconStudio.Services;

/// <summary>
/// 极简 ICO 编解码器。写出时统一使用 PNG 压缩帧（Windows Vista 起完整支持），
/// 保证 alpha 通道与高分辨率尺寸的还原度；读取时兼容 PNG 帧与经典 DIB 帧。
/// </summary>
public static class IcoCodec
{
    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    public static bool LooksLikeIco(byte[] data) =>
        data.Length >= 6 && data[0] == 0 && data[1] == 0 && data[2] == 1 && data[3] == 0;

    public static byte[] Build(IReadOnlyList<byte[]> pngFrames)
    {
        if (pngFrames.Count == 0)
        {
            throw new ArgumentException("至少需要一帧图标。", nameof(pngFrames));
        }

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)pngFrames.Count);

        var offset = 6 + 16 * pngFrames.Count;
        foreach (var frame in pngFrames)
        {
            var (width, height) = ReadPngSize(frame);
            writer.Write((byte)(width >= 256 ? 0 : width));
            writer.Write((byte)(height >= 256 ? 0 : height));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(frame.Length);
            writer.Write(offset);
            offset += frame.Length;
        }

        foreach (var frame in pngFrames)
        {
            writer.Write(frame);
        }

        writer.Flush();
        return stream.ToArray();
    }

    private static (int Width, int Height) ReadPngSize(byte[] png)
    {
        // PNG: 8 字节签名 + 4 字节长度 + "IHDR" + 4 字节宽 + 4 字节高（大端）
        if (png.Length < 24)
        {
            return (256, 256);
        }

        var width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        var height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        return (width, height);
    }

    /// <summary>从 ICO 中挑出最接近目标尺寸的一帧并解码为直通 alpha 的 BGRA。</summary>
    public static RasterImage? Decode(byte[] data, int preferredSize)
    {
        if (!LooksLikeIco(data))
        {
            return null;
        }

        var count = BitConverter.ToUInt16(data, 4);
        if (count == 0)
        {
            return null;
        }

        var best = -1;
        var bestSize = int.MaxValue;
        var bestFallback = -1;
        var fallbackSize = -1;

        for (var i = 0; i < count; i++)
        {
            var entry = 6 + i * 16;
            if (entry + 16 > data.Length)
            {
                break;
            }

            var w = data[entry] == 0 ? 256 : data[entry];
            var h = data[entry + 1] == 0 ? 256 : data[entry + 1];
            var size = Math.Max(w, h);

            if (size >= preferredSize && size < bestSize)
            {
                bestSize = size;
                best = i;
            }

            if (size > fallbackSize)
            {
                fallbackSize = size;
                bestFallback = i;
            }
        }

        var index = best >= 0 ? best : bestFallback;
        if (index < 0)
        {
            return null;
        }

        var offset = 6 + index * 16;
        var bytesInRes = BitConverter.ToInt32(data, offset + 8);
        var imageOffset = BitConverter.ToInt32(data, offset + 12);
        if (imageOffset <= 0 || bytesInRes <= 0 || imageOffset + bytesInRes > data.Length)
        {
            return null;
        }

        var payload = new byte[bytesInRes];
        Array.Copy(data, imageOffset, payload, 0, bytesInRes);

        if (payload.Length >= 8 && payload[0] == PngSignature[0] && payload[1] == PngSignature[1])
        {
            using var skData = SkiaSharp.SKData.Create(new MemoryStream(payload));
            using var bitmap = SkiaSharp.SKBitmap.Decode(skData);
            return bitmap is null ? null : ImagePipeline.ToStraight(bitmap);
        }

        return DecodeDib(payload);
    }

    private static RasterImage? DecodeDib(byte[] payload)
    {
        if (payload.Length < 40)
        {
            return null;
        }

        var headerSize = BitConverter.ToInt32(payload, 0);
        var width = BitConverter.ToInt32(payload, 4);
        var doubleHeight = BitConverter.ToInt32(payload, 8);
        var bitCount = BitConverter.ToUInt16(payload, 14);
        var height = Math.Abs(doubleHeight) / 2;

        if (width <= 0 || height <= 0 || width > 1024 || height > 1024)
        {
            return null;
        }

        var paletteCount = 0;
        var colorsUsed = BitConverter.ToInt32(payload, 32);
        if (bitCount <= 8)
        {
            paletteCount = colorsUsed > 0 ? colorsUsed : 1 << bitCount;
        }

        var paletteOffset = headerSize;
        var dataOffset = paletteOffset + paletteCount * 4;
        var xorStride = (width * bitCount + 31) / 32 * 4;
        if (dataOffset + xorStride * height > payload.Length)
        {
            return null;
        }

        var image = new RasterImage(width, height);
        for (var y = 0; y < height; y++)
        {
            var srcRow = dataOffset + (height - 1 - y) * xorStride;
            var dstRow = y * width * 4;

            for (var x = 0; x < width; x++)
            {
                var di = dstRow + x * 4;
                switch (bitCount)
                {
                    case 32:
                    {
                        var si = srcRow + x * 4;
                        image.Pixels[di] = payload[si];
                        image.Pixels[di + 1] = payload[si + 1];
                        image.Pixels[di + 2] = payload[si + 2];
                        image.Pixels[di + 3] = payload[si + 3];
                        break;
                    }

                    case 24:
                    {
                        var si = srcRow + x * 3;
                        image.Pixels[di] = payload[si];
                        image.Pixels[di + 1] = payload[si + 1];
                        image.Pixels[di + 2] = payload[si + 2];
                        image.Pixels[di + 3] = 255;
                        break;
                    }

                    default:
                    {
                        var (r, g, b) = ReadIndexed(payload, paletteOffset, bitCount, srcRow, x);
                        image.Pixels[di] = b;
                        image.Pixels[di + 1] = g;
                        image.Pixels[di + 2] = r;
                        image.Pixels[di + 3] = 255;
                        break;
                    }
                }
            }
        }

        // 若整张图 alpha 全为 0，则用 AND 掩码补回不透明度（经典 24/32bpp 图标常见）。
        var anyAlpha = false;
        for (var i = 3; i < image.Pixels.Length; i += 4)
        {
            if (image.Pixels[i] != 0)
            {
                anyAlpha = true;
                break;
            }
        }

        if (!anyAlpha)
        {
            var maskOffset = dataOffset + xorStride * height;
            var maskStride = (width + 31) / 32 * 4;
            for (var y = 0; y < height; y++)
            {
                var maskRow = maskOffset + (height - 1 - y) * maskStride;
                if (maskRow + maskStride > payload.Length)
                {
                    break;
                }

                for (var x = 0; x < width; x++)
                {
                    var bit = (payload[maskRow + x / 8] >> (7 - x % 8)) & 1;
                    image.Pixels[y * width * 4 + x * 4 + 3] = bit == 0 ? (byte)255 : (byte)0;
                }
            }
        }

        return image;
    }

    private static (byte R, byte G, byte B) ReadIndexed(byte[] payload, int paletteOffset, int bitCount, int rowStart, int x)
    {
        int index;
        switch (bitCount)
        {
            case 8:
                index = payload[rowStart + x];
                break;
            case 4:
                var b4 = payload[rowStart + x / 2];
                index = x % 2 == 0 ? b4 >> 4 : b4 & 0x0F;
                break;
            default:
                var b1 = payload[rowStart + x / 8];
                index = (b1 >> (7 - x % 8)) & 1;
                break;
        }

        var offset = paletteOffset + index * 4;
        if (offset + 2 >= payload.Length)
        {
            return (0, 0, 0);
        }

        return (payload[offset + 2], payload[offset + 1], payload[offset]);
    }
}
