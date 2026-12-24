using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using StartIconStudio.Dialogs;
using StartIconStudio.Helpers;
using StartIconStudio.Models;
using StartIconStudio.Services;

namespace StartIconStudio.Views;

public sealed partial class AppsPage : Page
{
    private readonly ObservableCollection<StartApp> _view = new();
    private CollectionViewSource? _groupedSource;
    private List<StartApp> _all = new();
    private List<ReapplyItem> _drift = new();
    private bool _loading;
    private bool _loaded;
    private bool _dirty;
    private bool _grouped;
    private bool _repairing;

    public AppsPage()
    {
        InitializeComponent();
        AppList.ItemsSource = _view;
        _groupedSource = Resources["GroupedApps"] as CollectionViewSource;
        Loaded += OnLoaded;

        // 在其它页面改了图标 / 删了快捷方式之后，回到本页要重新扫描，不能拿旧列表糊弄。
        AppEvents.ContentChanged += OnContentChanged;
    }

    private void OnContentChanged() => _dirty = true;

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        if (_loaded && _dirty && !_loading)
        {
            _dirty = false;
            _ = ReloadAsync();
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loaded)
        {
            return;
        }

        FluentMotion.FadeSlideIn(HeaderPanel, 0, 0, 12);
        FluentMotion.FadeSlideIn(ToolbarPanel, 1, 0, 12);
        await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        LoadingRing.IsActive = true;
        RefreshButton.IsEnabled = false;
        MessageBar.IsOpen = false;
        EmptyPanel.Visibility = Visibility.Collapsed;

        try
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var apps = await Task.Run(() => StaRunner.Run(StartMenuScanner.Scan));
            var scanMs = stopwatch.ElapsedMilliseconds;

            await Task.Run(() => StartMenuScanner.LoadDetails(apps));
            var iconMs = stopwatch.ElapsedMilliseconds;

            foreach (var app in apps)
            {
                app.IconSource = await ImageHelper.FromPngAsync(app.IconPng);
            }

            StartupDiagnostics.Log(
                $"PERF apps={apps.Count} scan={scanMs}ms icons={iconMs - scanMs}ms bitmap={stopwatch.ElapsedMilliseconds - iconMs}ms");

