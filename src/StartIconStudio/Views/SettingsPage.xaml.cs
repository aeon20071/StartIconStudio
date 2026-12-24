using System.Diagnostics;
using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using StartIconStudio.Helpers;
using StartIconStudio.Services;

namespace StartIconStudio.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        FluentMotion.FadeSlideIn(HeaderPanel, 0, 0, 12);

        ThemeBox.SelectedIndex = Math.Clamp(AppSettings.Current.Theme, 0, 2);
        AuxiliarySwitch.IsOn = AppSettings.Current.IncludeAuxiliary;

        var elevated = Permissions.IsElevated;
        ElevationText.Text = elevated
            ? "已以管理员身份运行，可以修改「所有用户」开始菜单里的条目。"
            : "普通权限。修改「所有用户」开始菜单条目会失败，需要管理员权限。";
        ElevateButton.IsEnabled = !elevated;
        ElevateButton.Visibility = elevated ? Visibility.Collapsed : Visibility.Visible;

        DataPathText.Text = CustomizationStore.Root;
        VersionText.Text = "版本 " + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");

        var key = AppSettings.Current.MacOsIconsApiKey?.Trim() ?? string.Empty;
        MacOsIconsKeyBox.Text = key;
        MacOsIconsSaveButton.IsEnabled = false;
        MacOsIconsStatusText.Text = key.Length == 0
            ? "未配置（该源不会出现在在线查找里）"
            : "已配置。在线查找图标的下拉框里会出现「macOSicons」（免费额度 50 次/月）。";
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeBox.SelectedItem is not ComboBoxItem item || item.Tag is not string tag)
        {
            return;
        }

        AppSettings.Current.Theme = int.TryParse(tag, out var value) ? value : 0;
        AppSettings.Current.Save();
        App.ApplyTheme();
    }

    private void OnAuxiliaryToggled(object sender, RoutedEventArgs e)
    {
        if (AuxiliarySwitch is null)
        {
            return;
        }

        AppSettings.Current.IncludeAuxiliary = AuxiliarySwitch.IsOn;
        AppSettings.Current.Save();
    }

    private void OnElevateClick(object sender, RoutedEventArgs e)
    {
        if (!Permissions.RelaunchElevated())
        {
            ShowStatus("无法提升权限，可能被用户取消。", InfoBarSeverity.Warning);
            return;
        }

        Application.Current.Exit();
    }

    private void OnRefreshCacheClick(object sender, RoutedEventArgs e)
    {
        ShellRefresh.NotifyChanged();
        ShowStatus("已广播刷新请求，开始菜单通常会在 3–5 秒内更新。", InfoBarSeverity.Success);
    }

    private void OnClearCacheClick(object sender, RoutedEventArgs e)
    {
        IconExtractor.ClearCache();
        ShowStatus("图标缓存已清空，返回“应用”页刷新即可重建。", InfoBarSeverity.Success);
    }

    private void OnOpenDataClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(CustomizationStore.Root);
            Process.Start(new ProcessStartInfo("explorer.exe", CustomizationStore.Root) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }

    private async void OnChangeDataRootClick(object sender, RoutedEventArgs e)
    {
        // 直接给一个可编辑的路径框：既能点「浏览」挑，也能把路径粘进来。
        var pathBox = new TextBox
        {
            Text = CustomizationStore.Root,
            PlaceholderText = @"例如 D:\StartIconStudioData",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var browseButton = new Button { Content = "浏览…" };
        var pathRow = new Grid { ColumnSpacing = 8 };
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pathRow.Children.Add(pathBox);
        Grid.SetColumn(browseButton, 1);
        pathRow.Children.Add(browseButton);

        var status = new InfoBar
        {
            IsOpen = false,
            IsClosable = false,
        };

        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(new TextBlock
        {
            Text = "图标、备份与自定义记录会整体迁移到新的位置。",
            Style = (Style)Application.Current.Resources["StudioBodyText"],
            TextWrapping = TextWrapping.Wrap,
        });
        body.Children.Add(pathRow);
        body.Children.Add(new TextBlock
        {
            Text = "迁移后旧位置不再保留副本；正在被其它程序占用的文件会留在原处。留空恢复默认位置。",
            Style = (Style)Application.Current.Resources["StudioMetaText"],
            TextWrapping = TextWrapping.Wrap,
        });
        body.Children.Add(status);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "数据目录",
            Content = body,
            PrimaryButtonText = "迁移到这里",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = true,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 620d;

        browseButton.Click += async (_, _) =>
        {
            var picked = await WindowHelper.PickFolderAsync();
            if (!string.IsNullOrWhiteSpace(picked))
            {
                pathBox.Text = picked;
            }
        };

        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var target = pathBox.Text?.Trim() ?? string.Empty;
            var deferral = args.GetDeferral();
            try
            {
                args.Cancel = true;

                // 留空 = 回到默认位置。
                var effective = target.Length == 0 ? AppPaths.DefaultRoot : target;

                if (target.Length > 0 && !Path.IsPathFullyQualified(target))
                {
                    status.Severity = InfoBarSeverity.Error;
                    status.Message = "请填写完整的绝对路径，例如 D:\\StartIconStudioData。";
                    status.IsOpen = true;
                    return;
                }

                if (string.Equals(Path.GetFullPath(effective), Path.GetFullPath(CustomizationStore.Root), StringComparison.OrdinalIgnoreCase))
                {
                    status.Severity = InfoBarSeverity.Informational;
                    status.Message = "图标已经在这个目录里了。";
                    status.IsOpen = true;
                    return;
                }

                dialog.IsPrimaryButtonEnabled = false;
                status.Severity = InfoBarSeverity.Informational;
                status.Message = "正在迁移…";
                status.IsOpen = true;

                var (ok, message, _) = await Task.Run(() => DataRootService.ChangeRoot(effective));
                if (!ok)
                {
                    status.Severity = InfoBarSeverity.Error;
                    status.Message = message;
                    status.IsOpen = true;
                    return;
                }

                args.Cancel = false;
                DataPathText.Text = CustomizationStore.Root;
                ShowStatus(message, InfoBarSeverity.Success);
            }
            catch (Exception ex)
            {
                StartupDiagnostics.Write(ex);
                status.Severity = InfoBarSeverity.Error;
                status.Message = ex.Message;
                status.IsOpen = true;
            }
            finally
            {
                dialog.IsPrimaryButtonEnabled = true;
                deferral.Complete();
            }
        };

        await dialog.ShowAsync();
    }

    private void ShowStatus(string message, InfoBarSeverity severity)
    {
        StatusBar.Severity = severity;
        StatusBar.Message = message;
        StatusBar.IsOpen = true;
    }

    private void OnOpenMacOsIconsDashboard(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://macosicons.com/zh/developers/dashboard")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            ShowStatus("打不开浏览器：" + ex.Message, InfoBarSeverity.Error);
        }
    }

    private void OnMacOsIconsKeyChanged(object sender, TextChangedEventArgs e)
    {
        if (MacOsIconsSaveButton is null)
        {
            return;
        }

        var typed = MacOsIconsKeyBox.Text?.Trim() ?? string.Empty;
        var saved = AppSettings.Current.MacOsIconsApiKey?.Trim() ?? string.Empty;
        MacOsIconsSaveButton.IsEnabled = !string.Equals(typed, saved, StringComparison.Ordinal);
    }

    private void OnSaveMacOsIconsKey(object sender, RoutedEventArgs e)
    {
        var key = MacOsIconsKeyBox.Text?.Trim() ?? string.Empty;
        AppSettings.Current.MacOsIconsApiKey = key.Length == 0 ? null : key;
        AppSettings.Current.Save();

        // 让在线查找的下拉框立刻反映“有没有这个源”。
        IconSearchService.RefreshSources();

        MacOsIconsSaveButton.IsEnabled = false;
        MacOsIconsStatusText.Text = key.Length == 0
            ? "未配置（该源不会出现在在线查找里）"
            : "已保存。在线查找图标的下拉框里现在有「macOSicons」。";
        ShowStatus(
            key.Length == 0 ? "已清除 macOSicons API Key。" : "已保存 macOSicons API Key。",
            InfoBarSeverity.Success);
    }

    private async void OnTestMacOsIconsKey(object sender, RoutedEventArgs e)
    {
        var key = MacOsIconsKeyBox.Text?.Trim() ?? string.Empty;
        if (key.Length == 0)
        {
            ShowStatus("先填上 Key 再测试。", InfoBarSeverity.Warning);
            return;
        }

        // 测试用当前输入框里的 Key，不要求先保存。
        var previous = AppSettings.Current.MacOsIconsApiKey;
        AppSettings.Current.MacOsIconsApiKey = key;
        IconSearchService.RefreshSources();

        MacOsIconsTestButton.IsEnabled = false;
        MacOsIconsStatusText.Text = "正在测试…";

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var hits = await IconSearchService.SearchAsync("Safari", IconSearchService.MacOsIconsId, 5, cts.Token);
            var notice = IconSearchService.LastNotice;

            if (hits.Count > 0)
            {
                MacOsIconsStatusText.Text = $"连接成功：测试关键词「Safari」返回 {hits.Count} 个结果（{hits[0].Label} 等）。";
                ShowStatus("macOSicons API 可用。", InfoBarSeverity.Success);
            }
            else
            {
                MacOsIconsStatusText.Text = notice ?? "连接成功，但「Safari」没有返回结果。";
                ShowStatus(notice ?? "没有拿到结果，稍后再试。", InfoBarSeverity.Warning);
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            MacOsIconsStatusText.Text = "测试失败：" + ex.Message;
            ShowStatus("测试失败：" + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            // 测试用的临时 Key 不落盘，是否保存由「保存」按钮决定。
            AppSettings.Current.MacOsIconsApiKey = previous;
            IconSearchService.RefreshSources();
            MacOsIconsTestButton.IsEnabled = true;
        }
    }
}
