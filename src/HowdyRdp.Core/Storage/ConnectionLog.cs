using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.Storage;

/// <summary>接続ログの出来事。</summary>
public static class ConnectionEvents
{
    /// <summary>パスワードを取り出して、接続を始めた。</summary>
    public const string Connecting = "connecting";

    /// <summary>接続先に届いた (通信がつながった。ログオンはまだ)。</summary>
    public const string Reached = "reached";

    /// <summary>
    /// 接続先の確認の警告 (証明書を確かめられない など) が出た。
    /// 「はい」を押すまで接続は先へ進まない。
    /// </summary>
    public const string ServerWarningShown = "server_warning_shown";

    /// <summary>接続先の確認の警告が閉じられた (「はい」か「いいえ」かは、このあとの行で分かる)。</summary>
    public const string ServerWarningClosed = "server_warning_closed";

    /// <summary>リモートにログオンできた。</summary>
    public const string Connected = "connected";

    /// <summary>ログオンしたあとで切断された (自分で切断、相手側でログオフ、回線が切れた など)。</summary>
    public const string Disconnected = "disconnected";

    /// <summary>ログオンまで行かずに失敗した (つながらない、認証に失敗 など)。</summary>
    public const string Failed = "failed";

    /// <summary>タブやウィンドウを閉じて、セッションを終えた。</summary>
    public const string Closed = "closed";

    /// <summary>パスワードを取り出せなかった、または本人確認がキャンセルされた。接続はしていない。</summary>
    public const string CredentialNotUsed = "credential_not_used";

    /// <summary>ログオンに失敗したあと、セッションの画面からパスワードを入れ直した (中身は書かない)。</summary>
    public const string PasswordReentered = "password_reentered";

    /// <summary>アプリだけ接続で、接続先のアプリを開いた (メッセージにアプリの名前。パスと引数は書かない)。</summary>
    public const string AppStarted = "app_started";

    /// <summary>アプリだけ接続で、接続先がアプリを開けなかった (メッセージにアプリの名前と理由)。</summary>
    public const string AppFailed = "app_failed";
}

/// <summary>接続ログの 1 行。パスワードは持たない。</summary>
public sealed class ConnectionLogEntry
{
    public DateTimeOffset Time { get; set; } = DateTimeOffset.Now;

    public string Event { get; set; } = "";

    /// <summary>1 回の接続 (接続を始めてから終わるまで) を表す ID。同じ接続の行を結ぶのに使う。</summary>
    public Guid? ConnectionId { get; set; }

    public Guid HostId { get; set; }

    /// <summary>表示名。接続先を伏せているときは null (書かない)。</summary>
    public string? Host { get; set; }

    /// <summary>ホスト名 (アドレス)。接続先を伏せているときは null (書かない)。</summary>
    public string? HostName { get; set; }

    /// <summary>ポート。接続先を伏せているときは null (書かない)。</summary>
    public int? Port { get; set; }

    /// <summary>ユーザー名。接続先を伏せているときは null (書かない)。</summary>
    public string? UserName { get; set; }

    /// <summary>
    /// 起動時のロック中で、接続先 (表示名・ホスト名・ポート・ユーザー名) を伏せた行なら true。
    /// どのホストかは HostId で分かる (ホスト一覧を開ける人だけが、Id から接続先を引ける)。
    /// </summary>
    public bool? TargetHidden { get; set; }

    public string Source { get; set; } = "";

    /// <summary>RDP コントロールの切断理由のコード。</summary>
    public int? Reason { get; set; }

    /// <summary>RDP コントロールの拡張理由コード (ExtendedDisconnectReason)。0 (理由なし) のときは書かない。</summary>
    public int? ExtendedReason { get; set; }

    /// <summary>ログオンの失敗の種類 (WrongCredentials、LockedOut など)。ログオンの失敗でなければ null。</summary>
    public string? LogonFailure { get; set; }

    public string? Message { get; set; }

    /// <summary>ログオンしてから切断するまでの秒数。</summary>
    public long? DurationSeconds { get; set; }

    public string? AppVersion { get; set; }

    public static ConnectionLogEntry For(string evt, HostEntry host, Guid? connectionId = null) => new()
    {
        Event = evt,
        ConnectionId = connectionId,
        HostId = host.Id,
        Host = host.Title,
        HostName = host.HostName,
        Port = host.Port,
        UserName = host.UserName,
        Source = host.Source.ToString(),
    };
}

