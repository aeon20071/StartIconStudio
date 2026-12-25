using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using StartIconStudio.Helpers;
using StartIconStudio.Models;
using StartIconStudio.Services;
using StartIconStudio.Services.Ai;

namespace StartIconStudio.Views;

/// <summary>
/// 「AI 制图」页：挑应用 → 挑服务与风格 → 调已配置的制图接口画图标 → 直接落到开始菜单。
/// 结果瓦片用风格预设的代表色做渐变底，所以这一页的图标是彩色的，跟别的页区分开。
/// </summary>
public sealed partial class AiPage : Page
{
    private readonly ObservableCollection<StartApp> _apps = new();
    private readonly ObservableCollection<AiResultItem> _results = new();

    private List<StartApp> _allApps = new();
    private CancellationTokenSource? _cts;
    private bool _appsLoaded;
    private bool _uiBuilt;
    private string _modelProviderId = string.Empty;
    private bool _hydrating;
    private bool _running;

    public AiPage()
    {
        InitializeComponent();
        AppList.ItemsSource = _apps;
        ResultList.ItemsSource = _results;
        Loaded += OnLoaded;

        AppEvents.ContentChanged += () => _appsLoaded = false;
    }

    private IconStylePreset CurrentStyle => IconStyles.ById((StyleBox.SelectedItem as ComboBoxItem)?.Tag as string);

    private AiProfile CurrentProfile => AiProviders.Resolve(AppSettings.Current.AiProvider);

    // ===== 装载 =====

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        FluentMotion.FadeSlideIn(HeaderPanel, 0, 0, 12);
        FluentMotion.FadeSlideIn(ToolbarPanel, 1, 0, 12);

        if (!_uiBuilt)
        {
            _hydrating = true;
            BuildProviderItems();
            BuildStyleItems();
            _hydrating = false;
            _uiBuilt = true;
        }

        SyncModelItems();
        UpdateConfigurationState();
        UpdateSelectionState();

