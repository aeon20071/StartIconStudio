using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using StartIconStudio.Helpers;
using StartIconStudio.Services;
using StartIconStudio.Views;
using Windows.Graphics;

namespace StartIconStudio;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        WindowHelper.Initialize(this);
        ConfigureWindow();

        RootGrid.Loaded += OnRootLoaded;
        ApplyTheme();
    }

    private void ConfigureWindow()
    {
        try
        {
            AppWindow.Title = "开始菜单图标工作室";

            var settings = AppSettings.Current;
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
            var work = area?.WorkArea ?? new RectInt32(0, 0, 1920, 1080);

            // 默认尺寸按屏幕工作区来算，别再固定 1200×820：那样在 2.5K 屏上右侧会被切掉。
            var width = settings.WindowWidth;
            var height = settings.WindowHeight;
            if (width < 1000 || height < 700 || width > work.Width || height > work.Height)
            {
                width = Math.Clamp((int)(work.Width * 0.88), 1240, 1760);
                height = Math.Clamp((int)(work.Height * 0.90), 820, 1080);
            }

            width = Math.Min(width, work.Width - 40);
            height = Math.Min(height, work.Height - 40);

            AppWindow.Resize(new SizeInt32(width, height));
            AppWindow.Move(new PointInt32(
                work.X + Math.Max(0, (work.Width - width) / 2),
                work.Y + Math.Max(0, (work.Height - height) / 2)));

            var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            if (File.Exists(icon))
            {
                AppWindow.SetIcon(icon);
            }

            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                ExtendsContentIntoTitleBar = true;
                SetTitleBar(TitleBarArea);
                var titleBar = AppWindow.TitleBar;
                titleBar.ButtonBackgroundColor = Colors.Transparent;
                titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
                titleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
            }

            var presenter = AppWindow.Presenter as OverlappedPresenter;
            if (presenter is not null)
            {
                presenter.PreferredMinimumWidth = 1120;
                presenter.PreferredMinimumHeight = 760;

                if (settings.WindowMaximized)
                {
                    presenter.Maximize();
                }
            }

            AppWindow.Closing += OnWindowClosing;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }

        TrySetBackdrop();
    }

    /// <summary>关闭前记住窗口大小：下次打开还是自己调过的样子。</summary>
    private void OnWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        try
        {
            var presenter = AppWindow.Presenter as OverlappedPresenter;
            var maximized = presenter?.State == OverlappedPresenterState.Maximized;
            AppSettings.Current.WindowMaximized = maximized;
            if (!maximized)
            {
                AppSettings.Current.WindowWidth = AppWindow.Size.Width;
                AppSettings.Current.WindowHeight = AppWindow.Size.Height;
            }

            AppSettings.Current.Save();
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }

    private void TrySetBackdrop()
    {
        try
        {
            if (MicaController.IsSupported())
            {
                SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
                return;
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }

        if (Application.Current.Resources.TryGetValue("SolidBackgroundFillColorBaseBrush", out var brush) &&
            brush is Brush solid)
        {
            RootGrid.Background = solid;
        }
    }

    private void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        if (!Permissions.IsElevated)
        {
            AdminBadge.Visibility = Visibility.Visible;
        }

        FluentMotion.FadeSlideIn(TitleBarArea, 0, 0, 8);

        Nav.SelectedItem = Nav.MenuItems[0];
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        Type? page = null;

        if (args.IsSettingsSelected)
        {
            page = typeof(SettingsPage);
        }
        else if (args.SelectedItem is NavigationViewItem item)
        {
            page = (item.Tag as string) switch
            {
                "studio" => typeof(IconStudioPage),
                "backups" => typeof(BackupsPage),
                "cleanup" => typeof(CleanupPage),
                "pack" => typeof(IconPackPage),
                "online" => typeof(OnlinePage),
                "ai" => typeof(AiPage),
                _ => typeof(AppsPage),
            };
        }

        if (page is not null && ContentFrame.CurrentSourcePageType != page)
        {
            ContentFrame.Navigate(page, null, new EntranceNavigationTransitionInfo());
        }
    }

    /// <summary>给页面内部用的跳转（例如「AI 制图」没配服务时直接跳去设置）。</summary>
    public void NavigateTo(string tag)
    {
        if (string.Equals(tag, "settings", StringComparison.OrdinalIgnoreCase))
        {
            Nav.SelectedItem = Nav.SettingsItem;
            return;
        }

        var item = Nav.MenuItems.OfType<NavigationViewItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, tag, StringComparison.OrdinalIgnoreCase));
        if (item is not null)
        {
            Nav.SelectedItem = item;
        }
    }

    public void ApplyTheme()    {
        var theme = AppSettings.Current.Theme switch
        {
            1 => ElementTheme.Light,
            2 => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };

        if (Content is FrameworkElement root)
        {
            root.RequestedTheme = theme;
        }

        try
        {
            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                var isDark = theme == ElementTheme.Dark ||
                    (theme == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Dark);

                AppWindow.TitleBar.ButtonForegroundColor = isDark ? Colors.White : Colors.Black;
                AppWindow.TitleBar.ButtonHoverForegroundColor = isDark ? Colors.White : Colors.Black;
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }
}
