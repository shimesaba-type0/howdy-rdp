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

    /// <summary>
    /// 接続先名 (ホスト一覧の表示名)。ログにある名前と、ホスト ID から引いた今の表示名の両方を見る。
    /// 伏せた行でも、今のホスト一覧に表示名があれば、その名前で探せる。
    /// </summary>
    Target,

    /// <summary>接続先のアドレス (ホスト名・ポート、「ホスト名:ポート」)。伏せた行では空。</summary>
    Address,

    /// <summary>接続先ホスト ID (短い ID でも、ハイフンありでも)。</summary>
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
/// 伏せた行 (起動時のロック中の行) の接続先名は、表示するときにホスト ID から今のホスト一覧の表示名を引く
/// (<see cref="TargetNameOf"/>)。ログのファイルには書かない。アドレスとユーザーは伏せたまま。
/// </summary>
public static class ConnectionLogQuery
{
    /// <summary>伏せた項目の表示。</summary>
    public const string HiddenText = "(伏せています)";

    /// <summary>ホスト一覧から引いた名前に付ける印 (詳細とコピーで使う)。</summary>
    public const string LookedUpSuffix = " (今のホスト一覧の名前)";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>出来事の日本語の名前。</summary>
    public static string EventLabel(string evt) => evt switch
    {
        ConnectionEvents.Connecting => "接続開始",
        ConnectionEvents.Reached => "接続先に到達",
        ConnectionEvents.ServerWarningShown => "接続先の確認の警告",
        ConnectionEvents.ServerWarningClosed => "警告を閉じた",
        ConnectionEvents.Connected => "ログオン",
        ConnectionEvents.Disconnected => "切断",
        ConnectionEvents.Failed => "失敗",
        ConnectionEvents.Closed => "閉じた",
        ConnectionEvents.CredentialNotUsed => "パスワード取り出しなし",
        ConnectionEvents.PasswordReentered => "パスワード入れ直し",
        ConnectionEvents.AppStarted => "アプリを開いた",
        ConnectionEvents.AppFailed => "アプリを開けなかった",
        _ => evt,
    };

    /// <summary>ログオンの失敗の種類の日本語の名前。</summary>
    public static string LogonFailureLabel(string? failure) => failure switch
    {
        null or "" => "",
        nameof(RdpLogonFailure.WrongCredentials) => "パスワードかユーザー名が違う",
        nameof(RdpLogonFailure.LockedOut) => "アカウントがロックされている",
        nameof(RdpLogonFailure.PasswordExpired) => "パスワードの期限切れ・変更が必要",
        nameof(RdpLogonFailure.AccountUnusable) => "アカウントが使えない (無効・期限切れ・制限)",
        _ => failure,
    };

    /// <summary>パスワードの取り出し元の日本語の名前。</summary>
    public static string SourceLabel(string? source) => source switch
    {
        null or "" => "",
        nameof(CredentialSourceKind.BuiltIn) => "内蔵の保管庫",
        nameof(CredentialSourceKind.KeePassXc) => "KeePassXC",
        _ => source,
    };

    /// <summary>接続先のアドレス (ポートが 3389 でなければ「ホスト名:ポート」)。伏せた行では空。</summary>
    public static string AddressOf(ConnectionLogEntry e) =>
        e.HostName is null ? "" : e.Port is null or 3389 ? e.HostName : $"{e.HostName}:{e.Port}";

    /// <summary>接続していた時間 (時:分:秒)。なければ空。</summary>
    public static string DurationText(ConnectionLogEntry e) =>
        e.DurationSeconds is { } s
            ? TimeSpan.FromSeconds(s).ToString(s >= 86400 ? @"d\.hh\:mm\:ss" : @"hh\:mm\:ss", CultureInfo.InvariantCulture)
            : "";

    /// <summary>
    /// 接続先名。伏せていない行はログにある名前。伏せた行は、nameOf でホスト ID から引いた今の表示名
    /// (lookedUp = true)。引けなければ (ホストを消した、表示名がない) 「(伏せています)」。
    /// </summary>
    public static string TargetNameOf(ConnectionLogEntry e, Func<Guid, string?>? nameOf, out bool lookedUp)
    {
        lookedUp = false;
        if (e.TargetHidden != true)
        {
            return e.Host ?? "";
        }

        var name = LookUp(e, nameOf);
        if (name is null)
        {
            return HiddenText;
        }

        lookedUp = true;
        return name;
    }