        if (!_appsLoaded)
        {
            await LoadAppsAsync();
        }
    }

    private void BuildProviderItems()
    {
        ProviderBox.Items.Clear();
        foreach (var provider in AiProviders.All)
        {
            var item = new ComboBoxItem { Content = provider.Label, Tag = provider.Id };
            ToolTipService.SetToolTip(item, provider.Hint);
            ProviderBox.Items.Add(item);
        }

        var current = AppSettings.Current.AiProvider;
        ProviderBox.SelectedIndex = Math.Max(0, Array.FindIndex(AiProviders.All, p =>
            string.Equals(p.Id, current, StringComparison.OrdinalIgnoreCase)));
    }

    private void BuildStyleItems()
    {
        StyleBox.Items.Clear();
        foreach (var style in IconStyles.All)
        {
            var item = new ComboBoxItem { Content = style.Label, Tag = style.Id };
            ToolTipService.SetToolTip(item, style.Hint);
            StyleBox.Items.Add(item);
        }

        var current = AppSettings.Current.AiStyle;
        StyleBox.SelectedIndex = Math.Max(0, Array.FindIndex(IconStyles.All, s =>
            string.Equals(s.Id, current, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>模型下拉里的候选来自当前服务商；实际值取用户存下来的那条。</summary>
    private void SyncModelItems()
    {
        var profile = CurrentProfile;

        _hydrating = true;

        // 只有换了服务商才重建候选。缓存页重进时反复 Clear 可编辑下拉，会把已填的模型名抹掉。
        if (!string.Equals(_modelProviderId, profile.Provider.Id, StringComparison.Ordinal))
        {
            ModelBox.Items.Clear();
            foreach (var model in profile.Provider.Models)
            {
                ModelBox.Items.Add(model);
            }

            _modelProviderId = profile.Provider.Id;
        }

        if (profile.Model.Length > 0 && !string.Equals(ModelBox.Text, profile.Model, StringComparison.Ordinal))
        {
            ModelBox.Text = profile.Model;
        }

        _hydrating = false;
    }

    private void UpdateConfigurationState()
    {
        var profile = CurrentProfile;
        var style = CurrentStyle;

        ProviderHint.Text = profile.IsConfigured
            ? $"{profile.Provider.Label} · {profile.Model} · {profile.BaseUrl} — 风格「{style.Label}」：{style.Hint}"
            : $"{profile.Provider.Label} 还没配好：{profile.Provider.Hint}。到「设置 → AI 制图」里填上地址与 Key 再来。";

        MessageBar.IsOpen = false;
        if (!profile.IsConfigured)
        {
            ShowMessage(
                $"AI 制图还没有可用的服务：{profile.Provider.Label} 缺少 {(profile.BaseUrl.Length == 0 ? "接口地址" : "API Key")}。",
                InfoBarSeverity.Warning,
                showSettings: true);
        }

        UpdateSelectionState();
    }

    // ===== 应用列表 =====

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
        var keep = AppList.SelectedItems.OfType<StartApp>().Select(a => a.Id).ToHashSet(StringComparer.Ordinal);

        var filtered = _allApps
            .Where(a => !StartMenuScanner.IsAuxiliary(a, includeAuxiliary))
            .Where(a => query.Length == 0 || a.SearchIndex.Contains(query, StringComparison.Ordinal))
            .ToList();

        _apps.Clear();
        foreach (var app in filtered)
        {
            _apps.Add(app);
        }

        AppList.SelectedItems.Clear();
        foreach (var app in filtered.Where(a => keep.Contains(a.Id)))
        {
            AppList.SelectedItems.Add(app);
        }

        CountText.Text = $"共 {filtered.Count} 项";
        AppEmptyText.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelectionState();
    }

    private void OnAppSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            ApplyAppFilter();
        }
    }

    private void OnSelectAll(object sender, RoutedEventArgs e)
    {
        foreach (var app in _apps)
        {
            if (!AppList.SelectedItems.Contains(app))
            {
                AppList.SelectedItems.Add(app);
            }
        }

        UpdateSelectionState();
    }

    private void OnClearSelection(object sender, RoutedEventArgs e)
    {
        AppList.SelectedItems.Clear();
        UpdateSelectionState();
    }

    private void OnAppSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelectionState();

    private void UpdateSelectionState()
    {
        if (GenerateSelectedButton is null || GenerateAllButton is null)
        {
            return;
        }

        var configured = CurrentProfile.IsConfigured;
        var selected = AppList?.SelectedItems?.Count ?? 0;

        GenerateSelectedButton.IsEnabled = configured && !_running && selected > 0;
        GenerateAllButton.IsEnabled = configured && !_running && _apps.Count > 0;
        StopButton.Visibility = _running ? Visibility.Visible : Visibility.Collapsed;

        if (!_running)
        {
            ProgressText.Text = selected > 0 ? $"已选 {selected} 项" : string.Empty;
        }
    }

    // ===== 服务 / 模型 / 风格 =====

    private void OnProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_hydrating || ProviderBox.SelectedItem is not ComboBoxItem item || item.Tag is not string id)
        {
            return;
        }

        AppSettings.Current.AiProvider = id;
        AppSettings.Current.Save();

        SyncModelItems();
        UpdateConfigurationState();
    }

    private void OnModelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_hydrating)
        {
            return;
        }

        PersistModel(ModelBox.Text);
    }

    private void OnModelSubmitted(ComboBox sender, ComboBoxTextSubmittedEventArgs args) => PersistModel(args.Text);

    private void PersistModel(string? text)
    {
        var model = (text ?? string.Empty).Trim();
        if (model.Length == 0)
        {
            return;
        }

        var providerId = AppSettings.Current.AiProvider;
        var saved = AiProviders.Saved(providerId);
        if (string.Equals(saved.Model, model, StringComparison.Ordinal))
        {
            return;
        }

        saved.Model = model;
        AiProviders.Store(providerId, saved);
        AppSettings.Current.Save();
        UpdateConfigurationState();
    }

    private void OnStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_hydrating || StyleBox.SelectedItem is not ComboBoxItem item || item.Tag is not string id)
        {
            return;
        }

        AppSettings.Current.AiStyle = id;
        AppSettings.Current.Save();
        UpdateConfigurationState();
    }

    // ===== 生成 =====

    private async void OnGenerateSelected(object sender, RoutedEventArgs e)
    {
        var apps = AppList.SelectedItems.OfType<StartApp>().ToList();
        await RunAsync(apps);
    }

    private async void OnGenerateAll(object sender, RoutedEventArgs e)
    {
        await RunAsync(_apps.ToList());
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        ProgressText.Text = "正在停止…";
    }

    private async Task RunAsync(List<StartApp> apps)
    {
        if (_running || apps.Count == 0)
        {
            return;
        }

        var profile = CurrentProfile;
        if (!profile.IsConfigured)
        {
            ShowMessage("先到「设置 → AI 制图」把服务配好。", InfoBarSeverity.Warning, showSettings: true);
            return;
        }

        var style = CurrentStyle;
        if (apps.Count > 1 && !await ConfirmBulkAsync(apps.Count, style, profile))
        {
            return;
        }

        _running = true;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        RunRing.IsActive = true;
        MessageBar.IsOpen = false;
        ResultHint.Text = $"正在用「{style.Label}」画 {apps.Count} 个图标…";
        ResultEmpty.Visibility = Visibility.Collapsed;
        UpdateSelectionState();

        var done = 0;
        var failed = 0;

        try
        {
            foreach (var app in apps)
            {
                token.ThrowIfCancellationRequested();
                ProgressText.Text = $"{done + 1}/{apps.Count} · {app.Name}";

                AiIconResult result;
                try
                {
                    result = await AiIconService.DrawAndApplyAsync(app, style, profile, token);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    StartupDiagnostics.Write(ex);
                    result = new AiIconResult(false, ex.Message, null, null);
                }

                var item = await AiResultItem.FromAsync(app, style, result);
                _results.Insert(0, item);

                done++;
                if (result.Success)
                {
                    await RefreshAppIconAsync(app);
                }
                else
                {
                    failed++;
                }
            }
        }
        catch (OperationCanceledException)
        {
            failed += Math.Max(0, apps.Count - done);
        }
        finally
        {
            _running = false;
            RunRing.IsActive = false;
            _cts?.Dispose();
            _cts = null;

            ResultHint.Text = failed == 0
                ? $"这一轮完成 {done} 个，全部成功。"
                : $"这一轮完成 {done} 个，其中 {failed} 个没成功（把鼠标停在瓦片上能看到原因）。";

            UpdateSelectionState();

            if (done > 0)
            {
                AppEvents.RaiseContentChanged();
            }

            if (failed > 0)
            {
                ShowMessage(
                    done == 0
                        ? "一个都没画出来，检查服务配置或网络。"
                        : $"{failed} 个没能完成，详情见结果瓦片的提示。",
                    failed == done ? InfoBarSeverity.Error : InfoBarSeverity.Warning);
            }
            else if (done > 0)
            {
                ShowMessage($"已重画并应用 {done} 个图标，需要的话可在「备份与还原」里撤回。", InfoBarSeverity.Success);
            }
        }
    }

    private async Task<bool> ConfirmBulkAsync(int count, IconStylePreset style, AiProfile profile)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"要画 {count} 个图标吗？",
            Content = new TextBlock
            {
                Text = $"将会连续调用 {count} 次「{profile.Provider.Label}」的制图接口（风格：{style.Label}），"
                       + "在线服务按张计费，可能产生费用。画完会直接替换这些应用的图标，之后可以在「备份与还原」里撤回。",
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = "开始生成",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private static async Task RefreshAppIconAsync(StartApp app)
    {
        var apps = new List<StartApp> { app };
        StartMenuScanner.LoadDetails(apps, 64);
        app.IconSource = await ImageHelper.FromPngAsync(app.IconPng);
    }

    private void OnClearResults(object sender, RoutedEventArgs e)
    {
        _results.Clear();
        ResultEmpty.Visibility = Visibility.Visible;
        ResultHint.Text = "已经清空，图标本身不会撤回。";
    }

    // ===== 提示 =====

    private void ShowMessage(string message, InfoBarSeverity severity, bool showSettings = false)
    {
        MessageBar.Severity = severity;
        MessageBar.Message = message;
        MessageBar.ActionButton = showSettings
            ? BuildSettingsButton()
            : null;
        MessageBar.IsOpen = true;
    }

    private Button BuildSettingsButton()
    {
        var button = new Button { Content = "打开设置" };
        button.Click += (_, _) => App.Host?.NavigateTo("settings");
        return button;
    }
}