            _all = apps;
            _loaded = true;
            ApplyFilter();
            await CheckDriftAsync();
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            ShowMessage("扫描开始菜单失败：" + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _loading = false;
            LoadingRing.IsActive = false;
            RefreshButton.IsEnabled = true;

            // 空状态依赖 _loading，必须等 _loading 复位后再刷一次，否则空列表永远不显示提示。
            if (_loaded)
            {
                ApplyFilter();
            }
        }
    }

    private void ApplyFilter()
    {
        // 控件在 XAML 解析阶段就会触发 SelectionChanged，此时同名控件尚未赋值。
        if (CountText is null || EmptyPanel is null || SearchBox is null || FilterBar is null)
        {
            return;
        }

        var query = SearchBox.Text?.Trim().ToLowerInvariant() ?? string.Empty;
        var tag = (FilterBar.SelectedItem as SelectorBarItem)?.Tag as string ?? "all";
        var includeAuxiliary = AppSettings.Current.IncludeAuxiliary;

        var filtered = _all
            .Where(a => !StartMenuScanner.IsAuxiliary(a, includeAuxiliary))
            .Where(a => tag switch
            {
                "user" => !a.IsAllUsers,
                "machine" => a.IsAllUsers,
                "custom" => a.IsCustomized,
                _ => true,
            })
            .Where(a => query.Length == 0 || a.SearchIndex.Contains(query, StringComparison.Ordinal))
            .ToList();

        if (_grouped && _groupedSource is not null)
        {
            var groups = filtered
                .GroupBy(a => a.PublisherLabel, StringComparer.CurrentCultureIgnoreCase)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => new AppGroup(
                    g.Key,
                    g.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)))
                .ToList();

            _groupedSource.Source = groups;
            var groupedView = _groupedSource.View;
            if (!ReferenceEquals(AppList.ItemsSource, groupedView))
            {
                AppList.ItemsSource = groupedView;
            }

            CountText.Text = $"共 {_all.Count} 项 · {groups.Count} 位开发者";
        }
        else
        {
            _view.Clear();
            foreach (var app in filtered)
            {
                _view.Add(app);
            }

            if (!ReferenceEquals(AppList.ItemsSource, _view))
            {
                AppList.ItemsSource = _view;
            }

            CountText.Text = $"共 {_all.Count} 项 · 显示 {filtered.Count} 项";
        }

        EmptyPanel.Visibility = filtered.Count == 0 && !_loading ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnGroupToggleChanged(object sender, RoutedEventArgs e)
    {
        _grouped = GroupToggle.IsChecked == true;
        ApplyFilter();
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            ApplyFilter();
        }
    }

    private void OnFilterChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args) => ApplyFilter();

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await ReloadAsync();

    private async void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StartApp app)
        {
            await ShowEditorAsync(app);
        }
    }

    private async void OnEditClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is StartApp app)
        {
            await ShowEditorAsync(app);
        }
    }

    private async Task ShowEditorAsync(StartApp app)
    {
        var dialog = new AppEditorDialog(app)
        {
            XamlRoot = XamlRoot,
        };

        var result = await dialog.ShowAsync();
        if (dialog.HasChanges || result == ContentDialogResult.Primary)
        {
            await RefreshIconAsync(app);
            ApplyFilter();
        }

        if (!string.IsNullOrEmpty(dialog.ResultMessage))
        {
            ShowMessage(dialog.ResultMessage, dialog.LastSucceeded ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        }
    }

    private async Task RefreshIconAsync(StartApp app)
    {
        var png = await Task.Run(() => StaRunner.Run(() => IconPreview.Resolve(app, 64)));
        if (png is not null)
        {
            app.IconPng = png;
            app.IconSource = await ImageHelper.FromPngAsync(png);
        }
    }

    private void ShowMessage(string message, InfoBarSeverity severity)
    {
        MessageBar.Severity = severity;
        MessageBar.Message = message;
        MessageBar.IsOpen = true;
    }

    // ===== 更新后被换回原图标 → 一键换回 =====

    private async Task CheckDriftAsync()
    {
        try
        {
            _drift = await Task.Run(() => StaRunner.Run(ReapplyService.Scan));
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            _drift = new List<ReapplyItem>();
        }

        if (RepairText is null)
        {
            return;
        }

        RepairText.Text = _drift.Count > 0 ? $"修复图标 · {_drift.Count}" : "修复图标";

        if (_drift.Count > 0)
        {
            ShowMessage(
                $"检测到 {_drift.Count} 个应用的自定义外观在软件更新后回到了原样，点「修复图标」可以一次性换回来。",
                InfoBarSeverity.Informational);
        }
    }

    private async void OnRepairClick(object sender, RoutedEventArgs e)
    {
        if (_loading || _repairing)
        {
            return;
        }

        var items = _drift;
        if (items.Count == 0)
        {
            items = await Task.Run(() => StaRunner.Run(ReapplyService.Scan));
            _drift = items;
        }

        if (items.Count == 0)
        {
            ShowMessage("所有自定义图标都还在位，没有需要修复的条目。", InfoBarSeverity.Success);
            return;
        }

        var picture = new StackPanel { Spacing = 12 };
        picture.Children.Add(new TextBlock
        {
            Text = $"下面 {items.Count} 个条目曾经换过图标或名字，现在又回到了系统默认外观。修复会把它们改回你之前设置的样子。",
            Style = (Style)Application.Current.Resources["StudioBodyText"],
        });

        var rows = new StackPanel { Spacing = 8 };
        foreach (var item in items.Take(8))
        {
            var row = new StackPanel { Spacing = 2 };
            row.Children.Add(new TextBlock
            {
                Text = item.Title,
                Style = (Style)Application.Current.Resources["StudioItemTitle"],
            });
            row.Children.Add(new TextBlock
            {
                Text = item.IconLost && item.NameLost
                    ? "图标与名称都被换回原样"
                    : item.IconLost ? "图标被换回原样" : "名称被换回原样",
                Style = (Style)Application.Current.Resources["StudioMetaText"],
            });
            rows.Children.Add(row);
        }

        if (items.Count > 8)
        {
            rows.Children.Add(new TextBlock
            {
                Text = $"还有 {items.Count - 8} 个…",
                Style = (Style)Application.Current.Resources["StudioMetaText"],
            });
        }

        picture.Children.Add(new ScrollViewer
        {
            MaxHeight = 260,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = rows,
        });

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"换回自定义外观（{items.Count} 项）",
            Content = picture,
            PrimaryButtonText = "全部换回",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        _repairing = true;
        RepairButton.IsEnabled = false;
        LoadingRing.IsActive = true;

        var succeeded = 0;
        var failures = new List<string>();

        try
        {
            foreach (var item in items)
            {
                var result = await Task.Run(() => StaRunner.Run(() => ReapplyService.Reapply(item)));
                if (result.Success)
                {
                    succeeded++;
                }
                else
                {
                    failures.Add($"{item.Title}：{result.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            failures.Add("异常：" + ex.Message);
        }
        finally
        {
            _repairing = false;
            RepairButton.IsEnabled = true;
            LoadingRing.IsActive = false;
        }

        ShellRefresh.NotifyChanged();
        AppEvents.RaiseContentChanged();

        if (succeeded > 0)
        {
            await ReloadAsync();
        }
        else
        {
            await CheckDriftAsync();
        }

        if (failures.Count == 0)
        {
            ShowMessage($"已把 {succeeded} 个条目换回自定义外观，开始菜单会在几秒内刷新。", InfoBarSeverity.Success);
        }
        else
        {
            ShowMessage(
                $"已修复 {succeeded} 个，{failures.Count} 个失败。首个失败原因：{failures[0]}",
                InfoBarSeverity.Warning);
        }
    }
}
