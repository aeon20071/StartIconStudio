using System.Collections.ObjectModel;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using StartIconStudio.Helpers;
using StartIconStudio.Models;
using StartIconStudio.Services;

namespace StartIconStudio.Views;

public sealed partial class BackupsPage : Page
{
    private readonly ObservableCollection<BackupRow> _rows = new();

    public BackupsPage()
    {
        InitializeComponent();
        BackupList.ItemsSource = _rows;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        FluentMotion.FadeSlideIn(HeaderPanel, 0, 0, 12);
        FluentMotion.FadeSlideIn(ToolbarPanel, 1, 0, 12);
        await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        var pending = new List<BackupRow>();

        foreach (var record in CustomizationStore.Records.Values.OrderByDescending(r => r.UpdatedAt))
        {
            var row = new BackupRow
            {
                Id = record.Id,
                Record = record,
                DisplayName = record.DisplayName ?? record.OriginalName ?? "（未命名条目）",
                KindLabel = record.Kind == nameof(AppKind.Desktop) ? "桌面应用" : "旧版本记录",
                Detail = BuildDetail(record),
            };

            var png = await Task.Run(() => StaRunner.Run(() => LoadIcon(record)));
            row.Icon = await ImageHelper.FromPngAsync(png);
            pending.Add(row);
        }

        _rows.Clear();
        foreach (var row in pending)
        {
            _rows.Add(row);
        }

        EmptyPanel.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RestoreAllButton.IsEnabled = _rows.Count > 0;
    }

    private static string BuildDetail(CustomRecord record)
    {
        var location = record.CurrentLnkPath ?? record.ProxyLnkPath ?? record.Target ?? string.Empty;
        var kind = record.Kind == nameof(AppKind.Desktop) ? "就地改写快捷方式" : "代理快捷方式（旧记录）";
        return $"{kind} · {record.UpdatedAt:yyyy-MM-dd HH:mm} · {location}";
    }

    private static byte[]? LoadIcon(CustomRecord record)
    {
        try
        {
            if (!string.IsNullOrEmpty(record.IconPath) && File.Exists(record.IconPath))
            {
                var frame = IcoCodec.Decode(File.ReadAllBytes(record.IconPath), 64);
                if (frame is not null)
                {
                    return ImagePipeline.EncodePng(ImagePipeline.RenderSquare(frame, 64));
                }
            }

            if (!string.IsNullOrEmpty(record.CurrentLnkPath) && File.Exists(record.CurrentLnkPath))
            {
                return IconExtractor.ExtractPng(record.CurrentLnkPath, 64);
            }

            if (!string.IsNullOrEmpty(record.Aumid))
            {
                return IconExtractor.ExtractPng($"shell:AppsFolder\\{record.Aumid}", 64);
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }

        return null;
    }

    private static StartApp ToStartApp(CustomRecord record) => new()
    {
        Id = record.Id,
        Kind = record.Kind == nameof(AppKind.Desktop) ? AppKind.Desktop : AppKind.Store,
        LnkPath = record.CurrentLnkPath,
        Aumid = record.Aumid,
        Name = record.DisplayName ?? record.OriginalName ?? string.Empty,
        OriginalName = record.OriginalName ?? string.Empty,
        Target = record.Target ?? string.Empty,
    };

    private async void OnRestoreOneClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BackupRow row)
        {
            return;
        }

        var result = CustomizeService.Revert(ToStartApp(row.Record));
        await ReloadAsync();
        await ShowMessageAsync(result.Success ? "已还原" : "还原失败", result.Message,
            result.Success ? InfoBarSeverity.Success : InfoBarSeverity.Error);
    }

    private async void OnRestoreAllClick(object sender, RoutedEventArgs e)
    {
        var confirm = new ContentDialog
        {
            Title = "全部还原",
            Content = $"将把 {CustomizationStore.Records.Count} 个条目恢复为系统默认的图标与名称，已生成的图标文件会被删除。",
            PrimaryButtonText = "还原",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };

        if (await confirm.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var failures = new List<string>();
        foreach (var record in CustomizationStore.Records.Values.ToList())
        {
            var result = CustomizeService.Revert(ToStartApp(record));
            if (!result.Success)
            {
                failures.Add(result.Message);
            }
        }

        await ReloadAsync();

        await ShowMessageAsync(
            failures.Count == 0 ? "全部还原完成" : "部分条目还原失败",
            failures.Count == 0 ? "开始菜单将在几秒内刷新。" : string.Join("；", failures.Distinct()),
            failures.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
    }

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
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

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await ReloadAsync();

    private async Task ShowMessageAsync(string title, string message, InfoBarSeverity severity)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = "好",
            XamlRoot = XamlRoot,
        };

        await dialog.ShowAsync();
    }
}
