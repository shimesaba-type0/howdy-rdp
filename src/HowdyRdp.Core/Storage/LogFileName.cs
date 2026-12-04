using System.Globalization;
using System.Text;

namespace HowdyRdp.Core.Storage;

/// <summary>
/// 接続ログのファイル名の書式。Tera Term と同じく、% は日時 (strftime と同じ文字)、&amp; は接続先の情報。
/// 日時は、その接続を始めた時刻。ファイル名に使えない文字は _ に置き換える。
/// </summary>
public static class LogFileName
{
    /// <summary>使える記号と意味 (設定画面に出す)。</summary>
    public static readonly IReadOnlyList<(string Token, string Meaning)> Tokens =
    [
        ("%Y", "年 (4 桁)"),
        ("%y", "年 (下 2 桁)"),
        ("%m", "月 (01-12)"),
        ("%d", "日 (01-31)"),
        ("%H", "時 (00-23)"),
        ("%M", "分 (00-59)"),
        ("%S", "秒 (00-59)"),
        ("%%", "% そのもの"),
        ("&h", "ホスト名 (接続先)"),
        ("&n", "表示名"),
        ("&u", "ユーザー名 (接続に使う名前)"),
        ("&p", "ポート"),
        ("&&", "& そのもの"),
    ];

    private static readonly char[] Invalid = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    private static readonly string[] Reserved =
    [
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    ];

    /// <summary>書式に、日より細かい時刻 (時・分・秒) が入っているか。入っていれば接続ごとのファイルになる。</summary>
    public static bool HasTimeOfDay(string format) =>
        format.Contains("%H", StringComparison.Ordinal)
        || format.Contains("%M", StringComparison.Ordinal)
        || format.Contains("%S", StringComparison.Ordinal);

    public static string Expand(string format, DateTimeOffset time, string host, string displayName, string userName, int? port)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < format.Length; i++)
        {
            var c = format[i];
            if ((c == '%' || c == '&') && i + 1 < format.Length)
            {
                var next = format[i + 1];
                var value = (c, next) switch
                {
                    ('%', 'Y') => time.ToString("yyyy", CultureInfo.InvariantCulture),
                    ('%', 'y') => time.ToString("yy", CultureInfo.InvariantCulture),
                    ('%', 'm') => time.ToString("MM", CultureInfo.InvariantCulture),
                    ('%', 'd') => time.ToString("dd", CultureInfo.InvariantCulture),
                    ('%', 'H') => time.ToString("HH", CultureInfo.InvariantCulture),
                    ('%', 'M') => time.ToString("mm", CultureInfo.InvariantCulture),
                    ('%', 'S') => time.ToString("ss", CultureInfo.InvariantCulture),
                    ('%', '%') => "%",
                    ('&', 'h') => host,
                    ('&', 'n') => displayName,
                    ('&', 'u') => userName,
                    ('&', 'p') => port?.ToString(CultureInfo.InvariantCulture) ?? "-",
                    ('&', '&') => "&",
                    _ => null,
                };
                if (value is not null)
                {
                    sb.Append(value);
                    i++;
                    continue;
                }
            }

            sb.Append(c);
        }

        return Sanitize(sb.ToString());
    }

    /// <summary>ファイル名に使えない文字を _ にする。フォルダーの区切り (\ /) も置き換えるので、保存先の外には出ない。</summary>
    public static string Sanitize(string name)
    {
        var chars = name.Select(ch => ch < 0x20 || Invalid.Contains(ch) ? '_' : ch).ToArray();
        var result = new string(chars).Trim().TrimEnd('.', ' ');
        if (result.Length == 0 || result.All(ch => ch == '.'))
        {
            return "connections.jsonl";
        }

        var stem = result.Split('.')[0];
        if (Reserved.Contains(stem, StringComparer.OrdinalIgnoreCase))
        {
            result = "_" + result;
        }

        return result.Length > 200 ? result[..200] : result;
    }
}
