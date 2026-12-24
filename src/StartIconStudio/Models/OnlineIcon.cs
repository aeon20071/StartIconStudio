using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;

namespace StartIconStudio.Models;

/// <summary>
/// 一条在线图标搜索结果（来自 Iconify 聚合的开源图标集：Simple Icons、Logos、Devicon、Fluent…）。
/// 缩略图与整图都是异步补齐的，所以走 INotifyPropertyChanged。
/// </summary>
public sealed class OnlineIcon : INotifyPropertyChanged
{
    private ImageSource? _thumb;
    private bool _isLoading;
    private bool _thumbFailed;

    public required string Prefix { get; init; }

    public required string Name { get; init; }

    /// <summary>集合的显示名，例如 “Simple Icons”“Logos”。</summary>
    public required string Collection { get; init; }

    /// <summary>授权协议，例如 MIT / CC0-1.0。</summary>
    public string License { get; init; } = string.Empty;

    /// <summary>彩色图标集（palette=true）；单色图标集可以按选的颜色重新着色。</summary>
    public bool IsColor { get; init; }

    public string FullName => $"{Prefix}:{Name}";

    /// <summary>把 chrome-fill 这种写法显示成 “chrome fill”。</summary>
    public string Label => Name.Replace('-', ' ').Replace('_', ' ');

    public string Detail => $"{Collection} · {License}";

    /// <summary>缩略图（48px PNG）。</summary>
    public ImageSource? Thumb
    {
        get => _thumb;
        set
        {
            _thumb = value;
            OnPropertyChanged();
        }
    }

    /// <summary>缩略图还在下载。</summary>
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
