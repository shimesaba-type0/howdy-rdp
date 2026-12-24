using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace HowdyRdp.Core.Models;

/// <summary>
/// どのアプリを使っていても効くショートカット (コマンド入力欄を出すキー)。設定には「Ctrl+Alt+G」の形で書く。
/// よく使うキー (Ctrl+C など) をふさがないよう、使える組み合わせを絞る: 文字と数字は修飾キー 2 つ以上、Space と F1〜F24 は 1 つ以上。
/// Win キーは Windows 自身が多くを使っているので、Ctrl・Alt・Shift のどれかと文字との組み合わせだけ。Windows が使っているもの
/// (<see cref="WindowsUses"/>) は、登録できてしまうことがあるので、ここで外す。
/// </summary>
/// <param name="Key">仮想キー コード (文字と数字はその文字、Space は 0x20、F1 は 0x70)。</param>
public sealed record HotKey(bool Win, bool Ctrl, bool Alt, bool Shift, int Key)
{
    public const string DefaultText = "Ctrl+Alt+G";

    /// <summary>1.1.0-dev.127 だけの既定。ほかのアプリとぶつかりやすいので変えた。</summary>
    public const string FirstDefaultText = "Ctrl+Shift+Space";

    private const int Space = 0x20;
    private const int F1 = 0x70;
    private const int F4 = 0x73;
    private const int F12 = 0x7B;
    private const int F24 = 0x87;

    /// <summary>使ってよい組み合わせか。</summary>
    public bool IsValid
    {
        get
        {
            var modifiers = (Ctrl ? 1 : 0) + (Alt ? 1 : 0) + (Shift ? 1 : 0);
            if (Win)
            {
                return modifiers >= 1 && Key is >= 'A' and <= 'Z' && !WindowsUses;
            }

            if (!Ctrl && !Alt)
            {
                return false;
            }

            if (IsLetterOrDigit(Key))
            {
                return modifiers >= 2;
            }

            // Alt+F4 はウィンドウを閉じるキー。F12 はデバッガーのために空けておくことになっている
            return Key is Space or (>= F1 and <= F24) && Key != F12 && !(Key == F4 && Alt && !Ctrl && !Shift);
        }
    }

    /// <summary>Win キーと文字の組み合わせのうち、Windows が使っているもの (Microsoft の一覧と、ゲーム バー・アクセシビリティ・Office)。</summary>
    private bool WindowsUses
    {
        get
        {
            var letters = (Ctrl, Alt, Shift) switch
            {
                (false, false, true) => "AMRSTV",
                (true, false, false) => "CDFLMNOQSV",
                (false, true, false) => "BDGHKMRTW",
                (true, false, true) => "B",
                (true, true, true) => "ABCDEFGHIJKLMNOPQRSTUVWXYZ",
                _ => "",
            };
            return letters.Contains((char)Key, StringComparison.Ordinal);
        }
    }

    /// <summary>設定の文字を読む。読めないか、使ってはいけない組み合わせなら false。</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out HotKey? key)
    {
        key = null;
        var parts = (text ?? "").Split('+', StringSplitOptions.TrimEntries);
        bool win = false, ctrl = false, alt = false, shift = false;
        foreach (var part in parts[..^1])
        {
            switch (part.ToUpperInvariant())
            {
                case "WIN":
                    win = true;
                    break;
                case "CTRL":
                    ctrl = true;
                    break;
                case "ALT":
                    alt = true;
                    break;
                case "SHIFT":
                    shift = true;
                    break;
                default:
                    return false;
            }
        }

        var name = parts[^1].ToUpperInvariant();
        int code;
        if (name.Length == 1 && IsLetterOrDigit(name[0]))
        {
            code = name[0];
        }
        else if (name == "SPACE")
        {
            code = Space;
        }
        else if (name.Length is 2 or 3 && name[0] == 'F' && int.TryParse(name[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 24)
        {
            code = F1 + n - 1;
        }
        else
        {
            return false;
        }

        var parsed = new HotKey(win, ctrl, alt, shift, code);
        if (!parsed.IsValid)
        {
            return false;
        }

        key = parsed;
        return true;
    }

    /// <summary>「Ctrl+Alt+G」の形。</summary>
    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Win)
        {
            parts.Add("Win");
        }

        if (Ctrl)
        {
            parts.Add("Ctrl");
        }

        if (Alt)
        {
            parts.Add("Alt");
        }

        if (Shift)
        {
            parts.Add("Shift");
        }

        parts.Add(Key switch
        {
            Space => "Space",
            >= F1 and <= F24 => string.Create(CultureInfo.InvariantCulture, $"F{Key - F1 + 1}"),
            _ => ((char)Key).ToString(),
        });
        return string.Join('+', parts);
    }

    /// <summary>1.1.0-dev.127 が書いた値から、選んだキーを取り出す。そのときの既定なら、選んだものか分からないので null。</summary>
    internal static string? ChosenInFirstBuild(string? saved) => saved == FirstDefaultText ? null : saved;

    private static bool IsLetterOrDigit(int code) => code is (>= 'A' and <= 'Z') or (>= '0' and <= '9');
}
