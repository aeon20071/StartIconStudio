using System.ComponentModel;
using Microsoft.UI.Xaml.Media;

namespace StartIconStudio.Models;

public enum CleanupReason
{
    /// <summary>同一个目标程序在开始菜单里有多份快捷方式。</summary>
    Duplicate,

    /// <summary>卸载程序本身的快捷方式（装完就没用了）。</summary>
    Uninstaller,
}

/// <summary>整理页的一行：一个可以删掉的开始菜单快捷方式。</summary>
public sealed class CleanupItem : INotifyPropertyChanged
{
    private ImageSource? _iconSource;

    public string LnkPath { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Target { get; init; } = string.Empty;

    public string Folder { get; init; } = string.Empty;

    public bool IsAllUsers { get; init; }

    public CleanupReason Reason { get; init; }

    /// <summary>同组里被保留的那一项，用于告诉用户“删的是多余的，留的是这个”。</summary>
    public string KeepNote { get; init; } = string.Empty;

    public ImageSource? IconSource
    {
        get => _iconSource;
        set
        {
            if (!ReferenceEquals(_iconSource, value))
            {
                _iconSource = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IconSource)));
            }
        }
    }

    /// <summary>后台取出的图标 PNG 字节（UI 线程再转成 ImageSource）。</summary>
    public byte[]? IconPng { get; set; }

    public string ReasonText => Reason == CleanupReason.Duplicate ? "重复" : "卸载入口";

    public string ReasonGlyph => Reason == CleanupReason.Duplicate ? "\uE8C8" : "\uE74D";

    public string ScopeLabel => IsAllUsers ? "所有用户" : "当前用户";

    public string Location => string.IsNullOrEmpty(Folder)
        ? LnkPath
        : $"{Folder}\\{Name}.lnk";

    public string Subtitle
    {
        get
        {
            var body = string.IsNullOrEmpty(Target) ? LnkPath : Target;
            return string.IsNullOrEmpty(Folder) ? body : $"{body} · {Folder}";
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public override string ToString() => Name;
}
