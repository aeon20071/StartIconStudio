using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using StartIconStudio.Helpers;
using StartIconStudio.Models;
using StartIconStudio.Services;

namespace StartIconStudio.Dialogs;

/// <summary>
/// 编辑对话框里的“在线查找图标”面板。
/// 选中的图标会写到缓存目录，然后把本地路径交给调用方（和“选择文件”走同一条应用流程）。
/// </summary>
public sealed partial class OnlineIconPicker : UserControl
{
    private CancellationTokenSource? _searchCts;
    private StartApp? _app;
    private string _query = string.Empty;

    /// <summary>单色缩略图用当前主题的正文色绘制。</summary>
    private string ThumbInk =>
        ActualTheme == ElementTheme.Light ? "1B1B1B" : "FFFFFF";

    public OnlineIconPicker()
    {
        InitializeComponent();
    }

    /// <summary>用户最终选定的图标（本地缓存路径）。</summary>
    public event EventHandler<string>? IconChosen;

    private string? SelectedColor =>
        (ColorBox.SelectedItem as ComboBoxItem)?.Tag as string;

    /// <summary>第一次展开面板时把候选关键词填好并直接搜一次。</summary>
    public void Initialize(StartApp app)
    {
        if (_app is not null)
        {
            return;
        }

        _app = app;
        ColorBox.SelectedIndex = 0;

        SuggestionPanel.Children.Clear();
        var queries = IconSearchService.BuildQueries(app);
        foreach (var query in queries)
        {
            var chip = new Button
            {
                Content = query,
                Padding = new Thickness(8, 2, 8, 2),
                FontSize = 12,
                Tag = query,
                CornerRadius = new CornerRadius(4),
            };
            chip.Click += OnSuggestionClick;
            SuggestionPanel.Children.Add(chip);
        }

        if (queries.Count > 0)
        {
            SearchBox.Text = queries[0];
            _ = SearchAsync(queries[0]);
        }
        else
        {
            ShowEmpty("输入关键词开始搜索");
        }
    }

