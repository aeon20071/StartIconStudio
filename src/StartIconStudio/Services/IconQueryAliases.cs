namespace StartIconStudio.Services;

/// <summary>
/// 在线图标库都是英文清单，中文软件名（微信、钉钉、剪映…）直搜必然空。
/// 这里做两件事：
/// 1. <see cref="Clean"/> 把「Adobe Photoshop 2026 (x64).exe」这类噪声清成「adobe photoshop」；
/// 2. <see cref="Expand"/> 把中文名换成对应的英文关键词，再交给各个图标源。
/// 只做关键词翻译，不改动用户输入的任何内容。
/// </summary>
public static class IconQueryAliases
{
    /// <summary>中文名 / 俗称 → 英文关键词（按顺序尝试，最多取 2 个）。</summary>
    private static readonly (string Key, string[] Terms)[] Map =
    {
        // 社交 / 办公
        ("企业微信", new[] { "wecom", "wechat work" }),
        ("微信开发者工具", new[] { "wechat devtools" }),
        ("微信", new[] { "wechat", "weixin" }),
        ("腾讯会议", new[] { "tencent meeting", "voov" }),
        ("腾讯微云", new[] { "weiyun" }),
        ("腾讯", new[] { "tencent" }),
        ("QQ音乐", new[] { "qqmusic", "qq music" }),
        ("QQ", new[] { "qq", "tencent qq" }),
        ("钉钉", new[] { "dingtalk" }),
        ("飞书", new[] { "feishu", "lark" }),
        ("网易云音乐", new[] { "netease cloud music", "netease music" }),
        ("网易云", new[] { "netease cloud music" }),
        ("网易", new[] { "netease" }),
        ("哔哩哔哩", new[] { "bilibili" }),
        ("哔哩", new[] { "bilibili" }),
        ("B站", new[] { "bilibili" }),
        ("抖音", new[] { "douyin", "tiktok" }),
        ("剪映", new[] { "capcut", "jianying" }),
        ("快手", new[] { "kuaishou" }),
        ("小红书", new[] { "xiaohongshu", "rednote" }),
        ("知乎", new[] { "zhihu" }),
        ("微博", new[] { "weibo" }),
        ("豆瓣", new[] { "douban" }),
        ("美团", new[] { "meituan" }),
        ("饿了么", new[] { "eleme" }),
        ("携程", new[] { "ctrip" }),
        ("滴滴", new[] { "didi" }),
        ("喜马拉雅", new[] { "ximalaya" }),
        ("酷狗", new[] { "kugou" }),
        ("酷我", new[] { "kuwo" }),
        ("石墨", new[] { "shimo" }),
        ("印象笔记", new[] { "evernote" }),
        ("滴答清单", new[] { "ticktick" }),
        ("钉钉文档", new[] { "dingtalk" }),

        // 电商 / 云盘 / 工具
        ("淘宝", new[] { "taobao" }),
        ("天猫", new[] { "tmall" }),
        ("京东", new[] { "jd", "jingdong" }),
        ("拼多多", new[] { "pinduoduo" }),
        ("支付宝", new[] { "alipay" }),
        ("闲鱼", new[] { "xianyu" }),
        ("千牛", new[] { "qianniu" }),
        ("阿里云盘", new[] { "aliyundrive", "aliyun drive" }),
        ("阿里巴巴", new[] { "alibaba" }),
        ("阿里", new[] { "alibaba" }),
        ("百度网盘", new[] { "baidu netdisk", "baidunetdisk" }),
        ("百度地图", new[] { "baidu map" }),
        ("百度", new[] { "baidu" }),
        ("高德", new[] { "amap", "gaode" }),
        ("迅雷", new[] { "xunlei", "thunder" }),
        ("金山", new[] { "kingsoft" }),
        ("WPS", new[] { "wps", "kingsoft" }),
        ("搜狗", new[] { "sogou" }),
        ("360压缩", new[] { "360zip" }),
        ("360", new[] { "360", "qihoo" }),
        ("火绒", new[] { "huorong" }),
        ("向日葵", new[] { "sunlogin", "oray" }),
        ("夸克", new[] { "quark" }),
        ("联想", new[] { "lenovo" }),
        ("华为", new[] { "huawei" }),
        ("荣耀", new[] { "honor" }),
        ("小米", new[] { "xiaomi" }),
        ("米家", new[] { "mijia" }),

        // 系统 / 微软
        ("火狐", new[] { "firefox" }),
        ("谷歌浏览器", new[] { "google chrome" }),
        ("谷歌", new[] { "google" }),
        ("微软", new[] { "microsoft" }),
        ("终端", new[] { "windows terminal" }),
        ("办公", new[] { "microsoft office" }),
        ("Word", new[] { "microsoft word" }),
        ("Excel", new[] { "microsoft excel" }),
        ("PPT", new[] { "microsoft powerpoint" }),
        ("OneNote", new[] { "onenote" }),
        ("OneDrive", new[] { "onedrive" }),
        ("Edge", new[] { "microsoft edge" }),
        ("Teams", new[] { "microsoft teams" }),
        ("VSCode", new[] { "visual studio code" }),
        ("VS Code", new[] { "visual studio code" }),
        ("代码", new[] { "visual studio code" }),

        // Adobe 全家桶（俗称）
        ("PS", new[] { "adobe photoshop", "photoshop" }),
        ("PR", new[] { "adobe premiere", "premiere pro" }),
        ("AE", new[] { "adobe after effects", "after effects" }),
        ("AI", new[] { "adobe illustrator", "illustrator" }),
        ("ID", new[] { "adobe indesign", "indesign" }),
        ("LR", new[] { "lightroom" }),
        ("AU", new[] { "adobe audition" }),
        ("XD", new[] { "adobe xd" }),
        ("PDF", new[] { "adobe acrobat", "acrobat" }),
        ("Acrobat", new[] { "adobe acrobat" }),

        // 工程 / 开发
        ("CAD", new[] { "autocad" }),
        ("中望", new[] { "zwcad" }),
        ("浩辰", new[] { "gstarcad" }),
        ("天正", new[] { "t20", "tangent" }),
        ("项目管理", new[] { "project" }),
        ("思维导图", new[] { "xmind" }),
        ("压缩", new[] { "winrar" }),
        ("7Z", new[] { "7zip" }),
        ("数据库", new[] { "navicat", "database" }),
        ("截图", new[] { "snipaste" }),
        ("录屏", new[] { "obs" }),
        ("播放器", new[] { "potplayer", "vlc" }),

        // 游戏 / 平台
        ("战网", new[] { "battlenet", "blizzard" }),
        ("英雄联盟", new[] { "league of legends" }),
        ("原神", new[] { "genshin" }),
        ("米哈游", new[] { "mihoyo" }),
        ("蒸汽", new[] { "steam" }),
        ("开黑啦", new[] { "kook" }),
    };

