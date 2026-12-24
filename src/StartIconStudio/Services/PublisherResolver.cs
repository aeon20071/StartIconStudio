using System.Diagnostics;
using System.Text.RegularExpressions;

namespace StartIconStudio.Services;

/// <summary>
/// 把 exe 的 CompanyName 归一成“开发者”名，用于按开发者归类。
/// 例：Adobe Systems Incorporated → Adobe、Tencent Technology (Shenzhen) Company Limited → Tencent、
/// 北京火绒网络科技有限公司 → 火绒、ALIBABA → Alibaba。
/// </summary>
public static class PublisherResolver
{
    public const string Unknown = "其他开发者";

    private const int MaxLength = 36;

    private static readonly Regex Parenthetical =
        new(@"\s*[\(（][^\)）]*[\)）]", RegexOptions.Compiled);

    /// <summary>后缀越靠前越先尝试，长的一般在短的前面，避免 “Company Limited” 被 “Limited” 吃掉一部分。</summary>
    private static readonly string[] LegalSuffixes =
    {
        "股份有限公司", "有限责任公司", "有限公司", "公司",
        "Company Limited", "Company", "Corporation", "Incorporated", "Limited",
        "Ltd.", "Ltd", "Inc.", "Inc", "LLC", "GmbH", "Co.", "Co", "S.A.", "B.V.", "AG", "FZ",
    };

