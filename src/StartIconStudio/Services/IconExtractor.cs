using System.Runtime.InteropServices;

namespace StartIconStudio.Services;

[StructLayout(LayoutKind.Sequential)]
internal struct SIZE
{
    public int cx;
    public int cy;

    public SIZE(int cx, int cy)
    {
        this.cx = cx;
        this.cy = cy;
    }
}

[Flags]
internal enum SIIGBF
{
    ResizeToFit = 0x00,
    BiggerSizeOk = 0x01,
    MemoryOnly = 0x02,
    IconOnly = 0x04,
    ThumbnailOnly = 0x08,
    InCacheOnly = 0x10,
    CropToSquare = 0x20,
    WideThumbnails = 0x40,
    IconBackground = 0x80,
    ScaleUp = 0x100,
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
internal interface IShellItemImageFactory
{
    [PreserveSig]
    int GetImage(SIZE size, SIIGBF flags, out IntPtr phbm);
}

[StructLayout(LayoutKind.Sequential)]
internal struct BITMAP
{
    public int bmType;
    public int bmWidth;
    public int bmHeight;
    public int bmWidthBytes;
    public ushort bmPlanes;
    public ushort bmBitsPixel;
    public IntPtr bmBits;
}

[StructLayout(LayoutKind.Sequential)]
internal struct BITMAPINFOHEADER
{
    public int biSize;
    public int biWidth;
    public int biHeight;
    public ushort biPlanes;
    public ushort biBitCount;
    public int biCompression;
    public int biSizeImage;
    public int biXPelsPerMeter;
    public int biYPelsPerMeter;
    public int biClrUsed;
    public int biClrImportant;
}

internal static class NativeMethods
{
    internal const int DIB_RGB_COLORS = 0;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    internal static extern void SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out object ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    internal static extern int SHParseDisplayName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszName,
        IntPtr pbc,
        out IntPtr ppidl,
        uint sfgaoIn,
        out uint psfgaoOut);

    [DllImport("shell32.dll")]
    internal static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [DllImport("gdi32.dll")]
    internal static extern int GetObject(IntPtr hObject, int nCount, ref BITMAP lpObject);

    [DllImport("gdi32.dll")]
    internal static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    internal static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    internal static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);

    [DllImport("gdi32.dll")]
    internal static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    internal static extern int GetDIBits(
        IntPtr hdc,
        IntPtr hbm,
        uint startScan,
        uint cLines,
        [Out] byte[] lpvBits,
        ref BITMAPINFOHEADER lpbmi,
        uint usage);
}

/// <summary>使用 IShellItemImageFactory 从 shell 项目取图标（同时支持 .lnk 与 AUMID）。</summary>
public static class IconExtractor
{
    /// <summary>缓存跟着数据目录走（数据目录可配置）。</summary>
    private static string CacheDirectory => AppPaths.CacheDirectory;

    public static string CachePath => CacheDirectory;

    /// <summary>提取指定尺寸的 PNG 字节流（带磁盘缓存）；失败返回 null。</summary>
    public static byte[]? ExtractPng(string parsingName, int size)
    {
        var cacheFile = GetCacheFile(parsingName, size);
        if (cacheFile is not null && File.Exists(cacheFile))
        {
            try
            {
                var cached = File.ReadAllBytes(cacheFile);
                if (cached.Length > 0)
                {
                    return cached;
                }
            }
            catch
            {
                // 缓存损坏时回退到重新提取。
            }
        }

        var png = ExtractPngCore(parsingName, size);
        if (png is not null && cacheFile is not null)
        {
            try
            {
                Directory.CreateDirectory(CacheDirectory);
                File.WriteAllBytes(cacheFile, png);
            }
            catch
            {
                // 缓存写入失败不影响显示。
            }
        }

        return png;
    }

    public static void ClearCache()
    {
        try
        {
            if (Directory.Exists(CacheDirectory))
            {
                Directory.Delete(CacheDirectory, true);
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }

    private static string? GetCacheFile(string parsingName, int size)
    {
        if (string.IsNullOrWhiteSpace(parsingName))
        {
            return null;
        }

        var stamp = 0L;
        try
        {
            if (File.Exists(parsingName))
            {
                stamp = File.GetLastWriteTimeUtc(parsingName).Ticks;
            }
        }
        catch
        {
            stamp = 0;
        }

        var key = $"{parsingName.ToLowerInvariant()}|{size}|{stamp}";
        var hash = System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(key));
        var name = Convert.ToHexString(hash)[..16].ToLowerInvariant();
        return Path.Combine(CacheDirectory, $"{name}_{size}.png");
    }

    private static byte[]? ExtractPngCore(string parsingName, int size)
    {
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            NativeMethods.SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out var com);
            var factory = (IShellItemImageFactory)com;
            var hResult = factory.GetImage(
                new SIZE(size, size),
                SIIGBF.IconOnly | SIIGBF.BiggerSizeOk | SIIGBF.ScaleUp,
                out var hBitmap);

            if (hResult != 0 || hBitmap == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var bitmap = ToBgra(hBitmap, out var width, out var height);
                if (bitmap is null)
                {
                    return null;
                }

                var image = new RasterImage(width, height, bitmap);
                return ImagePipeline.EncodePng(image);
            }
            finally
            {
                NativeMethods.DeleteObject(hBitmap);
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return null;
        }
        finally
        {
            // COM 对象由 RCW 回收，不显式释放，避免跨线程计数问题。
        }
    }

    private static byte[]? ToBgra(IntPtr hBitmap, out int width, out int height)
    {
        width = 0;
        height = 0;

        var bm = default(BITMAP);
        if (NativeMethods.GetObject(hBitmap, Marshal.SizeOf<BITMAP>(), ref bm) == 0)
        {
            return null;
        }

        width = bm.bmWidth;
        height = bm.bmHeight;
        if (width <= 0 || height <= 0 || width > 2048 || height > 2048)
        {
            return null;
        }

        var info = default(BITMAPINFOHEADER);
        info.biSize = Marshal.SizeOf<BITMAPINFOHEADER>();
        info.biWidth = width;
        info.biHeight = -height; // 自上而下
        info.biPlanes = 1;
        info.biBitCount = 32;
        info.biCompression = 0;

        var buffer = new byte[width * height * 4];
        var hdc = NativeMethods.CreateCompatibleDC(IntPtr.Zero);
        try
        {
            var previous = NativeMethods.SelectObject(hdc, hBitmap);
            var scanned = NativeMethods.GetDIBits(hdc, hBitmap, 0, (uint)height, buffer, ref info, NativeMethods.DIB_RGB_COLORS);
            NativeMethods.SelectObject(hdc, previous);
            if (scanned == 0)
            {
                return null;
            }
        }
        finally
        {
            NativeMethods.DeleteDC(hdc);
        }

        // shell 返回的是预乘 alpha，这里还原为直通 alpha。
        for (var i = 0; i + 3 < buffer.Length; i += 4)
        {
            var a = buffer[i + 3];
            if (a is > 0 and < 255)
            {
                buffer[i] = (byte)Math.Min(255, buffer[i] * 255 / a);
                buffer[i + 1] = (byte)Math.Min(255, buffer[i + 1] * 255 / a);
                buffer[i + 2] = (byte)Math.Min(255, buffer[i + 2] * 255 / a);
            }
            else if (a == 0)
            {
                buffer[i] = 0;
                buffer[i + 1] = 0;
                buffer[i + 2] = 0;
            }
        }

        return buffer;
    }
}
