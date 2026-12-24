using StartIconStudio.Models;

namespace StartIconStudio.Services;

/// <summary>一条“被更新换回去了”的自定义记录。</summary>
public sealed record ReapplyItem(CustomRecord Record, string EffectivePath, bool IconLost, bool NameLost)
{
    public string Title => Record.DisplayName ?? Record.OriginalName ?? "（未命名条目）";

    public string Detail
    {
        get
        {
            var what = (IconLost, NameLost) switch
            {
                (true, true) => "图标与名称都被换回原样",
                (true, false) => "图标被换回原样",
                (false, true) => "名称被换回原样",
                _ => string.Empty,
            };

            return $"{what} · {EffectivePath}";
        }
    }

    public override string ToString() => Title;
}

/// <summary>
/// 软件更新后重写开始菜单快捷方式，图标（有时连名字）会回到安装包里的默认值。
/// 这里负责找出这种“掉回原样”的条目，并把之前生成的自定义图标重新写回去。
/// </summary>
public static class ReapplyService
{
    /// <summary>扫描所有自定义记录，找出外观已回到系统默认的条目。</summary>
    public static List<ReapplyItem> Scan()
    {
        var items = new List<ReapplyItem>();

        foreach (var record in CustomizationStore.Records.Values)
        {
            if (!string.Equals(record.Kind, nameof(AppKind.Desktop), StringComparison.OrdinalIgnoreCase))
            {
                // 商店 / AUMID 条目已不展示，旧记录不再自动套用。
                continue;
            }

            // 自定义图标文件不在了就没法修，跳过（避免报一堆修不了的条目）。
            if (!record.HasIcon)
            {
                continue;
            }

            var path = ExistingPath(record.CurrentLnkPath) ?? ExistingPath(record.OriginalLnkPath);
            if (path is null)
            {
                // 快捷方式整个不见了（多半已卸载）。这里不算“被还原”，不提供修复。
                continue;
            }

            var info = ShortcutFile.Read(path);
            if (info is null)
            {
                continue;
            }

            var iconLost = !SamePath(info.IconLocation, record.IconPath);
            var nameLost = !string.IsNullOrEmpty(record.DisplayName) &&
                !string.Equals(
                    Path.GetFileNameWithoutExtension(path),
                    record.DisplayName,
                    StringComparison.Ordinal);

            if (!iconLost && !nameLost)
            {
                continue;
            }

            items.Add(new ReapplyItem(record, path, iconLost, nameLost));
        }

        return items
            .OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>把一个条目重新改回自定义的外观。</summary>
    public static ApplyResult Reapply(ReapplyItem item)
    {
        var record = item.Record;
        var path = ExistingPath(item.EffectivePath) ??
            ExistingPath(record.CurrentLnkPath) ??
            ExistingPath(record.OriginalLnkPath);

        if (path is null)
        {
            return ApplyResult.Fail("快捷方式已不存在，可能已被卸载或移动。");
        }

        if (!record.HasIcon)
        {
            return ApplyResult.Fail("自定义图标文件已丢失，需要重新指定一张图片。");
        }

        try
        {
            if (!string.IsNullOrEmpty(record.DisplayName) &&
                !string.Equals(
                    Path.GetFileNameWithoutExtension(path),
                    record.DisplayName,
                    StringComparison.Ordinal))
            {
                var directory = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(directory))
                {
                    return ApplyResult.Fail("找不到快捷方式所在目录。");
                }

                var target = Path.Combine(directory, record.DisplayName + ".lnk");
                if (!SamePath(target, path) && File.Exists(target))
                {
                    // 同名文件是之前改名留下的残留：删掉它再改名，否则开始菜单里会出现两项。
                    File.Delete(target);
                }

                File.Move(path, target);
                path = target;
            }

            if (!ShortcutFile.SetIcon(path, record.IconPath))
            {
                return ApplyResult.Fail("写入图标失败，快捷方式可能正被占用，稍后再试。");
            }

            record.CurrentLnkPath = path;
            record.UpdatedAt = DateTimeOffset.Now;
            CustomizationStore.Save();
            return ApplyResult.Ok($"已把「{record.DisplayName ?? record.OriginalName}」换回自定义图标。");
        }
        catch (UnauthorizedAccessException)
        {
            return ApplyResult.Fail(
                "该条目位于“所有用户”开始菜单，写入需要管理员权限。",
                needsElevation: true);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            return ApplyResult.Fail("修复失败：" + ex.Message);
        }
    }

    private static string? ExistingPath(string? path) =>
        !string.IsNullOrEmpty(path) && File.Exists(path) ? path : null;

    private static bool SamePath(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        return string.Equals(
            left.Trim().Trim('"'),
            right.Trim().Trim('"'),
            StringComparison.OrdinalIgnoreCase);
    }
}
