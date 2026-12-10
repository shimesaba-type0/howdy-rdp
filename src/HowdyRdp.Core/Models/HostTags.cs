namespace HowdyRdp.Core.Models;

/// <summary>タグの色。色はタグの名前ごとに 1 つ (どのホストでも同じ色)。</summary>
public sealed class TagColor
{
    public string Name { get; set; } = "";

    /// <summary>"#RRGGBB"。</summary>
    public string Color { get; set; } = "";

    public TagColor Clone() => (TagColor)MemberwiseClone();
}

/// <summary>ホストに付けるタグ (本番・開発・AD・監視 など、自由に何個でも)。</summary>
public static class HostTags
{
    /// <summary>1 ホストで色を付けて出すタグの数。3 個目からの色つきタグは、灰色で出す。</summary>
    public const int MaxColored = 2;

    /// <summary>1 ホストに付けられるタグの数。</summary>
    public const int MaxCount = 20;

    /// <summary>タグ 1 個の最大の文字数。</summary>
    public const int MaxLength = 24;

    /// <summary>入力の区切り (カンマ・読点・改行)。タグの中の空白はそのまま残す (例: 「証明書 3月まで」)。</summary>
    private static readonly char[] Separators = [',', '、', '，', '\r', '\n', '\t'];

    /// <summary>「本番, AD、監視」のような入力を、タグの並びにする。</summary>
    public static List<string> Parse(string? text) =>
        Normalize((text ?? "").Split(Separators, StringSplitOptions.None));

    /// <summary>編集の欄に出す形 (「, 」で区切る)。</summary>
    public static string Format(IEnumerable<string>? tags) => string.Join(", ", tags ?? []);

    /// <summary>前後の空白を取り、空のものと重なり (大文字小文字は区別しない) を除き、長すぎれば切る。並びは入れた順のまま。</summary>
    public static List<string> Normalize(IEnumerable<string>? tags)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in tags ?? [])
        {
            var tag = string.Join(' ', (raw ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (tag.Length == 0)
            {
                continue;
            }

            if (tag.Length > MaxLength)
            {
                tag = tag[..MaxLength].TrimEnd();
            }

            if (seen.Add(tag))
            {
                result.Add(tag);
            }

            if (result.Count >= MaxCount)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>
    /// 出す順と色。色つきのタグを先に (付けた順)、残りをあと。色を付けて出すのは先頭から <see cref="MaxColored"/> 個まで。
    /// </summary>
    public static IReadOnlyList<(string Name, string? Color)> Arrange(IEnumerable<string>? tags, Func<string, string?> colorOf)
    {
        var all = Normalize(tags).Select(t => (Name: t, Color: HostColors.Normalize(colorOf(t)))).ToList();
        var colored = all.Where(t => t.Color is not null).ToList();
        var plain = all.Where(t => t.Color is null);
        return colored.Take(MaxColored)
            .Concat(colored.Skip(MaxColored).Select(t => (t.Name, Color: (string?)null)))
            .Concat(plain)
            .ToList();
    }

    /// <summary>タグを含めて探す (部分一致、大文字小文字は区別しない)。</summary>
    public static bool Matches(IEnumerable<string>? tags, string query) =>
        (tags ?? []).Any(t => t.Contains(query, StringComparison.CurrentCultureIgnoreCase));
}
