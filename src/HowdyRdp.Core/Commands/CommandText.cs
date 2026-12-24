using System.Text;

namespace HowdyRdp.Core.Commands;

/// <summary>カンマで区切った 1 つ分。引用符で囲んだものは、* と ? もただの文字として扱う。</summary>
internal sealed record CommandPart(string Text, bool Quoted)
{
    public bool IsWildcard => !Quoted && (Text.Contains('*', StringComparison.Ordinal) || Text.Contains('?', StringComparison.Ordinal));
}

/// <summary>空白で区切った 1 語。</summary>
/// <param name="Parts">カンマで区切った中身 (1 つ以上)。</param>
/// <param name="LastPartStart">最後の区切りの始まりの位置 (補うときに、その前を残すため)。</param>
internal sealed record CommandToken(IReadOnlyList<CommandPart> Parts, int LastPartStart)
{
    public bool IsEmpty => Parts is [{ Text.Length: 0 }];

    /// <summary>複数のホストを選ぶ書き方か (カンマか、* ?)。</summary>
    public bool IsMulti => Parts.Count > 1 || Parts.Any(p => p.IsWildcard);
}

/// <summary>
/// コマンド入力欄の文字を語に分ける。名前に空白やカンマがあるホストは "検証用 PC" のように囲む。
/// 日本語入力のまま打っても通るように、全角の空白・カンマ・* ? も半角と同じに扱う。
/// </summary>
internal static class CommandText
{
    /// <summary>語に分ける。空白で終わっていたら、最後に空の語を足す (次の語を打ち始めるところなので)。</summary>
    /// <param name="text">打ってある文字。</param>
    /// <param name="isCommand">コマンドの名前か。「disconnect ,web01」のカンマを、コマンドの続きにしないため。</param>
    public static IReadOnlyList<CommandToken> Split(string text, Func<string, bool> isCommand)
    {
        var tokens = new List<CommandToken>();
        var i = 0;
        while (true)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            if (i >= text.Length)
            {
                if (tokens.Count == 0 || char.IsWhiteSpace(text[^1]))
                {
                    tokens.Add(new CommandToken([new CommandPart("", false)], text.Length));
                }

                return tokens;
            }

            tokens.Add(ReadToken(text, ref i, tokens.Count == 0 ? isCommand : _ => false));
            if (i >= text.Length)
            {
                return tokens;
            }
        }
    }

    /// <summary>名前を、1 語として打てる形にする (空白や記号があれば囲む。中の " は 2 つ重ねる)。</summary>
    public static string Quote(string name) =>
        name.Length == 0 || name.Any(c => char.IsWhiteSpace(c) || IsComma(c) || Narrow(c) is '*' or '?' or '"')
            ? $"\"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
            : name;

    private static CommandToken ReadToken(string text, ref int i, Func<string, bool> endsBeforeComma)
    {
        var parts = new List<CommandPart>();
        var current = new StringBuilder();
        var quoted = false;
        var inQuote = false;
        var partStart = i;
        for (; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuote && c == '"' && i + 1 < text.Length && text[i + 1] == '"')
            {
                current.Append(c);
                i++;
            }
            else if (c == '"')
            {
                inQuote = !inQuote;
                quoted = true;
            }
            else if (inQuote)
            {
                current.Append(c);
            }
            else if (IsComma(c))
            {
                parts.Add(new CommandPart(current.ToString(), quoted));
                current.Clear();
                quoted = false;

                // 「web01, dc01」のように、カンマの後の空白は飛ばす
                while (i + 1 < text.Length && char.IsWhiteSpace(text[i + 1]))
                {
                    i++;
                }

                partStart = i + 1;
            }
            else if (char.IsWhiteSpace(c))
            {
                // 「web01 ,dc01」のように、空白の後がカンマなら同じ語の続き
                var next = i;
                while (next < text.Length && char.IsWhiteSpace(text[next]))
                {
                    next++;
                }

                if (next >= text.Length || !IsComma(text[next]) || (parts.Count == 0 && !quoted && endsBeforeComma(current.ToString())))
                {
                    break;
                }

                i = next - 1;
            }
            else
            {
                current.Append(Narrow(c));
            }
        }

        parts.Add(new CommandPart(current.ToString(), quoted));
        return new CommandToken(parts, partStart);
    }

    private static bool IsComma(char c) => c is ',' or '，' or '、';

    private static char Narrow(char c) => c switch
    {
        '＊' => '*',
        '？' => '?',
        _ => c,
    };
}
