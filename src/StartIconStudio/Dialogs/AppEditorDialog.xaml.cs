using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using StartIconStudio.Helpers;
using StartIconStudio.Models;
using StartIconStudio.Services;

namespace StartIconStudio.Dialogs;

public sealed partial class AppEditorDialog : ContentDialog
{
    private readonly StartApp _app;
    private RasterImage? _master;
    private string? _sourcePath;

    public AppEditorDialog(StartApp app)
    {
        InitializeComponent();
        _app = app;
        Resources["ContentDialogMaxWidth"] = 760.0;
        Opened += OnOpened;
    }

    public bool HasChanges { get; private set; }

    public bool LastSucceeded { get; private set; }

    public string? ResultMessage { get; private set; }

    private async void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        try
        {
            HeaderName.Text = _app.Name;
            HeaderMeta.Text = _app.ScopeLabel +
                (string.IsNullOrEmpty(_app.Folder) ? " · 开始菜单根级" : $" · {_app.Folder}");

            NameBox.Text = _app.IsCustomized ? _app.CustomName ?? _app.Name : string.Empty;
            NameHint.Text = $"原名：{_app.OriginalName}";

            if (_app.IsCustomized)
            {
                SecondaryButtonText = "还原为系统默认";
            }

            ElevationNotice.IsOpen = _app.IsAllUsers && !Permissions.IsElevated;

            ScaleBox.SelectedIndex = AppSettings.Current.ContentScale switch
            {
                <= 0.82 => 2,
                <= 0.95 => 1,
                _ => 0,
            };

            var png = await Task.Run(() => StaRunner.Run(() => IconPreview.Resolve(_app, 256)));
            if (png is not null)
            {
                HeaderIcon.Source = await ImageHelper.FromPngAsync(png);
                _master = await Task.Run(() => ImagePipeline.DecodeBytes(png));
            }

            await RenderPreviewsAsync();

            if (_master is null)
            {
                PreviewStrip.Children.Add(new TextBlock
                {
                    Text = "无法读取当前图标",
                    Style = (Style)Application.Current.Resources["StudioMetaText"],
                });
            }

            FluentMotion.PopIn(PreviewStrip, 0);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            ErrorNotice.Message = "初始化编辑器失败：" + ex.Message;
            ErrorNotice.IsOpen = true;
        }
    }

    private double SelectedScale() => ScaleBox.SelectedItem is ComboBoxItem item &&
        double.TryParse(item.Tag as string, out var value)
        ? value
        : 1.0;

    private async Task RenderPreviewsAsync()
    {
        if (_master is null)
        {
            return;
        }

        PreviewStrip.Children.Clear();
        var contentScale = SelectedScale();
        (int Px, double Dip)[] samples = { (16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (256, 80) };
        var index = 0;

        foreach (var (px, dip) in samples)
        {
            try
            {
                var frame = ImagePipeline.RenderSquare(_master, px, contentScale);
                var png = ImagePipeline.EncodePng(frame);
                var source = await ImageHelper.FromPngAsync(png);
                if (source is null)
                {
                    continue;
                }

                var stack = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Spacing = 4,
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
                    Text = px == 256 ? "256（50%）" : px.ToString(),
                    Style = (Style)Application.Current.Resources["StudioMetaText"],
                    HorizontalAlignment = HorizontalAlignment.Center,
                });

                PreviewStrip.Children.Add(stack);
                FluentMotion.PopIn(stack, index++);
            }
            catch (Exception ex)
            {
                StartupDiagnostics.Write(ex);
            }
        }
    }

    private async void OnPickClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = await WindowHelper.PickImageAsync();
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            await ApplyIconAsync(path);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            ErrorNotice.Message = "选择图片失败：" + ex.Message;
            ErrorNotice.IsOpen = true;
        }
    }

    /// <summary>展开 / 收起在线图标面板；第一次展开时按当前应用自动搜一次。</summary>
    private void OnOnlineClick(object sender, RoutedEventArgs e)
    {
        var showing = OnlinePicker.Visibility == Visibility.Visible;
        if (showing)
        {
            HideOnlinePicker();
            return;
        }

        IconTail.Visibility = Visibility.Collapsed;
        NameSection.Visibility = Visibility.Collapsed;
        SourceFileText.Visibility = Visibility.Collapsed;
        OnlinePicker.Visibility = Visibility.Visible;
        OnlinePicker.Initialize(_app);
        FluentMotion.FadeSlideIn(OnlinePicker, 0, 0, 8);
    }

    private void HideOnlinePicker()
    {
        OnlinePicker.Visibility = Visibility.Collapsed;
        IconTail.Visibility = Visibility.Visible;
        NameSection.Visibility = Visibility.Visible;
        SourceFileText.Visibility = Visibility.Visible;
    }

    private async void OnOnlineIconChosen(object? sender, string path)
    {
        try
        {
            await ApplyIconAsync(path);
            SourceFileText.Text = "来自在线图标：选中的图标已放在缓存目录，点「应用」后写入开始菜单。";
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            ErrorNotice.Message = "载入在线图标失败：" + ex.Message;
            ErrorNotice.IsOpen = true;
        }
    }

    /// <summary>选定一张图（本地文件或已下载的在线图标）后统一走这里：解码、预览、记录来源。</summary>
    private async Task ApplyIconAsync(string path)
    {
        var loaded = await Task.Run(() =>
        {
            var master = ImagePipeline.LoadMaster(path, out var error);
            return (Master: master, Error: error);
        });

        if (loaded.Master is null)
        {
            ErrorNotice.Message = "无法读取该图片：" + (loaded.Error ?? "格式不受支持");
            ErrorNotice.IsOpen = true;
            return;
        }

        ErrorNotice.IsOpen = false;
        _master = loaded.Master;
        _sourcePath = path;
        SourceFileText.Text = path;
        ClearButton.IsEnabled = true;
        HideOnlinePicker();

        var preview = ImagePipeline.EncodePng(ImagePipeline.RenderSquare(loaded.Master, 128));
        HeaderIcon.Source = await ImageHelper.FromPngAsync(preview);

        await RenderPreviewsAsync();
    }

    private async void OnClearClick(object sender, RoutedEventArgs e)
    {
        _sourcePath = null;
        ClearButton.IsEnabled = false;
        SourceFileText.Text = "未选择新图标，将保持当前图标。";

        var png = await Task.Run(() => StaRunner.Run(() => IconPreview.Resolve(_app, 256)));
        if (png is not null)
        {
            HeaderIcon.Source = await ImageHelper.FromPngAsync(png);
            _master = await Task.Run(() => ImagePipeline.DecodeBytes(png));
        }

        await RenderPreviewsAsync();
    }

    private async void OnScaleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PreviewStrip is not null && _master is not null)
        {
            await RenderPreviewsAsync();
        }
    }

    private void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        if (NameHint is null)
        {
            return;
        }

        var text = NameBox.Text?.Trim();
        NameHint.Text = string.IsNullOrEmpty(text)
            ? $"原名：{_app.OriginalName}"
            : $"将显示为：{text}";
    }

    private void OnPrimaryClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        ErrorNotice.IsOpen = false;

        var name = NameBox.Text?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            name = _app.OriginalName;
        }

        var sizes = AppSettings.Current.SelectedSizes is { Count: > 0 } list
            ? list
            : ImagePipeline.RecommendedSizes.ToList();

        var result = CustomizeService.Apply(_app, name, _sourcePath, sizes, SelectedScale());
        LastSucceeded = result.Success;
        ResultMessage = result.Message;

        if (!result.Success)
        {
            args.Cancel = true;
            ErrorNotice.Message = result.Message;
            ErrorNotice.IsOpen = true;
            if (result.NeedsElevation)
            {
                ElevationNotice.IsOpen = true;
            }

            return;
        }

        HasChanges = true;
    }

    private void OnSecondaryClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var result = CustomizeService.Revert(_app);
        LastSucceeded = result.Success;
        ResultMessage = result.Message;

        if (result.Success)
        {
            HasChanges = true;
            return;
        }

        args.Cancel = true;
        ErrorNotice.Message = result.Message;
        ErrorNotice.IsOpen = true;
    }
}
