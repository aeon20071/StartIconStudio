using StartIconStudio.Models;

namespace StartIconStudio.Services.IconSources;

/// <summary>
/// 一个在线图标源的统一接口。四个源各自解决一种需求：
/// Iconify 给线框/品牌矢量；Dashboard Icons、selfh.st 给现成的应用图标；
/// App Store 给真实应用的 macOS 大图（1024px）。
/// </summary>
public abstract class IconSource
{
    public abstract string Id { get; }

    /// <summary>下拉框里显示的名字。</summary>
    public abstract string Label { get; }

    /// <summary>一句话说明，放在下拉项里当副标题。</summary>
    public abstract string Hint { get; }

    /// <summary>图标格式：svg / png。</summary>
    public abstract string Format { get; }

    /// <summary>按关键词搜索，返回已按相关度排好序的候选。</summary>
    public abstract Task<List<OnlineIcon>> SearchAsync(string query, CancellationToken token);

    /// <summary>取原图字节：SVG 返回 UTF-8 文本，位图返回原始图片文件。</summary>
    public abstract Task<byte[]> FetchAsync(OnlineIcon icon, int size, CancellationToken token);
}

