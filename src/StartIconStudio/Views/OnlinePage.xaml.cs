using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using StartIconStudio.Helpers;
using StartIconStudio.Models;
using StartIconStudio.Services;

namespace StartIconStudio.Views;

/// <summary>
/// 「在线图标」页：一页里同时解决“找图”和“替换”。
/// 左边是从各图标源搜出来的结果，右边是开始菜单应用列表，选中两边点一下就落到 .lnk 上。
/// </summary>
public sealed partial class OnlinePage : Page
{
    private const int MaxResults = 80;
    private const int ThumbChunk = 12;
    private const double MinTileWidth = 88;

    private readonly ObservableCollection<OnlineIcon> _icons = new();
    private readonly ObservableCollection<StartApp> _apps = new();

    private List<StartApp> _allApps = new();
    private CancellationTokenSource? _searchCts;
    private double _hostWidth;
    private bool _applying;
    private bool _appsLoaded;

    public OnlinePage()
    {
        InitializeComponent();
        ResultList.ItemsSource = _icons;
        AppList.ItemsSource = _apps;
        Loaded += OnLoaded;

        AppEvents.ContentChanged += OnContentChanged;
    }

    private string ThumbInk => ActualTheme == ElementTheme.Light ? "1B1B1B" : "FFFFFF";

    private string? SelectedColor => (ColorBox.SelectedItem as ComboBoxItem)?.Tag as string;

    private string? SelectedSourceId => (SourceBox.SelectedItem as ComboBoxItem)?.Tag as string;

    private void OnContentChanged() => _appsLoaded = false;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        FluentMotion.FadeSlideIn(HeaderPanel, 0, 0, 12);
        FluentMotion.FadeSlideIn(ToolbarPanel, 1, 0, 12);

        if (ColorBox.SelectedIndex < 0)
        {
            ColorBox.SelectedIndex = 0;
        }

        BuildSourceItems();
        UpdateApplyState();

