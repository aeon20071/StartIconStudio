using Microsoft.UI.Xaml;

namespace StartIconStudio;

public partial class App : Application
{
    public static MainWindow? Host { get; private set; }

    public App()
    {
        // 顺序不能换：先读设置（里面记着自定义数据目录），再按该目录加载自定义记录，
        // 否则数据目录切走以后启动会看不到任何历史记录。
        Services.AppSettings.Initialize();
        Services.CustomizationStore.Load();

        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            StartupDiagnostics.Write(e.Exception);
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // 带命令行参数时不显示界面，直接执行并在结束后退出（便于批量处理与自动化）。
        if (Services.CommandLine.TryHandle())
        {
            Exit();
            return;
        }

        // 单实例：再次启动时只把已有窗口唤到前台，避免出现多个重复窗口。
        if (!Services.SingleInstance.TryAcquire())
        {
            Exit();
            return;
        }

        Host = new MainWindow();
        Host.Activate();
    }

    /// <summary>供各页面切换主题时调用。</summary>
    public static void ApplyTheme() => Host?.ApplyTheme();
}

internal static class StartupDiagnostics
{
    private static string LogPath => Services.AppPaths.LogPath;

    public static void Write(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"[{DateTime.Now:O}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // 诊断日志失败不应影响主流程。
        }
    }

    public static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"[{DateTime.Now:O}] {message}{Environment.NewLine}");
        }
        catch
        {
            // 诊断日志失败不应影响主流程。
        }
    }
}
