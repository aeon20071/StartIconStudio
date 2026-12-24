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
    private const int MaxResults = 60;

    /// <summary>缩略图分批上屏的批大小：先出 12 个，边看边补齐，别让用户干等整批。</summary>
    private const int ThumbChunk = 12;

    private readonly System.Collections.ObjectModel.ObservableCollection<OnlineIcon> _items = new();

    private CancellationTokenSource? _searchCts;
    private StartApp? _app;
    private string _query = string.Empty;

    /// <summary>单色缩略图用当前主题的正文色绘制。</summary>
    private string ThumbInk =>
        ActualTheme == ElementTheme.Light ? "1B1B1B" : "FFFFFF";

    public OnlineIconPicker()
    {
        InitializeComponent();
        BuildSourceItems();
        ResultList.ItemsSource = _items;
    }

    /// <summary>用户最终选定的图标（本地缓存路径）。</summary>
    public event EventHandler<string>? IconChosen;

    private string? SelectedColor =>
        (ColorBox.SelectedItem as ComboBoxItem)?.Tag as string;

    private string? SelectedSourceId =>
        (SourceBox.SelectedItem as ComboBoxItem)?.Tag as string;

    /// <summary>下拉框：全部来源 + 每个源（副标题解释各自的长处）。</summary>
    private void BuildSourceItems()
    {
        SourceBox.Items.Clear();

        var all = new ComboBoxItem
        {
            Content = "全部来源",
            Tag = IconSearchService.AllSourcesId,
        };
        ToolTipService.SetToolTip(all, "合并 Iconify、Dashboard Icons、selfh.st、App Store 的结果");
        SourceBox.Items.Add(all);

        foreach (var source in IconSearchService.Sources)
        {
            var item = new ComboBoxItem
            {
                Content = source.Label,
                Tag = source.Id,
            };
            ToolTipService.SetToolTip(item, source.Hint);
            SourceBox.Items.Add(item);
        }

        SourceBox.SelectedIndex = 0;
    }

    private void OnSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SourceBox.SelectedIndex < 0)
        {
            return;
        }

        var query = CurrentQuery();
        if (query.Length > 0 && _app is not null)
        {
            _ = SearchAsync(query);
        }
    }

    /// <summary>
    /// 瓦片定宽，列数取整后把整块居中：左边和右边的留白一样宽，
    /// 不会出现“右边空一大截”的观感。
    /// </summary>
    private void OnResultHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        const double Tile = 76;

        var available = e.NewSize.Width;
        var columns = Math.Max(1, (int)Math.Floor(available / Tile));
        var width = columns * Tile;

        if (Math.Abs(ResultList.Width - width) > 0.5)
        {
            ResultList.Width = width;
        }
    }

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
            _items.Clear();
            ShowEmpty("输入关键词开始搜索");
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
        _items.Clear();

        Busy.IsActive = true;
        EmptyState.Visibility = Visibility.Collapsed;

        try
        {
            var results = await IconSearchService.SearchAsync(
                query,
                SelectedSourceId,
                MaxResults,
                cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            // 企业微信这种条目，文件名（WXWork）在各图标库里查不到，但它的中文名/厂商名查得到。
            // 所以 0 结果时自动拿后面几个候选词再试，省得用户自己猜。
            var used = query;
            if (results.Count == 0 && _app is not null)
            {
                foreach (var alternate in IconSearchService.BuildQueries(_app)
                             .Where(q => !string.Equals(q, query, StringComparison.OrdinalIgnoreCase))
                             .Take(2))
                {
                    var retry = await IconSearchService.SearchAsync(
                        alternate,
                        SelectedSourceId,
                        MaxResults,
                        cts.Token);
                    if (cts.IsCancellationRequested)
                    {
                        return;
                    }

                    if (retry.Count > 0)
                    {
                        results = retry;
                        used = alternate;
                        _query = alternate;
                        SearchBox.Text = alternate;
                        break;
                    }
                }
            }

            if (results.Count == 0)
            {
                var notice = IconSearchService.LastNotice;
                if (!string.IsNullOrWhiteSpace(notice))
                {
                    ErrorBar.Severity = InfoBarSeverity.Warning;
                    ErrorBar.Title = "一个来源没成功";
                    ErrorBar.Message = notice;
                    ErrorBar.IsOpen = true;
                }

                ShowEmpty($"没有找到「{query}」相关的图标，换个英文关键词试试");
                return;
            }

            if (!string.Equals(used, query, StringComparison.OrdinalIgnoreCase))
            {
                ErrorBar.Severity = InfoBarSeverity.Informational;
                ErrorBar.Title = "换了个关键词";
                ErrorBar.Message = $"「{query}」没有搜到，已自动改用「{used}」。";
                ErrorBar.IsOpen = true;
            }
            else if (!string.IsNullOrWhiteSpace(IconSearchService.LastNotice))
            {
                ErrorBar.Severity = InfoBarSeverity.Warning;
                ErrorBar.Title = "一个来源没成功";
                ErrorBar.Message = IconSearchService.LastNotice;
                ErrorBar.IsOpen = true;
            }

            // 先把命中的条目按顺序摆上去（每个占位显示进度圈），再逐批补缩略图，
            // 这样“列表什么时候出来”只取决于搜索，不必等几十张图都下载完。
            Busy.IsActive = false;
            EmptyState.Visibility = Visibility.Collapsed;
            ResultList.Visibility = Visibility.Visible;
            ResultHost.MinHeight = 226;

            foreach (var icon in results)
            {
                icon.IsLoading = true;
                _items.Add(icon);
            }

            FluentMotion.FadeSlideIn(ResultHost, 0, 0, 6);

            await FillThumbsAsync(results, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            if (_items.Count == 0)
            {
                ShowEmpty("这个关键词没有可用的图标，换个英文关键词试试");
            }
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
            ErrorBar.Severity = InfoBarSeverity.Error;
            ErrorBar.Title = "在线搜索失败";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
    }

    /// <summary>
    /// 分批取原图 → 渲染 96px 缩略图 → 回填到对应条目。
    /// 渲染出来像素完全一致的（不同集合里画的是同一个 logo）直接从列表里摘掉，
    /// 所以同一屏不会出现两个长得一模一样的图标。
    /// </summary>
    private async Task FillThumbsAsync(List<OnlineIcon> icons, CancellationToken token)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ink = ThumbInk;

        for (var offset = 0; offset < icons.Count; offset += ThumbChunk)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            var chunk = icons.GetRange(offset, Math.Min(ThumbChunk, icons.Count - offset));
            var contents = await IconSearchService.FetchManyAsync(chunk, 256, token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            var rendered = await Task.Run(
                () =>
                {
                    var list = new List<(OnlineIcon Icon, byte[]? Png, bool Blank)>(chunk.Count);
                    foreach (var icon in chunk)
                    {
                        if (token.IsCancellationRequested)
                        {
                            break;
                        }

                        if (!contents.TryGetValue(icon.FullName, out var bytes))
                        {
                            list.Add((icon, null, false));
                            continue;
                        }

                        try
                        {
                            var (png, blank) = RenderThumb(icon, bytes, ink);
                            list.Add((icon, png, blank));
                        }
                        catch (Exception ex)
                        {
                            StartupDiagnostics.Write(ex);
                            list.Add((icon, null, false));
                        }
                    }

                    return list;
                },
                token);

            foreach (var (icon, png, blank) in rendered)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                // 渲染出来是空白（部分 SVG 用了 Skia 不支持的写法）就直接不显示，
                // 留一个空方块比少一个选项更让人困惑。
                if (blank)
                {
                    icon.IsLoading = false;
                    _items.Remove(icon);
                    continue;
                }

                if (png is null || png.Length == 0)
                {
                    icon.IsLoading = false;
                    icon.ThumbFailed = true;
                    continue;
                }

                var key = Convert.ToHexString(
                    System.Security.Cryptography.SHA1.HashData(png));
                if (!seen.Add(key))
                {
                    icon.IsLoading = false;
                    _items.Remove(icon);
                    continue;
                }

                icon.Thumb = await ImageHelper.FromPngAsync(png);
                icon.IsLoading = false;
                if (icon.Thumb is null)
                {
                    icon.ThumbFailed = true;
                }
            }
        }
    }

    /// <summary>
    /// SVG 走光栅化，位图（App Store 的 png）直接解码后缩放。
    /// 第二个返回值表示“渲染出来是空白”，调用方据此把这条结果丢掉。
    /// </summary>
    private static (byte[]? Png, bool Blank) RenderThumb(OnlineIcon icon, byte[] bytes, string ink)
    {
        RasterImage? raster;

        if (icon.Format == "svg" || LooksLikeSvg(bytes))
        {
            var text = System.Text.Encoding.UTF8.GetString(bytes);

            // 单色图标按当前主题的正文色渲染，不然深色主题下一片黑、看不出来。
            var markup = icon.IsColor ? text : IconSearchService.ApplyColor(text, ink);
            raster = ImagePipeline.RenderSvgBytes(System.Text.Encoding.UTF8.GetBytes(markup), 256);
        }
        else
        {
            raster = ImagePipeline.DecodeBytes(bytes);
        }

        if (raster is null)
        {
            return (null, false);
        }

        if (IsNearlyBlank(raster))
        {
            return (null, true);
        }

        // 与最终生成图标走同一套裁切规则：先按原始分辨率裁掉多余留白、按 92% 留边，
        // 再缩到 96。这样列表里每个图标看起来都一样大（也和落到开始菜单后的效果一致）。
        var normalized = ImagePipeline.NormalizeContent(raster);
        return (ImagePipeline.EncodePng(ImagePipeline.RenderSquare(normalized, 96)), false);
    }

    /// <summary>有内容的像素不到 1% 就当作空白（BGRA，alpha 在每像素第 4 字节）。</summary>
    private static bool IsNearlyBlank(RasterImage image)
    {
        var pixels = image.Pixels;
        var visible = 0;
        var total = image.Width * image.Height;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] > 24)
            {
                visible++;
            }
        }

        return total == 0 || visible * 100 < total;
    }

    private static bool LooksLikeSvg(byte[] bytes)
    {
        foreach (var b in bytes.AsSpan(0, Math.Min(bytes.Length, 512)))
        {
            if (b is (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t' or 0xEF or 0xBB or 0xBF)
            {
                continue;
            }

            return b == (byte)'<';
        }

        return false;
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
            ErrorBar.Severity = InfoBarSeverity.Error;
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
            ErrorBar.Severity = InfoBarSeverity.Error;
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




