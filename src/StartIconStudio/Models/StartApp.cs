using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;

namespace StartIconStudio.Models;

public enum AppKind
{
    /// <summary>传统 Win32 / x86 / x64 桌面程序，开始菜单条目来自 .lnk 文件。</summary>
    Desktop,

    /// <summary>应用商店（MSIX/APPX）或按 AUMID 注册的应用，条目由包清单提供。</summary>
    Store,
}

public enum CustomState
{
    /// <summary>未做任何自定义。</summary>
    Clean,

    /// <summary>桌面应用：已就地替换图标 / 名称。</summary>
    Customized,

    /// <summary>商店应用：已通过快捷方式代理提供自定义图标 / 名称。</summary>
    Proxy,
}

public sealed class StartApp : INotifyPropertyChanged
{
    private string _name = string.Empty;
    private ImageSource? _iconSource;
    private CustomState _state = CustomState.Clean;
    private string? _customIconPath;
    private string? _customName;

    public string Id { get; set; } = string.Empty;
    public AppKind Kind { get; init; }

    /// <summary>快捷方式路径（桌面应用）。</summary>
    public string? LnkPath { get; set; }

    /// <summary>AppUserModelID（商店 / AUMID 应用）。</summary>
    public string? Aumid { get; init; }

    /// <summary>开始菜单中显示的名字。</summary>
    public string Name
    {
        get => _name;
        set => Set(ref _name, value);
    }

    /// <summary>修改前的原始名字，用于还原与占位提示。已自定义的条目会从自定义记录里取回真实原名。</summary>
    public string OriginalName { get; set; } = string.Empty;

    public string Target { get; init; } = string.Empty;
    public string Arguments { get; init; } = string.Empty;
    public string WorkingDirectory { get; init; } = string.Empty;

    /// <summary>在开始菜单中的子文件夹（没有则为空）。</summary>
    public string Folder { get; init; } = string.Empty;

    /// <summary>开发者 / 发布者（由 exe 的 CompanyName 归一而来），用于按开发者归类。</summary>
    public string Publisher { get; set; } = string.Empty;

    public string PublisherLabel =>
        string.IsNullOrWhiteSpace(Publisher) ? Services.PublisherResolver.Unknown : Publisher;

    public bool IsAllUsers { get; init; }

    public ImageSource? IconSource
    {
        get => _iconSource;
        set => Set(ref _iconSource, value);
    }

    /// <summary>当前解析出的图标原始字节（PNG）。</summary>
    public byte[]? IconPng { get; set; }

    public CustomState State
    {
        get => _state;
        set
        {
            if (Set(ref _state, value))
            {
                Raise(nameof(StatusText));
                Raise(nameof(IsCustomized));
                Raise(nameof(StatusGlyph));
            }
        }
    }

    public string? CustomIconPath
    {
        get => _customIconPath;
        set => Set(ref _customIconPath, value);
    }

    public string? CustomName
    {
        get => _customName;
        set => Set(ref _customName, value);
    }

    public bool IsCustomized => State != CustomState.Clean;

    public string StatusText => State switch
    {
        CustomState.Customized => "已自定义",
        CustomState.Proxy => "快捷方式代理",
        _ => string.Empty,
    };

    public string StatusGlyph => State == CustomState.Clean ? "\uE73E" : "\uE70F";

    public string KindLabel => Kind == AppKind.Desktop ? "桌面应用" : "商店应用";

    public string ScopeLabel => Kind == AppKind.Store
        ? "应用商店"
        : (IsAllUsers ? "所有用户" : "当前用户");

    /// <summary>范围胶囊前的图标：单人 / 多人。</summary>
    public string ScopeGlyph => IsAllUsers ? "\uE716" : "\uE77B";

    /// <summary>用于二级说明行：桌面应用显示目标路径，商店应用显示 AUMID；同名的条目靠文件夹区分。</summary>
    public string Subtitle
    {
        get
        {
            var body = Kind == AppKind.Desktop
                ? (string.IsNullOrEmpty(Target) ? LnkPath ?? string.Empty : Target)
                : Aumid ?? string.Empty;

            return string.IsNullOrEmpty(Folder) ? body : $"{body} · {Folder}";
        }
    }

    public string SearchIndex { get; set; } = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Raise(propertyName);
        return true;
    }

    private void Raise(string? propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public void RebuildSearchIndex()
    {
        SearchIndex = $"{Name}\n{OriginalName}\n{Subtitle}\n{Folder}\n{Aumid}\n{Publisher}".ToLowerInvariant();
    }

    /// <summary>无障碍与自动化读取时展示真实名称，而不是类型名。</summary>
    public override string ToString() => Name;
}