        if (!_appsLoaded)
        {
            await LoadAppsAsync();
        }
    }

    private void BuildSourceItems()
    {
        var previous = SelectedSourceId;

        SourceBox.Items.Clear();
        SourceBox.Items.Add(new ComboBoxItem
        {
            Content = "全部来源",
            Tag = IconSearchService.AllSourcesId,
        });

        foreach (var source in IconSearchService.Sources)
        {
            var item = new ComboBoxItem { Content = source.Label, Tag = source.Id };
            ToolTipService.SetToolTip(item, source.Hint);
            SourceBox.Items.Add(item);
        }

        var index = 0;
        if (!string.IsNullOrEmpty(previous))
        {
            for (var i = 0; i < SourceBox.Items.Count; i++)
            {
                if (SourceBox.Items[i] is ComboBoxItem candidate &&
                    string.Equals(candidate.Tag as string, previous, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    break;
                }
            }
        }

        SourceBox.SelectedIndex = index;
    }

    // ===== 右边：开始菜单应用 =====

    private async Task LoadAppsAsync()
    {
        AppRing.IsActive = true;

        try
        {
            var apps = await Task.Run(() => StaRunner.Run(StartMenuScanner.Scan));
            await Task.Run(() => StartMenuScanner.LoadDetails(apps));

            foreach (var app in apps)
            {
                app.IconSource = await ImageHelper.FromPngAsync(app.IconPng);
            }

            _allApps = apps;
            _appsLoaded = true;
            ApplyAppFilter();
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            ShowMessage("扫描开始菜单失败：" + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            AppRing.IsActive = false;
        }
    }

    private void ApplyAppFilter()
    {
        if (AppList is null || AppEmptyText is null)
        {
            return;
        }

        var query = AppSearchBox?.Text?.Trim().ToLowerInvariant() ?? string.Empty;
        var includeAuxiliary = AppSettings.Current.IncludeAuxiliary;

        var filtered = _allApps
            .Where(a => !StartMenuScanner.IsAuxiliary(a, includeAuxiliary))
            .Where(a => query.Length == 0 || a.SearchIndex.Contains(query, StringComparison.Ordinal))
            .ToList();

        var selected = AppList.SelectedItem as StartApp;

        _apps.Clear();
        foreach (var app in filtered)
        {
            _apps.Add(app);
        }

        // 搜索把刚选中的条目过滤掉了，就清掉选择，避免“看不见还在用”。
        if (selected is not null && _apps.Contains(selected))
        {
            AppList.SelectedItem = selected;
        }
        else
        {
            AppList.SelectedItem = null;
        }

        AppEmptyText.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateApplyState();
    }

    private void OnAppSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            ApplyAppFilter();
        }
    }

    private void OnAppSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AppList.SelectedItem is StartApp app)
        {
            TargetText.Text = $"替换：{app.Name} · {app.ScopeLabel}"
                + (app.IsCustomized ? "（已自定义过，会覆盖当前图标）" : string.Empty);
        }
        else
        {
            TargetText.Text = "还没有选中要替换的应用";
        }

        UpdateApplyState();
    }

    // ===== 左边：搜索结果 =====

    private void OnResultHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        _hostWidth = e.NewSize.Width;
        RelayoutTiles();
    }

    private void RelayoutTiles()
    {
        if (_hostWidth <= 0)
        {
            return;
        }

        TileGridLayout.ApplyWhenReady(ResultList, _hostWidth, MinTileWidth);
    }

    private void OnSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SourceBox.SelectedIndex < 0)
        {
            return;
        }

        var query = SearchBox.Text?.Trim();
        if (!string.IsNullOrEmpty(query))
        {
            _ = SearchAsync(query);
        }
    }

    private void OnColorChanged(object sender, SelectionChangedEventArgs e)
    {
        // 换色只影响最终取图，缩略图保持原样，避免每次都重新拉一遍。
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

        Busy.IsActive = true;
        SearchRing.IsActive = true;
        EmptyState.Visibility = Visibility.Collapsed;
        ResultList.Visibility = Visibility.Collapsed;
        MessageBar.IsOpen = false;
        _icons.Clear();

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

            var notice = IconSearchService.LastNotice;
            if (!string.IsNullOrWhiteSpace(notice))
            {
                ShowMessage(notice, InfoBarSeverity.Warning);
            }

            if (results.Count == 0)
            {
                Busy.IsActive = false;
                SearchRing.IsActive = false;
                ShowEmpty($"没有找到「{query}」相关的图标", "换个英文关键词试试；也可以在编辑框里的「粘贴链接」用图片地址直接下载。");
                return;
            }

            Busy.IsActive = false;
            EmptyState.Visibility = Visibility.Collapsed;
            ResultList.Visibility = Visibility.Visible;

            foreach (var icon in results)
            {
                icon.IsLoading = true;
                _icons.Add(icon);
            }

            DispatcherQueue?.TryEnqueue(RelayoutTiles);
            FluentMotion.FadeSlideIn(ResultHost, 0, 0, 6);

            await FillThumbsAsync(_icons.ToList(), cts.Token);

            if (_icons.Count == 0 && !cts.IsCancellationRequested)
            {
                ShowEmpty("这个关键词没有可用的图标", "换个英文关键词试试。");
            }
        }
        catch (OperationCanceledException)
        {
            // 新的搜索把旧的顶掉了，什么也不用做。
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            ShowEmpty("搜索失败", ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_searchCts, cts))
            {
                Busy.IsActive = false;
                SearchRing.IsActive = false;
            }
        }
    }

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
                            var (png, blank) = OnlineThumb.Render(icon, bytes, ink);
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

                if (blank)
                {
                    icon.IsLoading = false;
                    _icons.Remove(icon);
                    continue;
                }

                if (png is null || png.Length == 0)
                {
                    icon.IsLoading = false;
                    icon.ThumbFailed = true;
                    continue;
                }

                var key = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(png));
                if (!seen.Add(key))
                {
                    icon.IsLoading = false;
                    _icons.Remove(icon);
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

    private void OnIconSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateApplyState();

    private void UpdateApplyState()
    {
        if (ApplyButton is null)
        {
            return;
        }

        var hasIcon = ResultList?.SelectedItem is OnlineIcon;
        var hasApp = AppList?.SelectedItem is StartApp;
        ApplyButton.IsEnabled = hasIcon && hasApp && !_applying;
    }

    // ===== 应用 =====

    private async void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (_applying)
        {
            return;
        }

        if (ResultList.SelectedItem is not OnlineIcon icon || AppList.SelectedItem is not StartApp app)
        {
            return;
        }

        _applying = true;
        UpdateApplyState();
        MessageBar.IsOpen = false;
        Busy.IsActive = true;

        try
        {
            var path = await IconSearchService.SaveAsync(icon, SelectedColor, CancellationToken.None);

            var result = await Task.Run(() => StaRunner.Run(() => CustomizeService.Apply(
                app,
                null,
                path,
                AppSettings.Current.SelectedSizes,
                AppSettings.Current.ContentScale)));

            if (result.Success)
            {
                await RefreshAppIconAsync(app);
                ApplyAppFilter();
                AppEvents.RaiseContentChanged();
                ShowMessage($"{app.Name}：{result.Message}", InfoBarSeverity.Success);
            }
            else
            {
                ShowMessage(
                    result.NeedsElevation
                        ? result.Message + "（可以点设置页的「以管理员身份重启」）"
                        : result.Message,
                    InfoBarSeverity.Warning);
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            ShowMessage("替换失败：" + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _applying = false;
            Busy.IsActive = false;
            UpdateApplyState();
        }
    }

    private static async Task RefreshAppIconAsync(StartApp app)
    {
        var apps = new List<StartApp> { app };
        StartMenuScanner.LoadDetails(apps, 64);
        app.IconSource = await ImageHelper.FromPngAsync(app.IconPng);
    }

    private void ShowEmpty(string title, string hint)
    {
        EmptyText.Text = title;
        EmptyHint.Text = hint;
        EmptyState.Visibility = Visibility.Visible;
        ResultList.Visibility = Visibility.Collapsed;
        Busy.IsActive = false;
    }

    private void ShowMessage(string message, InfoBarSeverity severity)
    {
        MessageBar.Severity = severity;
        MessageBar.Message = message;
        MessageBar.IsOpen = true;
    }
}
