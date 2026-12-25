using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using StartIconStudio.Models;
using StartIconStudio.Services.Ai;
using Windows.UI;

namespace StartIconStudio.Models;

/// <summary>
/// 「AI 制图」页右侧结果瓦片。底色用风格预设的两个代表色做渐变，
/// 让这一页的图标一眼看出来是彩色的（区别于其它页的中性灰瓦片）。
/// </summary>
public sealed class AiResultItem : INotifyPropertyChanged
{
    private ImageSource? _preview;
    private string _status = "排队中";

    public AiResultItem(StartApp app, IconStylePreset style)
    {
        App = app;
        Style = style;
        TileBrush = CreateBrush(style);
    }

    public StartApp App { get; }

    public IconStylePreset Style { get; }

    public string AppName => App.Name;

    public string StyleLabel => Style.Label;

    public Brush TileBrush { get; }

    public ImageSource? Preview
    {
        get => _preview;
        set
        {
            _preview = value;
            Raise();
        }
    }

    public string Status
    {
        get => _status;
        set
        {
            _status = value;
            Raise();
            Raise(nameof(IsFailed));
            Raise(nameof(StatusGlyph));
        }
    }

    public bool IsFailed { get; set; }

    public string? PngPath { get; set; }

    public string StatusGlyph => IsFailed ? "\uE783" : "\uE73E";

    private static Brush CreateBrush(IconStylePreset style)
    {
        var first = Parse(style.AccentHex);
        var second = Parse(style.SecondaryHex);

        return new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 1),
            GradientStops =
            {
                new GradientStop { Color = WithAlpha(first, 84), Offset = 0 },
                new GradientStop { Color = WithAlpha(second, 40), Offset = 1 },
            },
        };
    }

    private static Color Parse(string hex)
    {
        if (hex.Length == 6 && uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var value))
        {
            return Color.FromArgb(
                255,
                (byte)((value >> 16) & 0xFF),
                (byte)((value >> 8) & 0xFF),
                (byte)(value & 0xFF));
        }

        return Color.FromArgb(255, 15, 108, 189);
    }

    private static Color WithAlpha(Color color, byte alpha) =>
        Color.FromArgb(alpha, color.R, color.G, color.B);

    public static async Task<AiResultItem> FromAsync(StartApp app, IconStylePreset style, AiIconResult result)
    {
        var item = new AiResultItem(app, style) { IsFailed = !result.Success };
        item.PngPath = result.PngPath;

        if (result.Png is { Length: > 0 })
        {
            item.Preview = await Helpers.ImageHelper.FromPngAsync(result.Png);
        }

        item.Status = result.Message;
        return item;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
