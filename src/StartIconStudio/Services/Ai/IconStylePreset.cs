namespace StartIconStudio.Services.Ai;

/// <summary>
/// 风格预设：每种风格就是一段打磨过的提示词 + 一个代表色。
/// 代表色用于「AI 制图」页里的瓦片底色，让这一页的图标一眼看出跟别的页不一样（彩色）。
/// </summary>
public sealed record IconStylePreset(
    string Id,
    string Label,
    string Hint,
    string AccentHex,
    string SecondaryHex,
    string Prompt,
    string Negative);

public static class IconStyles
{
    public const string Fluent2 = "fluent2";

    public static readonly IconStylePreset[] All =
    {
        new(
            Fluent2,
            "Fluent 2",
            "Windows 11 原生观感：圆角方块、柔和渐变、轻亚克力层次",
            "#0F6CBD",
            "#7C3AED",
            "Windows 11 Fluent Design 2 app icon, rounded square tile, smooth cool gradient, subtle acrylic translucency, "
            + "soft inner highlight along the top edge, thin light rim, single flat centered geometric glyph, crisp edges, "
            + "clean studio lighting, product icon render, no text",
            "text, letters, words, watermark, frame, multiple icons, clutter, blur"),
        new(
            "material3",
            "Material You",
            "Material Design 3：圆润造型、同色系分层、明快色调",
            "#0B6BCB",
            "#12B886",
            "Material Design 3 (Material You) app icon, rounded squircle shape, tonal color palette with one dominant hue "
            + "and soft pastel accents, flat layered shapes, gentle gradient, single simple symbolic glyph, consistent geometry, no text",
            "text, letters, watermark, photorealistic, noise, multiple icons"),
        new(
            "oneui",
            "One UI",
            "三星 One UI：大圆角、纯净渐变底、单个粗笔画符号",
            "#3B5BDB",
            "#F06595",
            "Samsung One UI style app icon, very rounded square, smooth solid pastel gradient background, "
            + "one bold minimal glyph with heavy rounded strokes, soft ambient shadow, pristine and simple, no text",
            "text, letters, watermark, gradient banding, multiple icons, busy detail"),
        new(
            "liquidglass",
            "Liquid Glass",
            "通透玻璃质感：折射、高光、液滴层次（iOS 26 风）",
            "#22B8CF",
            "#845EF7",
            "Liquid Glass style app icon, translucent frosted glass layers with refraction and specular highlights, "
            + "colorful light blooming behind glass, soft caustics, depth and curvature, rounded square, "
            + "single elegant emblem centered, extremely polished render, no text",
            "text, letters, watermark, opaque flat fill, multiple icons, muddy colors"),
        new(
            "macos",
            "macOS Big Sur",
            "squircle 大圆角、柔和投影、温润渐变",
            "#E8590C",
            "#F59F00",
            "macOS Big Sur app icon, squircle shape with soft drop shadow, warm smooth gradient, glossy top highlight, "
            + "precise geometry, centered symbolic glyph, photorealistic product icon render, no text",
            "text, letters, watermark, harsh outline, multiple icons"),
        new(
            "neon",
            "霓虹暗夜",
            "深色底 + 青紫霓虹勾线，适合暗色开始菜单",
            "#15AABF",
            "#E64980",
            "dark obsidian rounded square app icon, symbol drawn with glowing neon lines, cyan and magenta rim light, "
            + "glass reflections, cyberpunk mood, very high contrast, centered emblem, no text",
            "text, letters, watermark, daylight, pastel, washed out, multiple icons"),
        new(
            "outline",
            "极简线条",
            "白底单色粗线符号，缩到 16px 也清楚",
            "#495057",
            "#868E96",
            "minimal flat icon, single bold monochrome glyph on a plain white rounded square, generous whitespace, "
            + "crisp vector look, geometric and symmetrical, maximum legibility at small size, no text",
            "text, letters, watermark, shading, texture, multiple icons, color noise"),
    };

    public static IconStylePreset ById(string? id) =>
        All.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}
