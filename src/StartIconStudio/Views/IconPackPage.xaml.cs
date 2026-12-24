using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using StartIconStudio.Helpers;
using StartIconStudio.Models;
using StartIconStudio.Services;

namespace StartIconStudio.Views;

public sealed partial class IconPackPage : Page
{
    private readonly ObservableCollection<IconPackMatch> _view = new();
    private List<StartApp> _apps = new();
    private List<IconPackMatch> _matches = new();
    private IconPack? _pack;
    private bool _busy;
    private bool _autoLoaded;
    private bool _closed;

    public IconPackPage()
    {
        InitializeComponent();
        MatchList.ItemsSource = _view;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        FluentMotion.FadeSlideIn(HeaderPanel, 0, 0, 12);
        FluentMotion.FadeSlideIn(SourcePanel, 1, 0, 12);

        // 记住上次用过的图标包：下次进来直接重算匹配结果，不用再选一次目录。
        var last = AppSettings.Current.LastIconPack;
        if (!_autoLoaded && !string.IsNullOrWhiteSpace(last) &&
            (Directory.Exists(last) || File.Exists(last)))
        {
            _autoLoaded = true;
            _ = LoadPackAsync(last);
        }
    }

    private async void OnPickFolderClick(object sender, RoutedEventArgs e)
    {
        var path = await WindowHelper.PickFolderAsync();
        if (!string.IsNullOrEmpty(path))
        {
            await LoadPackAsync(path);
        }
    }

    private async void OnPickZipClick(object sender, RoutedEventArgs e)
    {
        var path = await WindowHelper.PickSingleFileAsync("图标包", ".zip");
        if (!string.IsNullOrEmpty(path))
        {
            await LoadPackAsync(path);
        }
    }

    private async void OnShowFormatClick(object sender, RoutedEventArgs e)
    {
        FormatDialog.XamlRoot = XamlRoot;
        await FormatDialog.ShowAsync();
    }

    // 页面被切走时立刻停手：旧实例上的读取任务还在跑的话，不要在已离开的页面上继续改 UI。
    protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        _closed = true;
        base.OnNavigatedFrom(e);
    }

    private async Task LoadPackAsync(string path)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        BusyRing.IsActive = true;
        ApplyButton.IsEnabled = false;
        MessageBar.IsOpen = false;
        EmptyPanel.Visibility = Visibility.Collapsed;
        PackNameText.Text = "正在读取图标包…";

        try
        {
            var error = string.Empty;
            var pack = await Task.Run(() => IconPackService.Load(path, out error));
            if (_closed)
            {
                return;
            }

            if (pack is null)
            {
                PackNameText.Text = "还没有选择图标包";
                ShowMessage("无法读取图标包：" + error, InfoBarSeverity.Error);
                return;
            }

            if (_apps.Count == 0)
            {
                _apps = await Task.Run(() => StaRunner.Run(StartMenuScanner.Scan));
                if (_closed)
                {
                    return;
                }
            }

            var (matches, unmatched) = await Task.Run(() =>
            {
                var list = IconPackService.Plan(pack, _apps, out var missing);
                IconPackService.RenderPreviews(list);
                return (list, missing);
            });

            if (_closed)
            {
                return;
            }

            _pack = pack;
            _matches = matches;

            AppSettings.Current.LastIconPack = path;
            AppSettings.Current.Save();

            PackNameText.Text = pack.Name;
            PackMetaText.Text =
                $"{pack.Entries.Count} 条规则 · {pack.ImageCount} 张图片 · " +
                (pack.HasManifest ? "使用 pack.json 映射" : "按文件名自动匹配");

            _view.Clear();
            foreach (var match in matches)
            {
                if (_closed)
                {
                    return;
                }

                match.PreviewSource = await ImageHelper.FromPngAsync(match.PreviewPng);
                _view.Add(match);
            }
            if (_closed)
            {
                return;
            }

            MatchText.Text = unmatched.Count == 0
                ? $"匹配 {matches.Count} 个应用"
                : $"匹配 {matches.Count} 个应用 · {unmatched.Count} 张图没有命中";

            EmptyPanel.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ApplyButton.IsEnabled = matches.Count > 0;
            ApplyText.Text = matches.Count > 0 ? $"一键替换 {matches.Count} 项" : "一键替换";

            if (matches.Count == 0)
            {
                ShowMessage(
                    "没有匹配到任何开始菜单条目：确认应用名或 exe 文件名与图标包里的规则一致。",
                    InfoBarSeverity.Warning);
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            ShowMessage("读取图标包失败：" + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _busy = false;
            BusyRing.IsActive = false;
        }
    }

    private async void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (_pack is null || _matches.Count == 0 || _busy)
        {
            return;
        }

        var total = _matches.Count;
        var preview = new StackPanel { Spacing = 12 };
        preview.Children.Add(new TextBlock
        {
            Text = $"将把 {total} 个开始菜单条目的图标换成「{_pack.Name}」里的图。名称保持不变。",
            Style = (Style)Application.Current.Resources["StudioBodyText"],
        });
        preview.Children.Add(new InfoBar
        {
            Severity = InfoBarSeverity.Informational,
            IsOpen = true,
            IsClosable = false,
            Title = "可以撤回",
            Message = "每个快捷方式都会先备份，之后可以在「备份与还原」里逐条还原。",
        });

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "一键替换图标？",
            Content = preview,
            PrimaryButtonText = "开始替换",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        _busy = true;
        ApplyButton.IsEnabled = false;
        BusyRing.IsActive = true;

        var sizes = _pack.Sizes is { Count: > 0 } ? _pack.Sizes : AppSettings.Current.SelectedSizes;
        var scale = _pack.ContentScale;
        var succeeded = 0;
        var failures = new List<string>();
        var done = 0;

        try
        {
            foreach (var match in _matches)
            {
                var app = match.App;
                var image = match.ImagePath;
                var result = await Task.Run(() => StaRunner.Run(
                    () => CustomizeService.Apply(app, null, image, sizes, scale)));

                if (result.Success)
                {
                    succeeded++;
                }
                else
                {
                    failures.Add($"{app.Name}：{result.Message}");
                }

                done++;
                ApplyText.Text = $"正在替换 {done}/{total}";
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            failures.Add("异常：" + ex.Message);
        }
        finally
        {
            _busy = false;
            BusyRing.IsActive = false;
            ApplyButton.IsEnabled = _matches.Count > 0;
            ApplyText.Text = $"一键替换 {_matches.Count} 项";
        }

        if (failures.Count == 0)
        {
            ShowMessage($"已替换 {succeeded} 个图标，开始菜单会在几秒内刷新。", InfoBarSeverity.Success);
        }
        else
        {
            ShowMessage(
                $"已替换 {succeeded} 个，{failures.Count} 个失败。首个失败原因：{failures[0]}",
                InfoBarSeverity.Warning);
        }
    }

    private void ShowMessage(string message, InfoBarSeverity severity)
    {
        MessageBar.Severity = severity;
        MessageBar.Message = message;
        MessageBar.IsOpen = true;
    }
}
