namespace StartIconStudio.Services;

/// <summary>32 位 BGRA（直通 alpha，非预乘）位图。</summary>
public sealed class RasterImage
{
    public RasterImage(int width, int height)
    {
        Width = width;
        Height = height;
        Pixels = new byte[width * height * 4];
    }

    public RasterImage(int width, int height, byte[] pixels)
    {
        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Pixels { get; }

    public bool IsSquare => Width == Height;
}
