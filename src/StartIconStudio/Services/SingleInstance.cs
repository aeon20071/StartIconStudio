using System.Diagnostics;
using System.Runtime.InteropServices;

namespace StartIconStudio.Services;

/// <summary>单实例守卫：避免重复启动出多个窗口，重复启动时把已有窗口唤到前台。</summary>
internal static class SingleInstance
{
    private const string MutexName = @"Local\StartIconStudio.SingleInstance";

    private const int SwRestore = 9;

    private static Mutex? _mutex;

    /// <summary>首次启动返回 true；已有实例时唤起旧窗口并返回 false。</summary>
    public static bool TryAcquire()
    {
        try
        {
            _mutex = new Mutex(true, MutexName, out var created);
            if (created)
            {
                return true;
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return true;
        }

        ActivateExistingWindow();
        return false;
    }

    private static void ActivateExistingWindow()
    {
        try
        {
            var current = Environment.ProcessId;
            foreach (var process in Process.GetProcessesByName("StartIconStudio"))
            {
                if (process.Id == current)
                {
                    continue;
                }

                var handle = process.MainWindowHandle;
                if (handle == IntPtr.Zero)
                {
                    continue;
                }

                ShowWindow(handle, SwRestore);
                SetForegroundWindow(handle);
                return;
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
