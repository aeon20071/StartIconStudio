using StartIconStudio.Models;

namespace StartIconStudio.Services;

public sealed record ApplyResult(bool Success, string Message, bool NeedsElevation = false)
{
    public static ApplyResult Ok(string message) => new(true, message);

    public static ApplyResult Fail(string message, bool needsElevation = false) => new(false, message, needsElevation);
}

/// <summary>把自定义图标 / 名称落到开始菜单：就地改写桌面程序的 .lnk（改名改图标），可随时还原。</summary>
public static class CustomizeService
{
    public static ApplyResult Apply(
        StartApp app,
        string? requestedName,
        string? sourceImagePath,
        IReadOnlyList<int>? sizes = null,
        double contentScale = 1.0)
    {
        var name = string.IsNullOrWhiteSpace(requestedName) ? app.OriginalName : requestedName.Trim();
        var wantNewIcon = !string.IsNullOrWhiteSpace(sourceImagePath);
        var wantNewName = !string.Equals(name, app.OriginalName, StringComparison.Ordinal);

        if (!wantNewIcon && !wantNewName && CustomizationStore.TryGet(app.Id) is null)
        {
            return ApplyResult.Fail("没有需要应用的修改。");
        }

        var record = CustomizationStore.TryGet(app.Id) ?? new CustomRecord
        {
            Id = app.Id,
            Kind = app.Kind.ToString(),
            OriginalName = app.OriginalName,
            Aumid = app.Aumid,
            Target = app.Target,
        };

        byte[]? icoBytes = null;
        if (wantNewIcon)
        {
            var master = ImagePipeline.LoadMaster(sourceImagePath!, out var error);
            if (master is null)
            {
                return ApplyResult.Fail($"无法读取图片：{error}");
            }

            icoBytes = ImagePipeline.BuildIco(
                master,
                sizes is { Count: > 0 } ? sizes : ImagePipeline.RecommendedSizes,
                contentScale);
        }

        try
        {
            return ApplyToShortcut(app, record, name, icoBytes);
        }
        catch (UnauthorizedAccessException)
        {
            return ApplyResult.Fail(
                "该条目位于“所有用户”开始菜单，写入需要管理员权限。请以管理员身份重新打开本程序后重试。",
                needsElevation: true);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return ApplyResult.Fail("应用失败：" + ex.Message);
        }
    }

    private static ApplyResult ApplyToShortcut(StartApp app, CustomRecord record, string name, byte[]? icoBytes)
    {
        var currentPath = record.CurrentLnkPath ?? app.LnkPath;
        if (string.IsNullOrEmpty(currentPath) || !File.Exists(currentPath))
        {
            return ApplyResult.Fail("找不到对应的快捷方式文件，可能已被移动或删除。");
        }

        // 首次自定义：备份原始 .lnk 与图标信息。
        if (string.IsNullOrEmpty(record.BackupLnkPath) || !File.Exists(record.BackupLnkPath))
        {
            record.BackupLnkPath = CustomizationStore.BackupShortcut(app.Id, currentPath);
            var original = ShortcutFile.Read(currentPath);
            record.OriginalIconLocation = original?.IconLocation;
            record.OriginalIconIndex = original?.IconIndex ?? 0;
            record.OriginalLnkPath ??= currentPath;
            record.OriginalName ??= app.OriginalName;
        }

        // 重命名：开始菜单显示的是 .lnk 文件名。
        if (!string.Equals(Path.GetFileNameWithoutExtension(currentPath), name, StringComparison.Ordinal))
        {
            var directory = Path.GetDirectoryName(currentPath)!;
            var newPath = Path.Combine(directory, name + ".lnk");
            if (File.Exists(newPath) && !string.Equals(newPath, currentPath, StringComparison.OrdinalIgnoreCase))
            {
                return ApplyResult.Fail($"同一位置已存在名为“{name}”的快捷方式，请换一个名称。");
            }

            File.Move(currentPath, newPath);
            currentPath = newPath;
        }

        if (icoBytes is not null)
        {
            record.IconPath = CustomizationStore.WriteIcon(app.Id, icoBytes);
            if (!ShortcutFile.SetIcon(currentPath, record.IconPath))
            {
                return ApplyResult.Fail("写入图标失败，目标快捷方式可能被占用。");
            }
        }

        record.CurrentLnkPath = currentPath;
        record.DisplayName = name;
        CustomizationStore.Upsert(record);

        app.LnkPath = currentPath;
        app.Name = name;
        app.CustomName = name;
        app.CustomIconPath = record.IconPath;
        app.State = CustomState.Customized;
        app.RebuildSearchIndex();

        ShellRefresh.NotifyChanged();
        AppEvents.RaiseContentChanged();
        return ApplyResult.Ok($"已更新「{name}」，开始菜单将在几秒内刷新。");
    }

    public static ApplyResult Revert(StartApp app)
    {
        var record = CustomizationStore.TryGet(app.Id);
        if (record is null)
        {
            return ApplyResult.Fail("没有找到该条目的自定义记录。");
        }

        try
        {
            if (app.Kind == AppKind.Desktop)
            {
                var currentPath = record.CurrentLnkPath;
                if (!string.IsNullOrEmpty(record.BackupLnkPath) && File.Exists(record.BackupLnkPath))
                {
                    var restorePath = record.OriginalLnkPath ?? currentPath;
                    if (restorePath is not null)
                    {
                        if (currentPath is not null &&
                            !string.Equals(currentPath, restorePath, StringComparison.OrdinalIgnoreCase) &&
                            File.Exists(currentPath))
                        {
                            File.Delete(currentPath);
                        }

                        var directory = Path.GetDirectoryName(restorePath);
                        if (!string.IsNullOrEmpty(directory))
                        {
                            Directory.CreateDirectory(directory);
                        }

                        File.Copy(record.BackupLnkPath, restorePath, true);
                        app.LnkPath = restorePath;
                    }
                }
                else if (currentPath is not null && File.Exists(currentPath))
                {
                    // 没有备份时至少把图标位置清空，交还给系统默认值。
                    ShortcutFile.SetIcon(currentPath, null, 0);
                }
            }
            else if (!string.IsNullOrEmpty(record.ProxyLnkPath) && File.Exists(record.ProxyLnkPath))
            {
                File.Delete(record.ProxyLnkPath);
            }
        }
        catch (UnauthorizedAccessException)
        {
            return ApplyResult.Fail("需要管理员权限才能还原该条目。", needsElevation: true);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return ApplyResult.Fail("还原失败：" + ex.Message);
        }

        CustomizationStore.PurgeEntryArtifacts(record);
        CustomizationStore.RemoveRecord(app.Id);

        app.Name = app.OriginalName;
        app.CustomName = null;
        app.CustomIconPath = null;
        app.State = CustomState.Clean;
        app.RebuildSearchIndex();

        ShellRefresh.NotifyChanged();
        AppEvents.RaiseContentChanged();
        return ApplyResult.Ok($"已还原「{app.OriginalName}」。");
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "应用" : cleaned;
    }
}
