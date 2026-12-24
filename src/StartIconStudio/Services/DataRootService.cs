namespace StartIconStudio.Services;

/// <summary>
/// 切换数据目录：把 icons / backups / cache / state.json 搬到新位置，
/// 再把记录里的绝对路径重写到新目录，这样历史自定义与备份不会断。
/// 设置文件本身留在引导目录，不受影响。
/// </summary>
public static class DataRootService
{
    public static (bool Ok, string Message, int Files) ChangeRoot(string newRoot)
    {
        var target = AppPaths.Normalize(newRoot);
        if (target is null)
        {
            return (false, "路径无效，请重新选择。", 0);
        }

        if (string.Equals(target, AppPaths.Root, StringComparison.OrdinalIgnoreCase))
        {
            return (false, "这已经是当前的数据目录。", 0);
        }

        if (!AppPaths.IsWritable(target))
        {
            return (false, "该目录不可写（可能没有权限或位于只读磁盘），请换一个位置。", 0);
        }

        var oldRoot = AppPaths.Root;
        var moved = 0;

        try
        {
            Directory.CreateDirectory(target);

            foreach (var folder in new[] { "icons", "backups", "cache" })
            {
                moved += MoveFolder(Path.Combine(oldRoot, folder), Path.Combine(target, folder));
            }

            var oldState = Path.Combine(oldRoot, "state.json");
            if (File.Exists(oldState))
            {
                File.Move(oldState, Path.Combine(target, "state.json"), true);
                moved++;
            }

            AppPaths.SetRoot(target);
            AppSettings.Current.DataRoot =
                string.Equals(target, AppPaths.DefaultRoot, StringComparison.OrdinalIgnoreCase) ? null : target;
            AppSettings.Current.Save();

            CustomizationStore.Load();
            CustomizationStore.Rebase(oldRoot, target);

            TryDeleteEmpty(oldRoot);

            AppEvents.RaiseContentChanged();
            return (true, $"已切换数据目录，迁移了 {moved} 个文件。", moved);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);

            // 迁移中断时把设置回滚到旧目录，避免记录路径与新目录不一致。
            AppSettings.Current.DataRoot =
                string.Equals(oldRoot, AppPaths.DefaultRoot, StringComparison.OrdinalIgnoreCase) ? null : oldRoot;
            AppSettings.Current.Save();
            AppPaths.SetRoot(oldRoot);
            CustomizationStore.Load();

            return (false, "切换失败：" + ex.Message, moved);
        }
    }

    private static int MoveFolder(string source, string destination)
    {
        if (!Directory.Exists(source))
        {
            return 0;
        }

        Directory.CreateDirectory(destination);
        var count = 0;

        foreach (var file in Directory.EnumerateFiles(source))
        {
            try
            {
                File.Move(file, Path.Combine(destination, Path.GetFileName(file)), true);
                count++;
            }
            catch (Exception ex)
            {
                // 单个文件搬不动（被占用）时保持原样，不让整次迁移失败。
                StartupDiagnostics.Write(ex);
            }
        }

        return count;
    }

    private static void TryDeleteEmpty(string root)
    {
        if (string.Equals(root, AppPaths.DefaultRoot, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (var folder in new[] { "icons", "backups", "cache" })
        {
            var path = Path.Combine(root, folder);
            try
            {
                if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
                {
                    Directory.Delete(path);
                }
            }
            catch
            {
                // 忽略：留着空目录也无害。
            }
        }
    }
}