/// <summary>
/// 接続ログ。いつ、どこに接続し、いつ切断したかを JSON Lines で追記する。
/// 置き場所とファイル名は設定で変えられる。既定は %APPDATA%\howdy-rdp\logs\connections-YYYY-MM.jsonl (月ごとに 1 ファイル)。
/// ファイル名の日時は接続を始めた時刻なので、1 回の接続の行は必ず同じファイルに入る。
/// 書式に時・分・秒が入っていれば接続ごとのファイル、入っていなければ同じファイルに追記していく。
/// 書けなくても接続は止めない。
/// </summary>
public sealed class ConnectionLog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // 日本語をそのまま書く
    };

    private readonly object _gate = new();
    private readonly Dictionary<Guid, DateTimeOffset> _starts = [];
    private LogSettings _settings;
    private bool _hideTarget;

    public ConnectionLog(AppPaths paths, LogSettings? settings = null, string? appVersion = null)
    {
        DefaultDirectory = paths.LogsDirectory;
        _settings = (settings ?? new LogSettings()).Clone().Normalize();
        AppVersion = appVersion;
    }

    /// <summary>既定の保存先 (%APPDATA%\howdy-rdp\logs)。</summary>
    public string DefaultDirectory { get; }

    public string? AppVersion { get; }

    public LogSettings Settings
    {
        get
        {
            lock (_gate)
            {
                return _settings.Clone();
            }
        }
    }

    /// <summary>今の保存先。</summary>
    public string Directory => DirectoryFor(Settings, DefaultDirectory);

    /// <summary>設定の保存先を、実際のフォルダーにする (空なら既定、環境変数を展開)。</summary>
    public static string DirectoryFor(LogSettings settings, string defaultDirectory)
    {
        var dir = settings.Directory.Trim();
        return dir.Length == 0 ? defaultDirectory : Environment.ExpandEnvironmentVariables(dir);
    }

    /// <summary>
    /// 接続先を伏せるか。起動時のロック中は true にする (ホスト一覧を暗号化しても、ログから接続先が分かってしまわないように)。
    /// true の間は、表示名・ホスト名・ポート・ユーザー名を書かず、メッセージの中からも消す。ファイル名の &amp;h &amp;n はホストの Id の先頭 8 文字、&amp;u &amp;p は "-" になる。
    /// </summary>
    public bool HideTarget
    {
        get
        {
            lock (_gate)
            {
                return _hideTarget;
            }
        }

        set
        {
            lock (_gate)
            {
                _hideTarget = value;
            }
        }
    }

    /// <summary>設定を変える。次に書く行から新しい設定になる。</summary>
    public void Configure(LogSettings settings)
    {
        lock (_gate)
        {
            _settings = settings.Clone().Normalize();
        }
    }

    /// <summary>この行を書くファイル。</summary>
    public string FileFor(ConnectionLogEntry entry)
    {
        lock (_gate)
        {
            return FileForLocked(entry, _settings);
        }
    }

    private string FileForLocked(ConnectionLogEntry entry, LogSettings settings)
    {
        var start = entry.Time;
        if (entry.ConnectionId is { } id)
        {
            if (_starts.TryGetValue(id, out var known))
            {
                start = known;
            }
            else
            {
                _starts[id] = start;
            }
        }

        var name = entry.TargetHidden == true
            ? LogFileName.Expand(settings.FileNameFormat, start, HostEntry.ShortIdOf(entry.HostId), HostEntry.ShortIdOf(entry.HostId), "-", null)
            : LogFileName.Expand(settings.FileNameFormat, start, entry.HostName ?? "", entry.Host ?? "", entry.UserName ?? "", entry.Port);
        return Path.Combine(DirectoryFor(settings, DefaultDirectory), name);
    }

    public void Write(ConnectionLogEntry entry)
    {
        entry.AppVersion ??= AppVersion;
        try
        {
            lock (_gate)
            {
                if (!_settings.Enabled)
                {
                    return;
                }

                if (_hideTarget)
                {
                    Hide(entry);
                }

                var line = JsonSerializer.Serialize(entry, JsonOptions) + Environment.NewLine;

                var path = FileForLocked(entry, _settings);
                if (entry.Event == ConnectionEvents.Closed && entry.ConnectionId is { } id)
                {
                    _starts.Remove(id);
                }

                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.AppendAllText(path, line);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // ログが書けなくても、接続は続ける
        }
    }

    /// <summary>接続先 (表示名・ホスト名・ポート・ユーザー名) を消す。メッセージに含まれていれば、そこも伏せる。</summary>
    public static void Hide(ConnectionLogEntry entry)
    {
        var secrets = new List<string>();
        foreach (var value in new[] { entry.Host, entry.HostName, entry.UserName })
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                secrets.Add(value);
            }
        }

        // "DOMAIN\user" や "user@domain" の部分も消す
        if (entry.UserName is { Length: > 0 } user)
        {
            secrets.AddRange(user.Split('\\', '@').Where(p => p.Length >= 2));
        }

        if (entry.Message is { Length: > 0 } message)
        {
            foreach (var secret in secrets.Distinct().OrderByDescending(x => x.Length))
            {
                message = message.Replace(secret, "(伏せています)", StringComparison.OrdinalIgnoreCase);
            }

            entry.Message = message;
        }

        entry.Host = null;
        entry.HostName = null;
        entry.Port = null;
        entry.UserName = null;
        entry.TargetHidden = true;
    }

    /// <summary>ログのファイルを読む (テストと、あとで一覧を出すとき用)。</summary>
    public static IReadOnlyList<ConnectionLogEntry> Read(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        return File.ReadAllLines(path)
            .Where(l => l.Length > 0)
            .Select(l => JsonSerializer.Deserialize<ConnectionLogEntry>(l, JsonOptions)!)
            .ToList();
    }
}
