using System.Runtime.InteropServices;
using System.Text;

namespace StartIconStudio.Services;

public sealed record ShortcutInfo(
    string TargetPath,
    string Arguments,
    string WorkingDirectory,
    string IconLocation,
    int IconIndex,
    string Description);

/// <summary>基于 IShellLink / IPersistFile 的快捷方式读写。</summary>
public static class ShortcutFile
{
    private const uint StgmRead = 0x00000000;
    private const uint StgmReadWrite = 0x00000002;

    /// <summary>单个属性读取失败（例如没有描述）不应让整条记录丢失。</summary>
    private static void TryInvoke(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex.Message);
        }
    }

    public static ShortcutInfo? Read(string lnkPath)
    {
        object? com = null;
        try
        {
            com = new ShellLinkCoClass();
            var link = (IShellLinkW)com;
            ((IPersistFile)com).Load(lnkPath, StgmRead);

            var path = new StringBuilder(1024);
            TryInvoke(() => link.GetPath(path, path.Capacity, IntPtr.Zero, 0));

            var args = new StringBuilder(1024);
            TryInvoke(() => link.GetArguments(args, args.Capacity));

            var workDir = new StringBuilder(1024);
            TryInvoke(() => link.GetWorkingDirectory(workDir, workDir.Capacity));

            var iconPath = new StringBuilder(1024);
            var iconIndex = 0;
            TryInvoke(() =>
            {
                link.GetIconLocation(iconPath, iconPath.Capacity, out var index);
                iconIndex = index;
            });

            var description = new StringBuilder(1024);
            TryInvoke(() => link.GetDescription(description, description.Capacity));

            return new ShortcutInfo(
                path.ToString(),
                args.ToString(),
                workDir.ToString(),
                iconPath.ToString(),
                iconIndex,
                description.ToString());
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return null;
        }
        finally
        {
            if (com is not null && Marshal.IsComObject(com))
            {
                Marshal.ReleaseComObject(com);
            }
        }
    }

    /// <summary>只改图标位置，保留快捷方式其余全部属性。</summary>
    public static bool SetIcon(string lnkPath, string? iconPath, int iconIndex = 0)
    {
        object? com = null;
        try
        {
            com = new ShellLinkCoClass();
            var link = (IShellLinkW)com;
            var persist = (IPersistFile)com;
            persist.Load(lnkPath, StgmReadWrite);
            link.SetIconLocation(iconPath ?? string.Empty, iconIndex);
            persist.Save(lnkPath, true);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            throw;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return false;
        }
        finally
        {
            if (com is not null && Marshal.IsComObject(com))
            {
                Marshal.ReleaseComObject(com);
            }
        }
    }

    /// <summary>创建指向 AppsFolder 条目的快捷方式（等价于在 shell:AppsFolder 里“创建快捷方式”）。</summary>
    public static bool CreateForAppsFolder(string lnkPath, string aumid, string? customIcon, string? description)
    {
        object? com = null;
        var pidl = IntPtr.Zero;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lnkPath)!);
            if (File.Exists(lnkPath))
            {
                File.Delete(lnkPath);
            }

            var hr = NativeMethods.SHParseDisplayName(
                $"shell:AppsFolder\\{aumid}", IntPtr.Zero, out pidl, 0, out _);

            com = new ShellLinkCoClass();
            var link = (IShellLinkW)com;
            var persist = (IPersistFile)com;

            if (hr == 0 && pidl != IntPtr.Zero)
            {
                link.SetIDList(pidl);
            }
            else
            {
                // 兜底：用 explorer 激活 AUMID。
                link.SetPath(Path.Combine(Environment.SystemDirectory, "explorer.exe"));
                link.SetArguments($"shell:AppsFolder\\{aumid}");
            }

            if (!string.IsNullOrWhiteSpace(description))
            {
                link.SetDescription(description);
            }

            if (!string.IsNullOrWhiteSpace(customIcon))
            {
                link.SetIconLocation(customIcon, 0);
            }

            persist.Save(lnkPath, true);
            return File.Exists(lnkPath);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return false;
        }
        finally
        {
            if (pidl != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(pidl);
            }

            if (com is not null && Marshal.IsComObject(com))
            {
                Marshal.ReleaseComObject(com);
            }
        }
    }
}

[ComImport]
[Guid("00021401-0000-0000-C000-000000000046")]
internal class ShellLinkCoClass
{
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("000214F9-0000-0000-C000-000000000046")]
internal interface IShellLinkW
{
    void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);

    void GetIDList(out IntPtr ppidl);

    void SetIDList(IntPtr pidl);

    void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);

    void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);

    void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);

    void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);

    void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);

    void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);

    void GetHotkey(out short pwHotkey);

    void SetHotkey(short wHotkey);

    void GetShowCmd(out int piShowCmd);

    void SetShowCmd(int iShowCmd);

    void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);

    void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);

    void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);

    void Resolve(IntPtr hwnd, uint fFlags);

    void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("0000010B-0000-0000-C000-000000000046")]
internal interface IPersistFile
{
    void GetClassID(out Guid pClassID);

    [PreserveSig]
    int IsDirty();

    void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);

    void Save([MarshalAs(UnmanagedType.LPWStr)] string? pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);

    void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);

    void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
}
