using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace StartIconStudio.Helpers;

/// <summary>
/// 危险操作对话框的统一着色。
/// WinUI 没有内置的“危险按钮”，这里在对话框范围内覆盖 AccentButton* 画刷：
/// 外观是 Fluent 的强调按钮，只把颜色换成系统警示红，悬停/按下动画保持原样。
/// </summary>
public static class DangerDialog
{
    private static readonly Color Background = Color.FromArgb(255, 196, 43, 28);

    private static readonly Color PointerOver = Color.FromArgb(255, 178, 38, 25);

    private static readonly Color Pressed = Color.FromArgb(255, 155, 32, 20);

    public static void Style(ContentDialog dialog)
    {
        try
        {
            var white = new SolidColorBrush(Microsoft.UI.Colors.White);
            dialog.Resources["AccentButtonBackground"] = new SolidColorBrush(Background);
            dialog.Resources["AccentButtonBackgroundPointerOver"] = new SolidColorBrush(PointerOver);
            dialog.Resources["AccentButtonBackgroundPressed"] = new SolidColorBrush(Pressed);
            dialog.Resources["AccentButtonForeground"] = white;
            dialog.Resources["AccentButtonForegroundPointerOver"] = white;
            dialog.Resources["AccentButtonForegroundPressed"] = white;
            dialog.Resources["AccentButtonBorderBrush"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            dialog.Resources["AccentButtonBorderBrushPointerOver"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            dialog.Resources["AccentButtonBorderBrushPressed"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

            // ContentDialog 会给 DefaultButton 自动套强调色，取消按钮跟着变红；
            // 这里取消默认按钮（Esc 仍然走取消），红色只留给真正执行删除的那个。
            dialog.DefaultButton = ContentDialogButton.None;

            // 文件清单很长，对话框默认宽度放不下完整路径。
            dialog.Resources["ContentDialogMaxWidth"] = 760d;
            dialog.Resources["ContentDialogMinWidth"] = 460d;

            // 兜底：万一某天模板又把强调色套到取消按钮上，这里再压回普通按钮样式。
            if (Application.Current.Resources.TryGetValue("DefaultButtonStyle", out var closeStyle) &&
                closeStyle is Style style)
            {
                dialog.CloseButtonStyle = style;
                if (!string.IsNullOrEmpty(dialog.SecondaryButtonText))
                {
                    dialog.SecondaryButtonStyle = style;
                }
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }
}
