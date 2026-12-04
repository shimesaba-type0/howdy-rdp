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
}

/// <summary>接続ログの 1 行。パスワードは持たない。</summary>
public sealed class ConnectionLogEntry
{
    public DateTimeOffset Time { get; set; } = DateTimeOffset.Now;

    public string Event { get; set; } = "";

    /// <summary>1 回の接続 (接続を始めてから終わるまで) を表す ID。同じ接続の行を結ぶのに使う。</summary>
    public Guid? ConnectionId { get; set; }

    public Guid HostId { get; set; }

    public string Host { get; set; } = "";

    public string HostName { get; set; } = "";

    public int Port { get; set; }

    public string UserName { get; set; } = "";

    public string Source { get; set; } = "";

    /// <summary>RDP コントロールの切断理由のコード。</summary>
    public int? Reason { get; set; }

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

        var name = LogFileName.Expand(settings.FileNameFormat, start, entry.HostName, entry.Host, entry.UserName, entry.Port);
        return Path.Combine(DirectoryFor(settings, DefaultDirectory), name);
    }

    public void Write(ConnectionLogEntry entry)
    {
        entry.AppVersion ??= AppVersion;
        var line = JsonSerializer.Serialize(entry, JsonOptions) + Environment.NewLine;
        try
        {
            lock (_gate)
            {
                if (!_settings.Enabled)
                {
                    return;
                }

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
