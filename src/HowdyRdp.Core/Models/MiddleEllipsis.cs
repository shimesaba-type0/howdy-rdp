using System.Globalization;

namespace HowdyRdp.Core.Models;

/// <summary>
/// 長い名前の真ん中を「…」にして、前と後ろを残す。
/// 会社の名前は「前は同じで後ろの番号だけ違う」(web-tokyo-01 と web-tokyo-02) が多いので、後ろを消す省略では見分けがつかない。
/// 何文字残すかは、欄に入るかどうか (fits) で決める。幅は画面の部品が測る。
/// </summary>
public static class MiddleEllipsis
{
    public const string Mark = "…";

    /// <summary>前を少し多めに残す (前 6 : 後ろ 4)。ドメイン\ユーザーの頭と、番号の付いた後ろの両方が残る。</summary>
    private static int HeadOf(int keep) => keep - Math.Max(1, keep * 2 / 5);

    /// <summary>入るならそのまま。入らなければ、入るいちばん長い「前…後ろ」。「前1…後ろ1」でも入らなければ、その形を返す (はみ出た分は欄で切れる)。</summary>
    public static string Fit(string text, Func<string, bool> fits)
    {
        if (fits(text))
        {
            return text;
        }

        // 残す数が少ないほど入りやすいので、入るいちばん長い形を二分探索で探す (幅を測る回数を減らす)
        var elements = Elements(text);
        string? best = null;
        for (int lo = 2, hi = elements.Length - 1; lo <= hi;)
        {
            var keep = (lo + hi) / 2;
            var cut = Cut(elements, HeadOf(keep), keep - HeadOf(keep));
            if (fits(cut))
            {
                best = cut;
                lo = keep + 1;
            }
            else
            {
                hi = keep - 1;
            }
        }

        if (best is not null)
        {
            return best;
        }

        // 3 文字までは、縮めても長さが変わらないのでそのまま
        return elements.Length > 3 ? Cut(elements, 1, 1) : text;
    }

    /// <summary>
    /// まとめて省略する。ちがう名前が同じ見た目になったら、見分けがつくところまで前と後ろの配分を変える
    /// (svc-backup-01 と svc-batch-01 が両方 svc-b…-01 にならないように)。どうしても入らなければ、それぞれの Fit のまま。
    /// </summary>
    /// <param name="fits">(何番目の名前か, 形) が欄に入るか。行ごとに幅がちがうので番号も渡す。</param>
    public static IReadOnlyList<string> FitDistinct(IReadOnlyList<string> texts, Func<int, string, bool> fits)
    {
        var labels = texts.Select((t, i) => Fit(t, s => fits(i, s))).ToArray();
        var clashes = Enumerable.Range(0, texts.Count)
            .GroupBy(i => labels[i], StringComparer.Ordinal)
            .Where(g => g.Select(i => texts[i]).Distinct(StringComparer.Ordinal).Count() > 1);
        foreach (var clash in clashes)
        {
            // 同じ名前の行 (お気に入りと元のグループに出る同じホストなど) は、同じ形でいい。ちがう名前ごとに形を探す
            var members = clash.ToArray();
            var names = members.Select(i => texts[i]).Distinct(StringComparer.Ordinal).ToArray();
            var elements = names.Select(Elements).ToArray();
            var longest = elements.Max(e => e.Length);
            Dictionary<string, string>? found = null;
            for (var keep = longest - 1; keep >= 2 && found is null; keep--)
            {
                foreach (var head in HeadsNearPreferred(keep))
                {
                    var forms = elements.Select(e => e.Length <= keep ? string.Concat(e) : Cut(e, head, keep - head)).ToArray();
                    if (forms.Distinct(StringComparer.Ordinal).Count() != forms.Length)
                    {
                        continue;
                    }

                    var formOf = names.Zip(forms).ToDictionary(p => p.First, p => p.Second, StringComparer.Ordinal);
                    if (members.All(i => fits(i, formOf[texts[i]])))
                    {
                        found = formOf;
                        break;
                    }
                }
            }

            if (found is not null)
            {
                foreach (var i in members)
                {
                    labels[i] = found[texts[i]];
                }
            }
        }

        return labels;
    }

    /// <summary>前に残す数を、いつもの配分に近い順に。</summary>
    private static IEnumerable<int> HeadsNearPreferred(int keep)
    {
        var preferred = HeadOf(keep);
        yield return preferred;
        for (var d = 1; d < keep; d++)
        {
            if (preferred - d >= 1)
            {
                yield return preferred - d;
            }

            if (preferred + d <= keep - 1)
            {
                yield return preferred + d;
            }
        }
    }

    private static string Cut(string[] elements, int head, int tail) =>
        string.Concat(elements[..head]) + Mark + string.Concat(elements[^tail..]);

    /// <summary>文字のまとまり (絵文字や結合文字を途中で割らない)。</summary>
    private static string[] Elements(string text)
    {
        var list = new List<string>();
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            list.Add(e.GetTextElement());
        }

        return [.. list];
    }
}
