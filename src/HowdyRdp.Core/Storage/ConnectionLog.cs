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
/// 置き場所は %APPDATA%\howdy-rdp\logs\connections-YYYY-MM.jsonl (月ごとに 1 ファイル)。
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

    public ConnectionLog(AppPaths paths, string? appVersion = null)
    {
        Directory = paths.LogsDirectory;
        AppVersion = appVersion;
    }

    public string Directory { get; }

    public string? AppVersion { get; }

    public string FileFor(DateTimeOffset time) => Path.Combine(Directory, $"connections-{time:yyyy-MM}.jsonl");

    public void Write(ConnectionLogEntry entry)
    {
        entry.AppVersion ??= AppVersion;
        var line = JsonSerializer.Serialize(entry, JsonOptions) + Environment.NewLine;
        try
        {
            lock (_gate)
            {
                System.IO.Directory.CreateDirectory(Directory);
                File.AppendAllText(FileFor(entry.Time), line);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // ログが書けなくても、接続は続ける
        }
    }

    /// <summary>指定した月のログを読む (テストと、あとで一覧を出すとき用)。</summary>
    public IReadOnlyList<ConnectionLogEntry> Read(DateTimeOffset month)
    {
        var path = FileFor(month);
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
