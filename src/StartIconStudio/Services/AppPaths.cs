namespace StartIconStudio.Services;

/// <summary>
/// 路径集中管理。
/// 引导目录固定为 %LOCALAPPDATA%\StartIconStudio（settings.json、error.log 永远在这里，
/// 否则“改数据目录”之后连设置本身都找不到了）；图标、备份、缓存、state.json 放在可配置的数据目录里。
/// </summary>
public static class AppPaths
{
    /// <summary>固定引导目录：只放 settings.json 与诊断日志。</summary>
    public static string Bootstrap { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StartIconStudio");

    /// <summary>默认数据目录（用户没改过时用这个）。</summary>
    public static string DefaultRoot => Bootstrap;

    private static string _root = Bootstrap;

    /// <summary>当前数据目录：图标、备份、缓存、state.json 的父目录。</summary>
    public static string Root => _root;

    public static string IconsDirectory => Path.Combine(_root, "icons");

    public static string BackupsDirectory => Path.Combine(_root, "backups");

    public static string CacheDirectory => Path.Combine(_root, "cache");

    public static string StatePath => Path.Combine(_root, "state.json");

    public static string SettingsPath => Path.Combine(Bootstrap, "settings.json");

    public static string LogPath => Path.Combine(Bootstrap, "error.log");

    /// <summary>设置数据目录（只做路径切换，不做文件搬移）。</summary>
    public static bool SetRoot(string? path)
    {
        var normalized = Normalize(path);
        if (normalized is null)
        {
            return false;
        }

        _root = normalized;
        EnsureDirectories();
        return true;
    }

    /// <summary>转成绝对路径；空值或非法路径返回 null。</summary>
    public static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(path.Trim());
            var full = Path.GetFullPath(expanded);
            return full.Length <= 3 ? null : full.TrimEnd('\\');
        }
        catch
        {
            return null;
        }
    }

    public static void EnsureDirectories()
    {
        try
        {
            Directory.CreateDirectory(Bootstrap);
            Directory.CreateDirectory(_root);
            Directory.CreateDirectory(IconsDirectory);
            Directory.CreateDirectory(BackupsDirectory);
            Directory.CreateDirectory(CacheDirectory);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }
    }

    /// <summary>检查目录是否可写（新建一个临时文件再删掉）。</summary>
    public static bool IsWritable(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            var probe = Path.Combine(path, ".write-probe-" + Guid.NewGuid().ToString("N")[..8]);
            File.WriteAllText(probe, "probe");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