    private static readonly HashSet<string> GenericWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "Technology", "Technologies", "Software", "Systems", "System", "Foundation", "Authors", "Author",
        "Studio", "Studios", "Labs", "Laboratory", "Interactive", "Digital", "Entertainment",
        "Network", "Networks", "Media", "Group", "Team", "Project", "Open", "Source",
    };

    private static readonly string[] ChineseGenerics =
    {
        "网络科技", "信息技术", "信息科技", "网络技术", "电子科技", "软件科技",
        "科技", "网络", "信息", "技术", "软件", "电子", "实业", "发展", "集团", "控股", "数字",
    };

    /// <summary>同一家公司的不同写法归一到这里。</summary>
    private static readonly (string Key, string Brand)[] Aliases =
    {
        ("火绒", "火绒"),
        ("奇虎", "360"),
        ("qihoo", "360"),
        ("alibaba", "Alibaba"),
        ("阿里巴巴", "Alibaba"),
        ("bytedance", "字节跳动"),
        ("字节跳动", "字节跳动"),
        ("tencent", "Tencent"),
        ("腾讯", "Tencent"),
        ("microsoft", "Microsoft"),
        ("adobe", "Adobe"),
        ("autodesk", "Autodesk"),
        ("nvidia", "NVIDIA"),
        ("jetbrains", "JetBrains"),
        ("mozilla", "Mozilla"),
        ("netease", "NetEase"),
        ("网易", "NetEase"),
        ("lenovo", "Lenovo"),
        ("联想", "Lenovo"),
        ("xiaomi", "小米"),
        ("miclaw", "小米"),
        ("小米", "Xiaomi"),
        ("samsung", "Samsung"),
        ("valve", "Valve"),
        ("electron", "Electron"),
        ("github", "GitHub"),
        ("google", "Google"),
        ("oracle", "Oracle"),
        ("intel", "Intel"),
        ("realtek", "Realtek"),
        ("logitech", "Logitech"),
        ("kingsoft", "WPS"),
        ("microlive", "字节跳动"),
        ("epicgames", "Epic Games"),
        ("epic games", "Epic Games"),
        ("cpuid", "CPUID"),
    };

    private static readonly HashSet<string> GenericFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "bin64", "bin32", "x64", "x86", "win64", "win32", "app", "apps", "application",
        "current", "latest", "program", "programs", "dist", "build", "lib", "libs", "system32",
        "syswow64", "windows", "tools", "tool", "portable", "release", "debug", "src", "resources",
    };

    /// <summary>解析开发者名；解析不出来时给 <see cref="Unknown"/>。</summary>
    public static string Resolve(string? targetPath, string? startMenuFolder = null)
    {
        var brand = Normalize(TryCompanyName(targetPath));
        if (brand.Length > 0)
        {
            return brand;
        }

        brand = FromFolder(targetPath) ?? FromStartMenuFolder(startMenuFolder);
        return string.IsNullOrWhiteSpace(brand) ? Unknown : brand!;
    }

    private static string? TryCompanyName(string? targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return null;
        }

        try
        {
            if (!File.Exists(targetPath))
            {
                return null;
            }

            var extension = Path.GetExtension(targetPath);
            if (!extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".dll", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return FileVersionInfo.GetVersionInfo(targetPath).CompanyName;
        }
        catch (Exception ex)
        {
            // 少数被占用 / 损坏的文件读版本信息会抛异常，归类失败不影响其它功能。
            StartupDiagnostics.Write(ex);
            return null;
        }
    }

    /// <summary>CompanyName → 品牌名。清理不出来的返回空串。</summary>
    public static string Normalize(string? company)
    {
        if (string.IsNullOrWhiteSpace(company))
        {
            return string.Empty;
        }

        var text = Parenthetical.Replace(company, string.Empty).Trim();
        if (text.Length == 0)
        {
            return string.Empty;
        }

        text = StripLegalSuffixes(text);

        if (text.StartsWith("The ", StringComparison.OrdinalIgnoreCase))
        {
            text = text[4..].Trim();
        }

        // 结尾的通用词（Technology / Software / Systems…）逐个去掉，留下真正的品牌。
        // 只剩两三个字母时不再削（“LM Studio” 削成 “LM” 反而更难认）。
        var changed = true;
        while (changed)
        {
            changed = false;
            var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 1 && GenericWords.Contains(parts[^1]))
            {
                var candidate = string.Join(' ', parts[..^1]);
                if (candidate.Length < 4)
                {
                    continue;
                }

                text = candidate;
                changed = true;
            }
        }

        // 中文公司名结尾的“网络科技 / 有限公司 / 集团”之类同样去掉。
        changed = true;
        while (changed)
        {
            changed = false;
            foreach (var generic in ChineseGenerics)
            {
                if (text.EndsWith(generic, StringComparison.Ordinal) &&
                    text.Length - generic.Length >= 2)
                {
                    text = text[..^generic.Length];
                    changed = true;
                    break;
                }
            }
        }

        text = text.Trim(' ', ',', '.', '、', '-', '_', ':');

        // 以网址当公司名的（typora.io / www.coodesker.com），取域名主体。
        if (text.Contains('.') && !text.Contains(' ') && text.Length > 4)
        {
            var host = text.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? text[4..] : text;
            var dot = host.IndexOf('.');
            if (dot > 1)
            {
                text = host[..dot];
            }
        }

        foreach (var (key, brand) in Aliases)
        {
            if (text.Contains(key, StringComparison.OrdinalIgnoreCase))
            {
                // “bit” 这种太短的键只在整词等于时才认，避免把 “Rabbit” 之类误并。
                if (key.Length <= 3 && !text.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return brand;
            }
        }

        if (text.Length == 0)
        {
            return string.Empty;
        }

        // 全大写品牌（ALIBABA / KINGSOFT）转成首字母大写，混合大小写的原样保留（NVIDIA 走别名）。
        if (text.Length > 3 && text.All(c => !char.IsLetter(c) || char.IsUpper(c)))
        {
            text = char.ToUpperInvariant(text[0]) + text[1..].ToLowerInvariant();
        }
        else if (char.IsLower(text[0]))
        {
            text = char.ToUpperInvariant(text[0]) + text[1..];
        }

        return text.Length > MaxLength ? text[..MaxLength] : text;
    }

    private static string StripLegalSuffixes(string text)
    {
        var changed = true;
        while (changed)
        {
            changed = false;
            var trimmed = text.TrimEnd(' ', ',', '.', '、', '-', '_');
            foreach (var suffix in LegalSuffixes)
            {
                if (!trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var candidate = trimmed[..^suffix.Length].TrimEnd(' ', ',', '.', '、', '-', '_');
                if (candidate.Length < 2)
                {
                    continue;
                }

                text = candidate;
                changed = true;
                break;
            }
        }

        return text;
    }

    private static string? FromFolder(string? targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return null;
        }

        try
        {
            var dir = Path.GetDirectoryName(targetPath);
            if (string.IsNullOrEmpty(dir))
            {
                return null;
            }

            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrEmpty(windows) &&
                dir.StartsWith(windows, StringComparison.OrdinalIgnoreCase))
            {
                return "Windows";
            }

            for (var depth = 0; depth < 4 && !string.IsNullOrEmpty(dir); depth++)
            {
                var name = Path.GetFileName(dir);
                if (!string.IsNullOrEmpty(name) &&
                    !GenericFolders.Contains(name) &&
                    !LooksLikeVersion(name) &&
                    name.Length > 1)
                {
                    return CleanFolderName(name);
                }

                dir = Path.GetDirectoryName(dir);
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
        }

        return null;
    }

    private static string? FromStartMenuFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return null;
        }

        var first = folder.Split('\\', '/')[0].Trim();
        if (first.Length < 2 || GenericFolders.Contains(first) || LooksLikeVersion(first))
        {
            return null;
        }

        return CleanFolderName(first);
    }

    private static string CleanFolderName(string name)
    {
        var cleaned = name.Trim(' ', '.', '-', '_');
        if (cleaned.Length == 0)
        {
            return name;
        }

        return char.IsLower(cleaned[0]) ? char.ToUpperInvariant(cleaned[0]) + cleaned[1..] : cleaned;
    }

    private static bool LooksLikeVersion(string name) =>
        name.Length > 0 &&
        name.TrimStart('v', 'V').All(c => char.IsDigit(c) || c is '.' or '-' or '_' or ' ') &&
        name.Any(char.IsDigit);
}
