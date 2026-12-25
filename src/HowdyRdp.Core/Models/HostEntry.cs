using System.Text.Json.Serialization;

namespace HowdyRdp.Core.Models;

/// <summary>パスワードをどこから取り出すか。ホストごとに選ぶ。</summary>
public enum CredentialSourceKind
{
    /// <summary>ツール内蔵の保管庫 (Windows Hello の鍵で暗号化)。</summary>
    BuiltIn = 0,

    /// <summary>KeePassXC (ブラウザー統合のプロトコルで rdp://ホスト名 のエントリを探す)。</summary>
    KeePassXc = 1,
}

/// <summary>
/// 接続先 1 件。ここにはパスワードを持たない (hosts.json にそのまま書かれるため)。
/// </summary>
public sealed class HostEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string DisplayName { get; set; } = "";

    public string HostName { get; set; } = "";

    public int Port { get; set; } = 3389;

    /// <summary>"DOMAIN\user" または "user" または "user@domain"。</summary>
    public string UserName { get; set; } = "";

    /// <summary>
    /// ファイルに書く保管先。<see cref="OwnSource"/> で読み書きする。親の設定を使うときは BuiltIn
    /// (1.1.0 までの版は、この項目が必ずあるものとして読むので、空にはしない)。
    /// </summary>
    public CredentialSourceKind Source { get; set; } = CredentialSourceKind.BuiltIn;

    /// <summary>保管先をこのホストだけで決めているか。1.1.0 までのファイルには項目がなく、null になる (親の設定を使う。全体の既定は内蔵なので、動きは変わらない)。</summary>
    public bool? HasOwnSource { get; set; }

    /// <summary>このホストだけの保管先。null なら親 (入っているグループ) の設定を使う。グループにもなければ全体の既定。</summary>
    [JsonIgnore]
    public CredentialSourceKind? OwnSource
    {
        get => HasOwnSource == true || Source != CredentialSourceKind.BuiltIn ? Source : null;
        set
        {
            HasOwnSource = value is not null;
            Source = value ?? CredentialSourceKind.BuiltIn;
        }
    }

    /// <summary>KeePassXC で複数のエントリが当たったときに選んだもの (KeePassXC のエントリの ID)。選んでいなければ null。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? KeePassXcEntry { get; set; }

    public DateTimeOffset? LastConnected { get; set; }

    /// <summary>入っているグループ。null ならグループなし。</summary>
    public Guid? GroupId { get; set; }

    /// <summary>このホストの色 ("#RRGGBB")。null なら、色つきタグの 1 個目の色、それもなければグループの色を使う。</summary>
    public string? Color { get; set; }

    /// <summary>タグ (本番・開発・AD・監視 など)。色はタグの名前ごとにホスト一覧で決める (<see cref="TagColor"/>)。</summary>
    public List<string> Tags { get; set; } = [];

    /// <summary>メモ (複数行)。ホスト一覧ではツールチップで見られる。空なら "" 。</summary>
    public string Notes { get; set; } = "";

    /// <summary>メモの最大の文字数。</summary>
    public const int MaxNotesLength = 2000;

    /// <summary>このホストだけの接続設定。null なら親 (入っているグループ) の設定を使う。グループにもなければ設定画面の既定値。</summary>
    public RdpOptions? Rdp { get; set; }

    /// <summary>アプリだけ接続 (RemoteApp) で開くアプリ。並びはホストの詳細のボタンの順。</summary>
    public List<RemoteAppEntry> Apps { get; set; } = [];

    /// <summary>お気に入り。接続中のウィンドウのツリーでは、いちばん上にもまとめて出す。</summary>
    public bool Favorite { get; set; }

    /// <summary>KeePassXC のエントリに入れる URL。</summary>
    [JsonIgnore]
    public string KeePassXcUrl => KeePassXcUrlOf(HostName);

    /// <summary>そのホスト名のホストで、KeePassXC のエントリに入れる URL。IPv6 は [ ] で囲む。</summary>
    public static string KeePassXcUrlOf(string hostName)
    {
        var name = hostName.Trim();
        return name.Contains(':') && !name.StartsWith('[') ? $"rdp://[{name}]" : $"rdp://{name}";
    }

    /// <summary>Id の短い表記 (先頭 8 文字)。ホストの編集画面と、接続先を伏せたログのファイル名で同じものを使う。</summary>
    public static string ShortIdOf(Guid id) => id.ToString("N")[..8];

    public string Title => string.IsNullOrWhiteSpace(DisplayName) ? HostName : DisplayName;

    /// <summary>"DOMAIN\user" を (domain, user) に分ける。UPN 形式はそのまま user に入れる。</summary>
    public (string? Domain, string User) SplitUserName() => SplitUserName(UserName);

    public static (string? Domain, string User) SplitUserName(string userName)
    {
        var name = userName.Trim();
        var i = name.IndexOf('\\');
        if (i > 0 && i < name.Length - 1)
        {
            return (name[..i], name[(i + 1)..]);
        }

        return (null, name);
    }

    public HostEntry Clone()
    {
        var copy = (HostEntry)MemberwiseClone();
        copy.Rdp = Rdp?.Clone();
        copy.Tags = [.. Tags ?? []];
        copy.Apps = [.. (Apps ?? []).Where(a => a is not null).Select(a => a.Clone())];
        return copy;
    }
}
