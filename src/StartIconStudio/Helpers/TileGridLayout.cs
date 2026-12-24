using Microsoft.UI.Xaml.Controls;

namespace StartIconStudio.Helpers;

/// <summary>
/// 图标网格的列与瓦片宽度：按可用宽度算出整数列数，再让瓦片均分这点宽度。
/// 这样内容从左边开始排（不是整块居中），右边也不会留一大截空白；
/// 同时留出一条给滚动条的间隙，最后一列的图标名不会被压在滚动条下面。
/// </summary>
public static class TileGridLayout
{
    /// <summary>右侧给滚动条留的空间（Fluent 的细滚动条约 12 px，留宽一点更稳）。</summary>
    public const double ScrollGutter = 20;

    /// <summary>
    /// 结算列宽并写回网格。刚把结果塞进列表时 <c>ItemsPanelRoot</c> 往往还没生成，
    /// 这时会返回 0，调用方应改用 <see cref="ApplyWhenReady"/> 等一帧再来。
    /// </summary>
    public static double Apply(GridView list, double availableWidth, double minTileWidth)
    {
        if (availableWidth <= 0 || list.ItemsPanelRoot is not ItemsWrapGrid panel)
        {
            return 0;
        }

        var usable = Math.Max(minTileWidth, availableWidth - ScrollGutter);
        var columns = Math.Max(1, (int)Math.Floor(usable / minTileWidth));
        var width = Math.Floor(usable / columns);

        // 默认 ItemWidth 是 NaN（按内容自适应），和 NaN 比较永远为 false，必须单独判一次。
        if (double.IsNaN(panel.ItemWidth) || Math.Abs(panel.ItemWidth - width) > 0.5)
        {
            panel.ItemWidth = width;
        }

        return width;
    }

    /// <summary>面板还没实例化时，逐帧重试几次，直到列宽真正落到网格上。</summary>
    public static void ApplyWhenReady(GridView list, double availableWidth, double minTileWidth, int attemptsLeft = 8)
    {
        if (availableWidth <= 0)
        {
            return;
        }

        if (Apply(list, availableWidth, minTileWidth) > 0)
        {
            return;
        }

        if (attemptsLeft <= 0)
        {
            return;
        }

        var dispatcher = list.DispatcherQueue;
        if (dispatcher is null)
        {
            return;
        }

        dispatcher.TryEnqueue(() => ApplyWhenReady(list, availableWidth, minTileWidth, attemptsLeft - 1));
    }
}