    /// <summary>
    /// 1 行を人が読む形にする (項目名と値)。伏せた項目は「(伏せています)」、ない項目は出さない。
    /// 伏せた行の接続先名だけは、nameOf があれば今のホスト一覧の表示名を出す (印付き)。アドレスとユーザーは伏せたまま。
    /// </summary>
    public static IReadOnlyList<(string Label, string Value)> Describe(ConnectionLogRecord record, Func<Guid, string?>? nameOf = null)
    {
        const string Hidden = HiddenText;
        var e = record.Entry;
        var hidden = e.TargetHidden == true;
        var target = TargetNameOf(e, nameOf, out var lookedUp);
        var rows = new List<(string, string)>
        {
            ("日時", e.Time.ToString("yyyy/MM/dd HH:mm:ss (zzz)", CultureInfo.InvariantCulture)),
            ("出来事", EventLabel(e.Event) == e.Event ? e.Event : $"{EventLabel(e.Event)} ({e.Event})"),
            ("接続先名", lookedUp ? target + LookedUpSuffix : target),
            ("アドレス", hidden ? Hidden : AddressOf(e)),
            ("ユーザー", hidden ? Hidden : e.UserName ?? ""),
            ("接続先ホスト ID", $"{HostEntry.ShortIdOf(e.HostId)}  ({e.HostId:D})"),
            ("接続 ID", e.ConnectionId is { } c ? c.ToString("D") : ""),
            ("接続していた時間", DurationText(e)),
            ("失敗の種類", e.LogonFailure is null ? "" : LogonFailureLabel(e.LogonFailure) == e.LogonFailure ? e.LogonFailure : $"{LogonFailureLabel(e.LogonFailure)} ({e.LogonFailure})"),
            ("切断の理由コード", e.Reason?.ToString(CultureInfo.InvariantCulture) ?? ""),
            ("拡張理由コード", e.ExtendedReason?.ToString(CultureInfo.InvariantCulture) ?? ""),
            ("メッセージ", e.Message ?? ""),
            ("パスワードの取り出し元", SourceLabel(e.Source)),
            ("接続先を伏せた行", hidden ? "はい (起動時のロック中の行)" : ""),
            ("アプリのバージョン", e.AppVersion ?? ""),
            ("ファイル", record.FilePath),
        };
        return rows.Where(r => r.Item2.Length > 0).ToList();
    }

    /// <summary>1 行を「項目: 値」のテキストにする (人が読む形のコピー)。</summary>
    public static string ToReadableText(ConnectionLogRecord record, Func<Guid, string?>? nameOf = null) =>
        string.Concat(Describe(record, nameOf).Select(r => $"{r.Label}: {r.Value.ReplaceLineEndings(" ")}{Environment.NewLine}"));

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
    /// nameOf があれば、接続先名はホスト ID から引いた今の表示名でも探す (伏せた行も)。
    /// </summary>
    public static IReadOnlyList<ConnectionLogRecord> Filter(
        IEnumerable<ConnectionLogRecord> records,
        IReadOnlyList<LogCondition> conditions,
        bool matchAll,
        DateTime? from = null,
        DateTime? to = null,
        Func<Guid, string?>? nameOf = null)
    {
        var active = conditions.Where(c => c.Value.Trim().Length > 0).Select(c => Compile(c, nameOf)).ToList();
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

    /// <summary>
    /// 項目の文字列 (絞り込みと表示に使う)。接続先名は、ログにある名前と、nameOf で引いた今の表示名。
    /// 伏せた行のアドレスとユーザーは空のまま。
    /// </summary>
    public static IEnumerable<string> ValuesOf(ConnectionLogEntry e, LogField field, Func<Guid, string?>? nameOf = null) => field switch
    {
        LogField.Target => NonEmpty(e.Host, LookUp(e, nameOf)),
        LogField.Address => NonEmpty(e.HostName, e.Port?.ToString(CultureInfo.InvariantCulture), AddressOf(e), e.HostName is null ? null : $"{e.HostName}:{e.Port ?? 3389}"),
        LogField.HostId => [e.HostId.ToString("D"), e.HostId.ToString("N"), HostEntry.ShortIdOf(e.HostId)],
        LogField.Event => [e.Event, EventLabel(e.Event)],
        LogField.UserName => NonEmpty(e.UserName),
        LogField.LogonFailure => NonEmpty(e.LogonFailure, LogonFailureLabel(e.LogonFailure)),
        LogField.Message => NonEmpty(e.Message),
        LogField.ConnectionId => e.ConnectionId is { } c ? [c.ToString("D"), c.ToString("N")] : [],
        _ => Enum.GetValues<LogField>().Where(f => f != LogField.Any).SelectMany(f => ValuesOf(e, f, nameOf))
            .Concat(NonEmpty(e.Time.LocalDateTime.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture), e.Source, e.AppVersion)),
    };

    /// <summary>ホスト ID から今の表示名を引く。空白だけの名前や、引けないときは null。</summary>
    private static string? LookUp(ConnectionLogEntry e, Func<Guid, string?>? nameOf)
    {
        if (nameOf is null)
        {
            return null;
        }

        var name = nameOf(e.HostId);
        return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
    }

    private static Func<ConnectionLogEntry, bool> Compile(LogCondition condition, Func<Guid, string?>? nameOf)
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

                return e => ValuesOf(e, condition.Field, nameOf).Any(v => SafeIsMatch(regex, v));
            case LogMatch.Equals:
                return e => ValuesOf(e, condition.Field, nameOf).Any(v => string.Equals(v, value, StringComparison.CurrentCultureIgnoreCase));
            case LogMatch.NotContains:
                return e => !ValuesOf(e, condition.Field, nameOf).Any(v => v.Contains(value, StringComparison.CurrentCultureIgnoreCase));
            default:
                return e => ValuesOf(e, condition.Field, nameOf).Any(v => v.Contains(value, StringComparison.CurrentCultureIgnoreCase));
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
