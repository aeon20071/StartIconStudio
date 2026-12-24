using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;
using SdkPickerLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId;

namespace StartIconStudio.Services;

/// <summary>
/// 文件 / 文件夹选择框。
///
/// 为什么不用 Windows.Storage.Pickers：那套 picker 走的是系统“打包应用”代理，
/// 进程以管理员身份运行（本程序声明的是 requireAdministrator）时不会弹窗，
/// 任务直接返回 null —— 表现就是点了「选择文件」什么也没发生。
/// 这里改用 Windows App SDK 1.8 自带的 Microsoft.Windows.Storage.Pickers，
/// 它直接在进程内调 IFileOpenDialog / IFileSaveDialog，绑定宿主窗口即可，
/// 未打包、提权运行都正常。
/// </summary>
public static class FileDialogs
{
    private static WindowId HostWindowId => Win32Interop.GetWindowIdFromWindow(WindowHelper.Hwnd);

    public static async Task<string?> PickImageAsync()
    {
        return await OpenFileAsync(
            "选择图标图片",
            ImagePipeline.SupportedExtensions,
            SdkPickerLocation.PicturesLibrary);
    }

    public static async Task<string?> PickSingleFileAsync(string typeName, params string[] extensions)
    {
        return await OpenFileAsync(
            "选择" + typeName,
            extensions,
            SdkPickerLocation.DocumentsLibrary);
    }

    public static async Task<string?> PickFolderAsync()
    {
        try
        {
            var picker = new FolderPicker(HostWindowId)
            {
                SuggestedStartLocation = SdkPickerLocation.ComputerFolder,
                CommitButtonText = "选择此文件夹",
            };

            var folder = await picker.PickSingleFolderAsync();
            return folder?.Path;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return null;
        }
    }

    public static async Task<string?> PickIcoSaveAsync(string suggestedName)
    {
        try
        {
            var picker = new FileSavePicker(HostWindowId)
            {
                SuggestedStartLocation = SdkPickerLocation.Desktop,
                SuggestedFileName = suggestedName,
                DefaultFileExtension = ".ico",
                CommitButtonText = "保存",
            };

            picker.FileTypeChoices.Add("Windows 图标", new List<string> { ".ico" });

            var file = await picker.PickSaveFileAsync();
            return file?.Path;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return null;
        }
    }

    private static async Task<string?> OpenFileAsync(
        string title,
        IReadOnlyList<string> extensions,
        SdkPickerLocation start)
    {
        try
        {
            var picker = new FileOpenPicker(HostWindowId)
            {
                SuggestedStartLocation = start,
                ViewMode = Microsoft.Windows.Storage.Pickers.PickerViewMode.List,
                CommitButtonText = "选择",
            };

            foreach (var extension in extensions)
            {
                var normalized = extension.StartsWith('.') ? extension : "." + extension;
                if (!picker.FileTypeFilter.Contains(normalized))
                {
                    picker.FileTypeFilter.Add(normalized);
                }
            }

            // 一个过滤器都没有时 dialog 会直接拒绝打开，给个兜底。
            if (picker.FileTypeFilter.Count == 0)
            {
                picker.FileTypeFilter.Add("*");
            }

            var file = await picker.PickSingleFileAsync();
            return file?.Path;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return null;
        }
    }
}