    /// <summary>查询里的噪声词：版本号、位数、语言、常见包名尾巴。</summary>
    private static readonly string[] DropTokens =
    {
        "x64", "x86", "x32", "arm64", "win32", "win64", "amd64",
        "bit", "setup", "installer", "portable", "app", "application", "desktop",
        "官方版", "客户端", "免费版", "专业版", "精简版", "绿色版", "中文版", "破解版",
        "正式版", "最新版", "电脑版", "桌面版", "64位", "32位",
    };

    /// <summary>是否含中日韩字符（含中文的查询才值得翻别名表）。</summary>
    public static bool HasCjk(string value)
    {
        foreach (var ch in value)
        {
            if (ch >= 0x4E00 && ch <= 0x9FFF)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>去掉扩展名、括号补充、版本号、位数等噪声，只留能拿去搜的词。</summary>
    public static string Clean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var text = raw.Trim();

        if (text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            text.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            text = text[..^4];
        }

        // 括号里的通常是「(x64)」「（官方版）」「[2026]」，对搜索没帮助。
        foreach (var pair in new[] { ("(", ")"), ("（", "）"), ("[", "]"), ("【", "】") })
        {
            while (true)
            {
                var start = text.IndexOf(pair.Item1, StringComparison.Ordinal);
                if (start < 0)
                {
                    break;
                }

                var end = text.IndexOf(pair.Item2, start, StringComparison.Ordinal);
                if (end < 0)
                {
                    break;
                }

                text = (text[..start] + " " + text[(end + 1)..]).Trim();
            }
        }

        var tokens = text.Split(new[] { ' ', '\t', '_', '-', '+', '.' }, StringSplitOptions.RemoveEmptyEntries);

        var kept = new List<string>(tokens.Length);
        foreach (var token in tokens)
        {
            var lower = token.ToLowerInvariant();

            if (DropTokens.Contains(lower, StringComparer.Ordinal))
            {
                continue;
            }

            // 纯数字 / 版本号（v1.2.3、2026、64 之类）都丢掉。
            if (lower.All(ch => char.IsDigit(ch) || ch is 'v' or '.'))
            {
                continue;
            }

            kept.Add(token);
        }

        return string.Join(' ', kept).Trim();
    }

    /// <summary>
    /// 给一个查询产出所有值得搜的写法：先原样（清洗后），再补上中文别名对应的英文关键词。
    /// </summary>
    public static IReadOnlyList<string> Expand(string? raw, int max = 3)
    {
        var list = new List<string>();
        var cleaned = Clean(raw);
        if (cleaned.Length == 0)
        {
            return list;
        }

        list.Add(cleaned);

        foreach (var term in Lookup(cleaned))
        {
            if (list.Count >= max)
            {
                break;
            }

            if (!list.Contains(term, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(term);
            }
        }

        return list;
    }

    /// <summary>中文关键词 → 英文搜索词。先精确匹配，再按包含关系取最长的一条。</summary>
    public static IReadOnlyList<string> Lookup(string query)
    {
        var compact = new string(query.Where(ch => !char.IsWhiteSpace(ch)).ToArray());

        foreach (var (key, terms) in Map)
        {
            if (string.Equals(compact, key, StringComparison.OrdinalIgnoreCase))
            {
                return terms;
            }
        }

        (string Key, string[] Terms) best = default;
        foreach (var entry in Map)
        {
            if (entry.Key.Length < 2)
            {
                continue;
            }

            if (compact.Contains(entry.Key, StringComparison.OrdinalIgnoreCase) &&
                (best.Key is null || entry.Key.Length > best.Key.Length))
            {
                best = entry;
            }
        }

        return best.Key is null || best.Terms is null ? Array.Empty<string>() : best.Terms;
    }
}
