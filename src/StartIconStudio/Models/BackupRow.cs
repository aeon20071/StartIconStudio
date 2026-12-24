using Microsoft.UI.Xaml.Media;

namespace StartIconStudio.Models;

/// <summary>「备份与还原」页的列表模型。</summary>
public sealed class BackupRow
{
    public string Id { get; init; } = string.Empty;

    public string DisplayName { get; init; } = string.Empty;

    public string Detail { get; init; } = string.Empty;

    public string KindLabel { get; init; } = string.Empty;

    public ImageSource? Icon { get; set; }

    public Services.CustomRecord Record { get; init; } = new();

    public override string ToString() => DisplayName;
}
