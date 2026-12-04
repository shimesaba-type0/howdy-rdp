using System.Globalization;

namespace HowdyRdp.Core.Models;

/// <summary>グループやホストに付ける色。おすすめの 24 色と、"#RRGGBB" の扱い。</summary>
public static class HostColors
{
    /// <summary>おすすめの 24 色 (区別しやすく、白い文字も黒い文字も載せられるもの)。</summary>
    public static readonly IReadOnlyList<(string Name, string Hex)> Palette =
    [
        ("赤", "#E53935"),
        ("濃い赤", "#B71C1C"),
        ("えんじ", "#880E4F"),
        ("ピンク", "#D81B60"),
        ("紫", "#8E24AA"),
        ("濃い紫", "#5E35B1"),
        ("藍", "#3949AB"),
        ("青", "#1E88E5"),
        ("水色", "#039BE5"),
        ("空色", "#81D4FA"),
        ("シアン", "#00ACC1"),
        ("青緑", "#00897B"),
        ("緑", "#43A047"),
        ("濃い緑", "#2E7D32"),
        ("黄緑", "#7CB342"),
        ("ライム", "#C0CA33"),
        ("黄", "#FDD835"),
        ("山吹", "#FFB300"),
        ("オレンジ", "#FB8C00"),
        ("濃いオレンジ", "#F4511E"),
        ("茶", "#6D4C41"),
        ("灰", "#757575"),
        ("青灰", "#546E7A"),
        ("黒", "#212121"),
    ];

    /// <summary>"#RRGGBB" か "RRGGBB" を "#RRGGBB" (大文字) にする。それ以外は null。</summary>
    public static string? Normalize(string? value)
    {
        var s = (value ?? "").Trim().TrimStart('#');
        if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
        {
            return null;
        }

        return "#" + s.ToUpperInvariant();
    }

    /// <summary>(R, G, B)。形が正しくなければ null。</summary>
    public static (int R, int G, int B)? ToRgb(string? value)
    {
        var hex = Normalize(value);
        if (hex is null)
        {
            return null;
        }

        var n = int.Parse(hex[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return ((n >> 16) & 0xFF, (n >> 8) & 0xFF, n & 0xFF);
    }

    public static string FromRgb(int r, int g, int b) =>
        $"#{Math.Clamp(r, 0, 255):X2}{Math.Clamp(g, 0, 255):X2}{Math.Clamp(b, 0, 255):X2}";

    /// <summary>この色の上に載せる文字は白がよいか (暗い色なら白)。</summary>
    public static bool PrefersWhiteText(string? value)
    {
        if (ToRgb(value) is not { } c)
        {
            return false;
        }

        // 相対輝度 (sRGB) で判断する
        static double Lin(int v)
        {
            var x = v / 255.0;
            return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        }

        var l = (0.2126 * Lin(c.R)) + (0.7152 * Lin(c.G)) + (0.0722 * Lin(c.B));
        return l < 0.4;
    }

    /// <summary>おすすめの色ならその名前、そうでなければ "#RRGGBB"。</summary>
    public static string NameOf(string? value)
    {
        var hex = Normalize(value);
        if (hex is null)
        {
            return "なし";
        }

        foreach (var (name, h) in Palette)
        {
            if (h == hex)
            {
                return name;
            }
        }

        return hex;
    }
}
