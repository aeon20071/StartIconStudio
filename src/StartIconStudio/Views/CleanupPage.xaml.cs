using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using StartIconStudio.Helpers;
using StartIconStudio.Models;
using StartIconStudio.Services;

namespace StartIconStudio.Views;

public sealed partial class CleanupPage : Page
{
    private readonly ObservableCollection<CleanupItem> _view = new();
    private CleanupReport _report = new();
    private bool _loading;
    private bool _loaded;
    private bool _dirty;

    public CleanupPage()
    {
        InitializeComponent();
        ItemList.ItemsSource = _view;
        Loaded += OnLoaded;
        AppEvents.ContentChanged += () => _dirty = true;
    }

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
        FluentMotion.FadeSlideIn(SummaryPanel, 2, 0, 12);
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
            var report = await Task.Run(() => StaRunner.Run(CleanupService.Scan));
            await Task.Run(() => CleanupService.LoadIcons(report.All));

            foreach (var item in report.All)
            {
                item.IconSource = await ImageHelper.FromPngAsync(item.IconPng);
            }

            _report = report;
            _loaded = true;

            DuplicateCount.Text = report.Duplicates.Count.ToString();
            UninstallCount.Text = report.Uninstallers.Count.ToString();
            CleanDuplicatesButton.IsEnabled = report.Duplicates.Count > 0;
            CleanUninstallButton.IsEnabled = report.Uninstallers.Count > 0;

            if (report.ProtectedCount > 0)
            {
                ShowMessage(
                    $"有 {report.ProtectedCount} 个条目正在被「替换图标」使用，为了让还原始终可用，整理时会跳过它们。",
                    InfoBarSeverity.Informational);
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            ShowMessage("扫描失败：" + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _loading = false;
            LoadingRing.IsActive = false;
            RefreshButton.IsEnabled = true;

            if (_loaded)
            {
                ApplyFilter();
            }
        }
    }

    private void ApplyFilter()
    {
        if (CountText is null || EmptyPanel is null || CategoryBar is null)
        {
            return;
        }

        var tag = (CategoryBar.SelectedItem as SelectorBarItem)?.Tag as string ?? "all";
        var items = tag switch
        {
            "duplicate" => _report.Duplicates,
            "uninstaller" => _report.Uninstallers,
            _ => _report.All
                .OrderBy(i => i.Reason)
                .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
        };

        _view.Clear();
        foreach (var item in items)
        {
            _view.Add(item);
        }

        CountText.Text = _report.AutoDeletableCount == 0
            ? "没有需要整理的条目"
            : $"共发现 {_report.AutoDeletableCount} 处 · 显示 {items.Count} 处";

        EmptyPanel.Visibility = items.Count == 0 && !_loading ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnCategoryChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args) => ApplyFilter();

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await ReloadAsync();

    private async void OnCleanDuplicatesClick(object sender, RoutedEventArgs e)
    {
        var items = _report.Duplicates.ToList();
        await ConfirmAndDeleteAsync(
            items,
            "重复快捷方式",
            "每组保留路径最短的一项，下面这些是多余的副本。");
    }

    private async void OnCleanUninstallClick(object sender, RoutedEventArgs e)
    {
        var items = _report.Uninstallers.ToList();
        await ConfirmAndDeleteAsync(
            items,
            "卸载入口",
            "删掉的是卸载程序自己的快捷方式；要卸载时仍然可以从「设置 → 应用」里操作。");
    }

    private async void OnDeleteItemClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CleanupItem item)
        {
            return;
        }

        await ConfirmAndDeleteAsync(new List<CleanupItem> { item }, item.ReasonText, string.Empty);
    }

    /// <summary>删除前必须过一次醒目的确认：说明影响范围 + 逐个列出要删的文件。</summary>
    private async Task ConfirmAndDeleteAsync(List<CleanupItem> items, string kind, string note)
    {
        if (items.Count == 0)
        {
            return;
        }

        var panel = new StackPanel { Spacing = 12 };

        panel.Children.Add(new InfoBar
        {
            Severity = InfoBarSeverity.Warning,
            IsOpen = true,
            IsClosable = false,
            Title = "只会删除开始菜单里的快捷方式",
            Message = "程序本体不受影响，删除的文件会进入回收站，可随时还原。",
        });

        if (!string.IsNullOrEmpty(note))
        {
            panel.Children.Add(new TextBlock
            {
                Text = note,
                Style = (Style)Application.Current.Resources["StudioBodyText"],
            });
        }

        panel.Children.Add(new TextBlock
        {
            Text = $"将删除 {items.Count} 个文件：",
            Style = (Style)Application.Current.Resources["StudioStrongMetaText"],
        });

        var lines = new StackPanel { Spacing = 6 };
        foreach (var item in items.Take(80))
        {
            lines.Children.Add(new TextBlock
            {
                Text = item.LnkPath,
                Style = (Style)Application.Current.Resources["StudioMonoText"],
                TextWrapping = TextWrapping.Wrap,
            });
        }

        if (items.Count > 80)
        {
            lines.Children.Add(new TextBlock
            {
                Text = $"……另外 {items.Count - 80} 个",
                Style = (Style)Application.Current.Resources["StudioMetaText"],
            });
        }

        panel.Children.Add(new ScrollViewer
        {
            Content = lines,
            MaxHeight = 220,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        });

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"清理 {items.Count} 个{kind}？",
            Content = panel,
            PrimaryButtonText = $"删除 {items.Count} 项",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.None,
            PrimaryButtonStyle = (Style)Application.Current.Resources["StudioDangerButton"],
        };

        DangerDialog.Style(dialog);

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        await DeleteAsync(items, kind);
    }

    private async Task DeleteAsync(List<CleanupItem> items, string kind)
    {
        LoadingRing.IsActive = true;
        LoadingRing.Visibility = Visibility.Visible;

        try
        {
            var paths = items.Select(i => i.LnkPath).ToList();
            var result = await Task.Run(() => ShellRecycle.Delete(paths));
            var deleted = result.Recycled + result.HardDeleted;

            if (result.Failed.Count > 0)
            {
                ShowMessage(
                    $"已删除 {deleted} 个{kind}，{result.Failed.Count} 个删除失败（可能被占用）：{Path.GetFileName(result.Failed[0])}",
                    InfoBarSeverity.Warning);
            }
            else
            {
                ShowMessage($"已删除 {deleted} 个{kind}，开始菜单会在几秒内更新。", InfoBarSeverity.Success);
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            ShowMessage("删除失败：" + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            LoadingRing.IsActive = false;
            LoadingRing.Visibility = Visibility.Collapsed;
        }

        await ReloadAsync();
    }

    private void ShowMessage(string message, InfoBarSeverity severity)
    {
        MessageBar.Severity = severity;
        MessageBar.Message = message;
        MessageBar.IsOpen = true;
    }
}