    private void OnSuggestionClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string query })
        {
            SearchBox.Text = query;
            _ = SearchAsync(query);
        }
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        // 只处理用户输入；回车由 QuerySubmitted 触发搜索。
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput &&
            string.IsNullOrWhiteSpace(sender.Text))
        {
            ShowEmpty("输入关键词开始搜索");
            ResultList.ItemsSource = null;
            SelectionText.Text = "点一个图标后按「用这个图标」";
            ApplyButton.IsEnabled = false;
        }
    }

    private void OnQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var query = (args.QueryText ?? sender.Text ?? string.Empty).Trim();
        if (query.Length == 0)
        {
            return;
        }

        _ = SearchAsync(query);
    }

    private async Task SearchAsync(string query)
    {
        _searchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _searchCts = cts;

        _query = query;
        ErrorBar.IsOpen = false;
        ApplyButton.IsEnabled = false;
        SelectionText.Text = "点一个图标后按「用这个图标」";
        ResultList.SelectedItem = null;

        Busy.IsActive = true;
        EmptyState.Visibility = Visibility.Collapsed;

        try
        {
            var results = await IconSearchService.SearchAsync(query, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            if (results.Count == 0)
            {
                ShowEmpty($"没有找到「{query}」相关的图标，换个英文关键词试试");
                return;
            }

            EmptyState.Visibility = Visibility.Collapsed;
            ResultList.Visibility = Visibility.Visible;
            ResultHost.MinHeight = 226;

            var prepared = await PrepareResultsAsync(results, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            Busy.IsActive = false;
            if (prepared.Count == 0)
            {
                ShowEmpty("这个关键词没有可用的图标，换个英文关键词试试");
                return;
            }

            ResultList.ItemsSource = prepared;
            FluentMotion.FadeSlideIn(ResultHost, 0, 0, 6);
        }
        catch (OperationCanceledException)
        {
            // 用户继续输入，正常的取消。
        }
        catch (Exception ex)
        {
            Busy.IsActive = false;
            StartupDiagnostics.Write(ex);
            ShowEmpty("搜索失败，检查一下网络（本程序会自动使用系统代理）");
            ErrorBar.Title = "在线搜索失败";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
    }

    /// <summary>
    /// 一次性把结果准备好：批量拉 SVG（一个 prefix 一个请求）、按当前主题渲染缩略图、
    /// 再把“看起来一模一样”的重复图标（mdi / ri / tabler 里同一个 logo 画法几乎一样）去掉。
    /// </summary>
    private async Task<List<OnlineIcon>> PrepareResultsAsync(List<OnlineIcon> icons, CancellationToken token)
    {
        var svgs = await IconSearchService.FetchBatchAsync(icons, token);
        if (token.IsCancellationRequested)
        {
            return new List<OnlineIcon>();
        }

        var ink = ThumbInk;

        var rendered = await Task.Run(
            () =>
            {
                var kept = new List<(OnlineIcon Icon, byte[] Png)>();
                var seen = new HashSet<string>(StringComparer.Ordinal);

                foreach (var icon in icons)
                {
                    if (token.IsCancellationRequested)
                    {
                        return kept;
                    }

                    if (!svgs.TryGetValue(icon.FullName, out var svg))
                    {
                        continue;
                    }

                    // 单色图标按当前主题的正文色渲染，不然深色主题下一片黑、看不出来。
                    var markup = icon.IsColor ? svg : IconSearchService.ApplyColor(svg, ink);

                    byte[]? png;
                    try
                    {
                        var raster = ImagePipeline.RenderSvgBytes(
                            System.Text.Encoding.UTF8.GetBytes(markup),
                            96);
                        png = raster is null ? null : ImagePipeline.EncodePng(raster);
                    }
                    catch (Exception ex)
                    {
                        StartupDiagnostics.Write(ex);
                        continue;
                    }

                    if (png is null || png.Length == 0)
                    {
                        continue;
                    }

                    var key = Convert.ToHexString(
                        System.Security.Cryptography.SHA1.HashData(png));
                    if (!seen.Add(key))
                    {
                        continue;
                    }

                    kept.Add((icon, png));
                    if (kept.Count >= 42)
                    {
                        break;
                    }
                }

                return kept;
            },
            token);

        var result = new List<OnlineIcon>(rendered.Count);
        foreach (var (icon, png) in rendered)
        {
            if (token.IsCancellationRequested)
            {
                break;
            }

            icon.Thumb = await ImageHelper.FromPngAsync(png);
            if (icon.Thumb is null)
            {
                continue;
            }

            result.Add(icon);
        }

        return result;
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ResultList.SelectedItem is not OnlineIcon icon)
        {
            ApplyButton.IsEnabled = false;
            SelectionText.Text = "点一个图标后按「用这个图标」";
            return;
        }

        ApplyButton.IsEnabled = true;
        SelectionText.Text = $"{icon.Label} · {icon.Detail}";
    }

    /// <summary>双击（单击项）直接应用，少一次点击。</summary>
    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is OnlineIcon icon)
        {
            ResultList.SelectedItem = icon;
            _ = ApplyAsync(icon);
        }
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (ResultList.SelectedItem is OnlineIcon icon)
        {
            _ = ApplyAsync(icon);
        }
    }

    private async Task ApplyAsync(OnlineIcon icon)
    {
        ApplyButton.IsEnabled = false;
        Busy.IsActive = true;
        ErrorBar.IsOpen = false;

        try
        {
            var color = SelectedColor;
            var path = await IconSearchService.SaveAsync(icon, color, CancellationToken.None);
            Busy.IsActive = false;
            IconChosen?.Invoke(this, path);
        }
        catch (Exception ex)
        {
            Busy.IsActive = false;
            ApplyButton.IsEnabled = true;
            StartupDiagnostics.Write(ex);
            ErrorBar.Title = "下载图标失败";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
    }

    private void OnToggleUrlPanel(object sender, RoutedEventArgs e)
    {
        var showing = UrlPanel.Visibility != Visibility.Visible;
        UrlPanel.Visibility = showing ? Visibility.Visible : Visibility.Collapsed;
        if (showing)
        {
            UrlBox.Focus(FocusState.Programmatic);
        }
    }

    private async void OnLoadUrlClick(object sender, RoutedEventArgs e)
    {
        var url = UrlBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        ErrorBar.IsOpen = false;
        Busy.IsActive = true;

        try
        {
            var path = await IconSearchService.DownloadUrlAsync(url, CancellationToken.None);
            Busy.IsActive = false;
            IconChosen?.Invoke(this, path);
        }
        catch (Exception ex)
        {
            Busy.IsActive = false;
            StartupDiagnostics.Write(ex);
            ErrorBar.Title = "链接下载失败";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
    }

    private void OnColorChanged(object sender, SelectionChangedEventArgs e)
    {
        // 颜色只影响最终取图，缩略图保持原样，避免每次换色都重新拉一遍。
    }

    private void OnOpenIcons8(object sender, RoutedEventArgs e) =>
        OpenSite(IconSearchService.Icons8SearchUri(CurrentQuery()));

    private void OnOpenMacOsIcons(object sender, RoutedEventArgs e) =>
        OpenSite(IconSearchService.MacOsIconsSearchUri(CurrentQuery()));

    private string CurrentQuery()
    {
        var typed = SearchBox.Text?.Trim();
        return string.IsNullOrEmpty(typed) ? _query : typed;
    }

    private static void OpenSite(Uri uri)
    {
        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }

    private void ShowEmpty(string message)
    {
        EmptyText.Text = message;
        EmptyState.Visibility = Visibility.Visible;
        ResultList.Visibility = Visibility.Collapsed;
        ResultHost.MinHeight = 140;
        Busy.IsActive = false;
    }
}




