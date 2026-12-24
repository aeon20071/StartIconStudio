using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.UI.Xaml;

namespace StartIconStudio.Services;

public static class WindowHelper
{
    public static IntPtr Hwnd { get; private set; }

    public static void Initialize(Window window)
    {
        Hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
    }

    // 文件选择框统一走 FileDialogs（Windows App SDK 的 picker）。
    // 旧的 Windows.Storage.Pickers 在提权进程里不弹窗，已弃用。
    public static Task<string?> PickImageAsync() => FileDialogs.PickImageAsync();

    public static Task<string?> PickIcoSaveAsync(string suggestedName) =>
        FileDialogs.PickIcoSaveAsync(suggestedName);

    /// <summary>选择文件夹（用于自定义数据目录、选择图标包目录）。</summary>
    public static Task<string?> PickFolderAsync(string? startPath = null) => FileDialogs.PickFolderAsync();

    /// <summary>选择单个文件（用于选择 .zip 图标包）。</summary>
    public static Task<string?> PickSingleFileAsync(string typeName, params string[] extensions) =>
        FileDialogs.PickSingleFileAsync(typeName, extensions);
}

public static class Permissions
{
    public static bool IsElevated
    {
        get
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>以管理员身份重启自身（用于修改“所有用户”开始菜单条目）。</summary>
    public static bool RelaunchElevated()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe))
            {
                return false;
            }

            Process.Start(new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory,
            });
            return true;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return false;
        }
    }
}

public static class ShellRefresh
{
    private const int ShcneAssocChanged = 0x08000000;

    /// <summary>广播 shell 变更并刷新图标缓存，让开始菜单尽快显示新图标。</summary>
    public static void NotifyChanged()
    {
        try
        {
            NativeMethods.SHChangeNotify(ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }

        try
        {
            var ie4uinit = Path.Combine(Environment.SystemDirectory, "ie4uinit.exe");
            if (File.Exists(ie4uinit))
            {
                using var process = Process.Start(new ProcessStartInfo(ie4uinit, "-show")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                });
                process?.WaitForExit(4000);
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }
}

public static class AppLauncher
{
    public static void Launch(string target, string? aumid, string? lnkPath, string arguments)
    {
        try
        {
            if (!string.IsNullOrEmpty(aumid))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{aumid}")
                {
                    UseShellExecute = true,
                });
                return;
            }

            if (!string.IsNullOrEmpty(lnkPath) && File.Exists(lnkPath))
            {
                Process.Start(new ProcessStartInfo(lnkPath) { UseShellExecute = true });
                return;
            }

            if (!string.IsNullOrEmpty(target))
            {
                Process.Start(new ProcessStartInfo(target)
                {
                    UseShellExecute = true,
                    Arguments = arguments,
                });
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }
}

/// <summary>
/// 删除改走 shell：文件进回收站而不是直接抹掉，删错了还能捡回来。
/// </summary>
public static class ShellRecycle
{
    private const uint FoDelete = 3;
    private const ushort FofSilent = 0x0004;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoErrorUi = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOpStruct fileOp);

    public sealed class Result
    {
        public int Recycled { get; set; }

        public int HardDeleted { get; set; }

        public List<string> Failed { get; } = new();

        public int Total => Recycled + HardDeleted + Failed.Count;
    }

    /// <summary>逐个删除：单个失败不影响其它条目，也便于精确报告。</summary>
    public static Result Delete(IEnumerable<string> paths)
    {
        var result = new Result();
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                result.Failed.Add(path);
                continue;
            }

            if (TryRecycle(path))
            {
                result.Recycled++;
                continue;
            }

            try
            {
                File.Delete(path);
                result.HardDeleted++;
            }
            catch (Exception ex)
            {
                StartupDiagnostics.Write(ex);
                result.Failed.Add(path);
            }
        }

        if (result.Recycled + result.HardDeleted > 0)
        {
            ShellRefresh.NotifyChanged();
        }

        return result;
    }

    private static bool TryRecycle(string path)
    {
        try
        {
            var op = new ShFileOpStruct
            {
                hwnd = WindowHelper.Hwnd,
                wFunc = FoDelete,
                pFrom = path + "\0\0",
                pTo = null,
                fFlags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi,
            };

            var code = SHFileOperation(ref op);
            return code == 0 && !op.fAnyOperationsAborted;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return false;
        }
    }
}
