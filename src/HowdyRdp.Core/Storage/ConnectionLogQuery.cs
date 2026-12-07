using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.Storage;

/// <summary>ログの 1 行。読んだ元の行 (生ログ) と、どのファイルにあったかを持つ。</summary>
public sealed record ConnectionLogRecord(ConnectionLogEntry Entry, string RawLine, string FilePath);

/// <summary>絞り込みで見る項目。</summary>
public enum LogField
{
    /// <summary>どこか (すべての項目)。</summary>
    Any,

    /// <summary>接続先 (表示名・ホスト名・ポート)。伏せた行では空。</summary>
    Target,

    /// <summary>ホスト ID (短い ID でも、ハイフンありでも)。</summary>
    HostId,

    /// <summary>出来事 (connected、failed など。日本語の名前でも)。</summary>
    Event,

    UserName,

    /// <summary>ログオンの失敗の種類。</summary>
    LogonFailure,

    Message,

    /// <summary>接続 ID (1 回の接続の行を結ぶ ID)。</summary>
    ConnectionId,
}

/// <summary>絞り込みの比べ方。</summary>
public enum LogMatch
{
    Contains,
    NotContains,
    Equals,
    Regex,
}

/// <summary>絞り込みの条件 1 つ。値が空の条件は使わない。</summary>
public sealed record LogCondition(LogField Field, LogMatch Match, string Value);

/// <summary>
/// 接続ログの読み込みと絞り込み。ログビューアーの中身 (画面に依存しない部分)。
/// 伏せた行 (起動時のロック中の行) は、ファイルにある内容だけを見る。ホスト一覧から接続先を引いて足すことはしない。
/// </summary>
public static class ConnectionLogQuery
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>出来事の日本語の名前。</summary>
    public static string EventLabel(string evt) => evt switch
    {
        ConnectionEvents.Connecting => "接続開始",
        ConnectionEvents.Connected => "ログオン",
        ConnectionEvents.Disconnected => "切断",
        ConnectionEvents.Failed => "失敗",
        ConnectionEvents.Closed => "閉じた",
        ConnectionEvents.CredentialNotUsed => "パスワード取り出しなし",
        ConnectionEvents.PasswordReentered => "パスワード入れ直し",
        _ => evt,
    };

    /// <summary>
    /// フォルダーのログをすべて読む (古い順)。JSON の 1 行として読めない行は飛ばす。
    /// 読めないファイルは skipped に数える。
    /// </summary>
    public static IReadOnlyList<ConnectionLogRecord> ReadDirectory(string directory, out int skipped)
    {
        skipped = 0;
        var records = new List<ConnectionLogRecord>();
        if (!Directory.Exists(directory))
        {
            return records;
        }

        foreach (var path in Directory.EnumerateFiles(directory).Order(StringComparer.OrdinalIgnoreCase))
        {
            string[] lines;
            try
            {
                lines = File.ReadAllLines(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skipped++;
                continue;
            }

            foreach (var line in lines)
            {
                if (TryParse(line, out var entry))
                {
                    records.Add(new ConnectionLogRecord(entry, line, path));
                }
            }
        }

        return records.OrderBy(r => r.Entry.Time).ToList();
    }

    /// <summary>ログの 1 行を読む。接続ログの行でなければ false。</summary>
    public static bool TryParse(string line, out ConnectionLogEntry entry)
    {
        entry = null!;
        var text = line.Trim();
        if (text.Length == 0 || text[0] != '{')
        {
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<ConnectionLogEntry>(text, JsonOptions);
            if (parsed is null || parsed.Event.Length == 0 || parsed.HostId == Guid.Empty)
            {
                return false;
            }

            entry = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// 絞り込む。日付 (from - to、to はその日の終わりまで) はいつも「かつ」。
    /// 条件は matchAll なら「すべて満たす (AND)」、そうでなければ「どれかを満たす (OR)」。値が空の条件は使わない。
    /// 正規表現が正しくなければ <see cref="ArgumentException"/> (メッセージに理由)。
    /// </summary>
    public static IReadOnlyList<ConnectionLogRecord> Filter(
        IEnumerable<ConnectionLogRecord> records,
        IReadOnlyList<LogCondition> conditions,
        bool matchAll,
        DateTime? from = null,
        DateTime? to = null)
    {
        var active = conditions.Where(c => c.Value.Trim().Length > 0).Select(Compile).ToList();
        var start = from?.Date;
        var end = to?.Date.AddDays(1);
        return records.Where(r =>
        {
            var local = r.Entry.Time.LocalDateTime;
            if (start is { } s && local < s)
            {
                return false;
            }

            if (end is { } e && local >= e)
            {
                return false;
            }

            if (active.Count == 0)
            {
                return true;
            }

            return matchAll ? active.All(test => test(r.Entry)) : active.Any(test => test(r.Entry));
        }).ToList();
    }

    /// <summary>表示している行を、生ログ (元の JSON Lines) のテキストにする。</summary>
    public static string ToRawText(IEnumerable<ConnectionLogRecord> records) =>
        string.Concat(records.Select(r => r.RawLine.Trim() + Environment.NewLine));

    /// <summary>項目の文字列 (絞り込みと表示に使う)。</summary>
    public static IEnumerable<string> ValuesOf(ConnectionLogEntry e, LogField field) => field switch
    {
        LogField.Target => NonEmpty(e.Host, e.HostName, e.Port?.ToString(CultureInfo.InvariantCulture),
            e.HostName is null ? null : e.Port is null or 3389 ? e.HostName : $"{e.HostName}:{e.Port}"),
        LogField.HostId => [e.HostId.ToString("D"), e.HostId.ToString("N"), HostEntry.ShortIdOf(e.HostId)],
        LogField.Event => [e.Event, EventLabel(e.Event)],
        LogField.UserName => NonEmpty(e.UserName),
        LogField.LogonFailure => NonEmpty(e.LogonFailure),
        LogField.Message => NonEmpty(e.Message),
        LogField.ConnectionId => e.ConnectionId is { } c ? [c.ToString("D"), c.ToString("N")] : [],
        _ => Enum.GetValues<LogField>().Where(f => f != LogField.Any).SelectMany(f => ValuesOf(e, f))
            .Concat(NonEmpty(e.Time.LocalDateTime.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture), e.Source, e.AppVersion)),
    };

    private static Func<ConnectionLogEntry, bool> Compile(LogCondition condition)
    {
        var value = condition.Value.Trim();
        switch (condition.Match)
        {
            case LogMatch.Regex:
                Regex regex;
                try
                {
                    regex = new Regex(value, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
                }
                catch (ArgumentException ex)
                {
                    throw new ArgumentException($"正規表現が正しくありません: {value}\n{ex.Message}", ex);
                }

                return e => ValuesOf(e, condition.Field).Any(v => SafeIsMatch(regex, v));
            case LogMatch.Equals:
                return e => ValuesOf(e, condition.Field).Any(v => string.Equals(v, value, StringComparison.CurrentCultureIgnoreCase));
            case LogMatch.NotContains:
                return e => !ValuesOf(e, condition.Field).Any(v => v.Contains(value, StringComparison.CurrentCultureIgnoreCase));
            default:
                return e => ValuesOf(e, condition.Field).Any(v => v.Contains(value, StringComparison.CurrentCultureIgnoreCase));
        }
    }

    private static bool SafeIsMatch(Regex regex, string value)
    {
        try
        {
            return regex.IsMatch(value);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static IEnumerable<string> NonEmpty(params string?[] values) =>
        values.Where(v => !string.IsNullOrEmpty(v)).Select(v => v!);
}
