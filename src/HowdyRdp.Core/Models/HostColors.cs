using System.Globalization;

namespace HowdyRdp.Core.Models;

/// <summary>グループやホストに付ける色。おすすめの 24 色と、"#RRGGBB" の扱い。</summary>
public static class HostColors
{
    /// <summary>色を選ぶ画面の 1 行の数 (色相の数)。</summary>
    public const int PaletteColumns = 12;

    /// <summary>
    /// おすすめの 24 色。Gmail のラベルの色のような、やわらかい色 (12 色相 × 淡い・ふつうの 2 段)。
    /// 色相を増やして、隣どうしでも見分けやすくした。どの色も、上に載せる黒い文字が読みやすい明るさにしてある。
    /// </summary>
    public static readonly IReadOnlyList<(string Name, string Hex)> Palette =
    [
        ("淡い赤", "#F7C7C5"),
        ("淡いオレンジ", "#F7D9C5"),
        ("淡い山吹", "#F7E6C5"),
        ("淡い黄", "#F7F2C5"),
        ("淡い黄緑", "#E2F7C5"),
        ("淡い緑", "#C5F7D1"),
        ("淡い青緑", "#C5F7ED"),
        ("淡い水色", "#C5EDF7"),
        ("淡い青", "#C5DAF7"),
        ("淡い藍", "#C5C9F7"),
        ("淡い紫", "#DCC5F7"),
        ("淡いピンク", "#F7C5E2"),
        ("赤", "#E48E8B"),
        ("オレンジ", "#E4AF8B"),
        ("山吹", "#E4C68B"),
        ("黄", "#E4DB8B"),
        ("黄緑", "#BFE48B"),
        ("緑", "#8BE4A1"),
        ("青緑", "#8BE4D2"),
        ("水色", "#8BD2E4"),
        ("青", "#8BB0E4"),
        ("藍", "#8B93E4"),
        ("紫", "#B58BE4"),
        ("ピンク", "#E48BBF"),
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

    /// <summary>
    /// この色の上に載せる文字は白がよいか。黒い文字と白い文字のどちらのコントラストが高いかで決める (WCAG の式)。
    /// おすすめの色はどれも黒い文字になる。自分で選んだ暗い色なら白い文字。
    /// </summary>
    public static bool PrefersWhiteText(string? value)
    {
        if (ToRgb(value) is not { } c)
        {
            return false;
        }

        var l = RelativeLuminance(c.R, c.G, c.B);
        var withWhite = 1.05 / (l + 0.05);
        var withDark = (l + 0.05) / (DarkTextLuminance + 0.05);
        return withWhite > withDark;
    }

    /// <summary>色の上に載せる黒い文字の色 (真っ黒より少しやわらかい)。</summary>
    public const string DarkText = "#202124";

    private static readonly double DarkTextLuminance = RelativeLuminance(0x20, 0x21, 0x24);

    /// <summary>相対輝度 (sRGB)。</summary>
    public static double RelativeLuminance(int r, int g, int b)
    {
        static double Lin(int v)
        {
            var x = v / 255.0;
            return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Lin(r)) + (0.7152 * Lin(g)) + (0.0722 * Lin(b));
    }

    /// <summary>2 つの色のコントラスト比 (1 から 21)。</summary>
    public static double ContrastRatio(string a, string b)
    {
        var x = ToRgb(a) ?? (0, 0, 0);
        var y = ToRgb(b) ?? (0, 0, 0);
        var la = RelativeLuminance(x.R, x.G, x.B);
        var lb = RelativeLuminance(y.R, y.G, y.B);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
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
