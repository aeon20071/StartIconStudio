using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using StartIconStudio.Helpers;
using StartIconStudio.Services;

namespace StartIconStudio.Views;

public sealed partial class IconStudioPage : Page
{
    private readonly Dictionary<int, CheckBox> _sizeBoxes = new();
    private RasterImage? _master;
    private string? _sourcePath;

    public IconStudioPage()
    {
        InitializeComponent();
        _sizeBoxes[16] = Size16;
        _sizeBoxes[20] = Size20;
        _sizeBoxes[24] = Size24;
        _sizeBoxes[32] = Size32;
        _sizeBoxes[40] = Size40;
        _sizeBoxes[48] = Size48;
        _sizeBoxes[64] = Size64;
        _sizeBoxes[96] = Size96;
        _sizeBoxes[128] = Size128;
        _sizeBoxes[256] = Size256;

        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        FluentMotion.FadeSlideIn(HeaderPanel, 0, 0, 12);

        var sizes = AppSettings.Current.SelectedSizes;
        foreach (var (size, box) in _sizeBoxes)
        {
            box.IsChecked = sizes.Contains(size);
        }

        ScaleBox.SelectedIndex = AppSettings.Current.ContentScale switch
        {
            <= 0.82 => 2,
            <= 0.95 => 1,
            _ => 0,
        };

        UpdateExportState();
    }

    private double SelectedScale() => ScaleBox.SelectedItem is ComboBoxItem item &&
        double.TryParse(item.Tag as string, out var value)
        ? value
        : 1.0;

    private List<int> SelectedSizes() =>
        _sizeBoxes.Where(p => p.Value.IsChecked == true).Select(p => p.Key).OrderBy(s => s).ToList();

    private void UpdateExportState()
    {
        ExportButton.IsEnabled = _master is not null && SelectedSizes().Count > 0;
    }

    private async void OnPickSourceClick(object sender, RoutedEventArgs e)
    {
        var path = await WindowHelper.PickImageAsync();
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        var loaded = await Task.Run(() =>
        {
            var master = ImagePipeline.LoadMaster(path, out var error);
            return (Master: master, Error: error);
        });

        if (loaded.Master is null)
        {
            ShowStatus("无法读取该图片：" + (loaded.Error ?? "格式不受支持"), InfoBarSeverity.Error);
            return;
        }

        _master = loaded.Master;
        _sourcePath = path;
        SourceText.Text = $"{Path.GetFileName(path)} · {loaded.Master.Width}×{loaded.Master.Height} px";
        OpenSourceButton.IsEnabled = true;

        var preview = ImagePipeline.EncodePng(ImagePipeline.RenderSquare(loaded.Master, 192));
        SourcePreview.Source = await ImageHelper.FromPngAsync(preview);
        SourcePlaceholder.Visibility = Visibility.Collapsed;
        FluentMotion.PopIn(SourcePreview, 0);

        await RenderPreviewsAsync();
        UpdateExportState();
        ShowStatus($"已载入 {Path.GetFileName(path)}，共 {SelectedSizes().Count} 个输出尺寸。", InfoBarSeverity.Success);
    }

    private void OnOpenSourceClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_sourcePath))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_sourcePath}\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }

    private async void OnSizeToggled(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.SelectedSizes = SelectedSizes();
        AppSettings.Current.Save();
        UpdateExportState();
        await RenderPreviewsAsync();
    }

    private async void OnSelectAllClick(object sender, RoutedEventArgs e)
    {
        foreach (var box in _sizeBoxes.Values)
        {
            box.IsChecked = true;
        }

        await RenderPreviewsAsync();
    }

    private async void OnSelectCommonClick(object sender, RoutedEventArgs e)
    {
        foreach (var (size, box) in _sizeBoxes)
        {
            box.IsChecked = size <= 64;
        }

        await RenderPreviewsAsync();
    }

    private async void OnScaleChanged(object sender, SelectionChangedEventArgs e)
    {
        AppSettings.Current.ContentScale = SelectedScale();
        AppSettings.Current.Save();
        await RenderPreviewsAsync();
    }

    private async Task RenderPreviewsAsync()
    {
        if (PreviewStrip is null)
        {
            return;
        }

        PreviewStrip.Children.Clear();
        if (_master is null)
        {
            PreviewStrip.Children.Add(new TextBlock
            {
                Text = "先选择一张图片，这里会按真实像素展示每个输出尺寸的效果。",
                Style = (Style)Application.Current.Resources["StudioMetaText"],
                VerticalAlignment = VerticalAlignment.Center,
            });
            return;
        }

        var contentScale = SelectedScale();
        var sizes = SelectedSizes();
        var index = 0;

        foreach (var size in sizes)
        {
            var frame = ImagePipeline.RenderSquare(_master, size, contentScale);
            var png = ImagePipeline.EncodePng(frame);
            var source = await ImageHelper.FromPngAsync(png);
            if (source is null)
            {
                continue;
            }

            var dip = size >= 256 ? 128 : size;

            var stack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 6,
            };

            stack.Children.Add(new Image
            {
                Source = source,
                Width = dip,
                Height = dip,
                Stretch = Stretch.Uniform,
            });

            stack.Children.Add(new TextBlock
            {
                Text = size >= 256 ? "256（50%）" : $"{size} px",
                Style = (Style)Application.Current.Resources["StudioMetaText"],
                HorizontalAlignment = HorizontalAlignment.Center,
            });

            PreviewStrip.Children.Add(stack);
            FluentMotion.PopIn(stack, index++);
        }
    }

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (_master is null)
        {
            return;
        }

        var sizes = SelectedSizes();
        if (sizes.Count == 0)
        {
            ShowStatus("请至少选择一个尺寸。", InfoBarSeverity.Warning);
            return;
        }

        var suggested = Path.GetFileNameWithoutExtension(_sourcePath ?? "icon");
        var target = await WindowHelper.PickIcoSaveAsync(suggested);
        if (string.IsNullOrEmpty(target))
        {
            return;
        }

        try
        {
            var ico = await Task.Run(() => ImagePipeline.BuildIco(_master!, sizes, SelectedScale()));
            await File.WriteAllBytesAsync(target, ico);
            ShowStatus($"已导出 {sizes.Count} 个尺寸：{target}", InfoBarSeverity.Success);

            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{target}\"")
                {
                    UseShellExecute = true,
                });
            }
            catch
            {
                // 忽略定位失败。
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            ShowStatus("导出失败：" + ex.Message, InfoBarSeverity.Error);
        }
    }

    private void ShowStatus(string message, InfoBarSeverity severity)
    {
        StatusBar.Severity = severity;
        StatusBar.Message = message;
        StatusBar.IsOpen = true;
    }
}
