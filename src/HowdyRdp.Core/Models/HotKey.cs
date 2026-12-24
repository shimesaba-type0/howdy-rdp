using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace HowdyRdp.Core.Models;

/// <summary>
/// どのアプリを使っていても効くショートカット (コマンド入力欄を出すキー)。設定には「Ctrl+Shift+Space」の形で書く。
/// よく使うキー (Ctrl+C など) をふさがないよう、使える組み合わせを絞る: 文字と数字は修飾キー 2 つ以上、Space と F1〜F24 は 1 つ以上。
/// Windows キーは Windows 自身がほとんど使っているので選べない。
/// </summary>
/// <param name="Key">仮想キー コード (文字と数字はその文字、Space は 0x20、F1 は 0x70)。</param>
public sealed record HotKey(bool Ctrl, bool Alt, bool Shift, int Key)
{
    public const string DefaultText = "Ctrl+Shift+Space";

    private const int Space = 0x20;
    private const int F1 = 0x70;
    private const int F4 = 0x73;
    private const int F24 = 0x87;

    /// <summary>使ってよい組み合わせか。</summary>
    public bool IsValid
    {
        get
        {
            var modifiers = (Ctrl ? 1 : 0) + (Alt ? 1 : 0) + (Shift ? 1 : 0);
            if (!Ctrl && !Alt)
            {
                return false;
            }

            if (IsLetterOrDigit(Key))
            {
                return modifiers >= 2;
            }

            // Alt+F4 はウィンドウを閉じるキー
            return Key is Space or (>= F1 and <= F24) && !(Key == F4 && Alt && !Ctrl && !Shift);
        }
    }

    /// <summary>設定の文字を読む。読めないか、使ってはいけない組み合わせなら false。</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out HotKey? key)
    {
        key = null;
        var parts = (text ?? "").Split('+', StringSplitOptions.TrimEntries);
        bool ctrl = false, alt = false, shift = false;
        foreach (var part in parts[..^1])
        {
            switch (part.ToUpperInvariant())
            {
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

        var parsed = new HotKey(ctrl, alt, shift, code);
        if (!parsed.IsValid)
        {
            return false;
        }

        key = parsed;
        return true;
    }

    /// <summary>「Ctrl+Shift+Space」の形。</summary>
    public override string ToString()
    {
        var parts = new List<string>(4);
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

    private static bool IsLetterOrDigit(int code) => code is (>= 'A' and <= 'Z') or (>= '0' and <= '9');
}
