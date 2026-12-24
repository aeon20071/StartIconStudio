using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;

namespace StartIconStudio.Models;

/// <summary>
/// 一条在线图标搜索结果（可能来自 Iconify、Dashboard Icons、selfh.st 或 App Store）。
/// 缩略图与整图都是异步补齐的，所以走 INotifyPropertyChanged。
/// </summary>
public sealed class OnlineIcon : INotifyPropertyChanged
{
    private ImageSource? _thumb;
    private bool _isLoading;
    private bool _thumbFailed;
    private string? _title;

    /// <summary>所属图标源（Iconify / dashboard / selfhst / appstore）。</summary>
    public required string SourceId { get; init; }

    /// <summary>图标源的显示名，用于结果详情。</summary>
    public required string SourceLabel { get; init; }

    /// <summary>Iconify 的集合前缀；仓库源用源 id 占位。</summary>
    public required string Prefix { get; init; }

    /// <summary>图标名 / 文件名 / 商店 id。</summary>
    public required string Name { get; init; }

    /// <summary>结果所属集合（Iconify 是图标集名，仓库源是仓库名，商店源是开发者名）。</summary>
    public required string Collection { get; init; }

    /// <summary>授权协议或来源说明。</summary>
    public string License { get; init; } = string.Empty;

    /// <summary>彩色图标集；单色图标可以按选的颜色重新着色。</summary>
    public bool IsColor { get; init; }

    /// <summary>svg / png。</summary>
    public string Format { get; init; } = "svg";

    /// <summary>原图地址（仓库源与商店源靠它取图）。</summary>
    public string? DownloadUrl { get; init; }

    /// <summary>更好看的显示名（商店源用真实应用名）；为空时回退到文件名。</summary>
    public string? Title
    {
        get => _title;
        init => _title = value;
    }

    /// <summary>跨源唯一键，缓存与落盘都用它。</summary>
    public string FullName => $"{SourceId}|{Prefix}|{Name}";

    /// <summary>把 chrome-fill 这种写法显示成 “chrome fill”。</summary>
    public string Label =>
        !string.IsNullOrWhiteSpace(_title)
            ? _title!
            : Name.Replace('-', ' ').Replace('_', ' ');

    public string Detail => $"{SourceLabel} · {Collection}";

    /// <summary>缩略图。</summary>
    public ImageSource? Thumb
    {
        get => _thumb;
        set
        {
            _thumb = value;
            OnPropertyChanged();
        }
    }

    /// <summary>缩略图还在准备。</summary>
    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            _isLoading = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(LoadingVisibility));
        }
    }

    public Microsoft.UI.Xaml.Visibility LoadingVisibility =>
        _isLoading ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    /// <summary>缩略图拿不到时显示占位，不再转圈。</summary>
    public bool ThumbFailed
    {
        get => _thumbFailed;
        set
        {
            _thumbFailed = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FailedVisibility));
        }
    }

    public Microsoft.UI.Xaml.Visibility FailedVisibility =>
        _thumbFailed ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
