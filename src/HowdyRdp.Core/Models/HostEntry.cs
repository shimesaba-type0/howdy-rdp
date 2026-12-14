namespace HowdyRdp.Core.Models;

/// <summary>パスワードをどこから取り出すか。ホストごとに選ぶ。</summary>
public enum CredentialSourceKind
{
    /// <summary>ツール内蔵の保管庫 (Windows Hello の鍵で暗号化)。</summary>
    BuiltIn = 0,

    /// <summary>KeePassXC (ブラウザ統合のプロトコルで rdp://ホスト名 のエントリを探す)。</summary>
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

    public CredentialSourceKind Source { get; set; } = CredentialSourceKind.BuiltIn;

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

    /// <summary>このホストだけの接続設定。null なら設定画面の既定値を使う。</summary>
    public RdpOptions? Rdp { get; set; }

    /// <summary>アプリだけ接続 (RemoteApp) で開くアプリ。並びはホストの詳細のボタンの順。</summary>
    public List<RemoteAppEntry> Apps { get; set; } = [];

    /// <summary>KeePassXC で照合するときの URL。</summary>
    public string KeePassXcUrl => $"rdp://{HostName}";

    /// <summary>Id の短い表記 (先頭 8 文字)。ホストの編集画面と、接続先を伏せたログのファイル名で同じものを使う。</summary>
    public static string ShortIdOf(Guid id) => id.ToString("N")[..8];

    public string Title => string.IsNullOrWhiteSpace(DisplayName) ? HostName : DisplayName;

    /// <summary>"DOMAIN\user" を (domain, user) に分ける。UPN 形式はそのまま user に入れる。</summary>
    public (string? Domain, string User) SplitUserName()
    {
        var name = UserName.Trim();
        var i = name.IndexOf('\\');
        if (i > 0 && i < name.Length - 1)
        {
            return (name[..i], name[(i + 1)..]);
        }

        return (null, name);
    }

    /// <summary>実際に使う接続設定 (このホストの設定、なければ既定値)。</summary>
    public RdpOptions EffectiveRdp(RdpOptions defaults) => (Rdp ?? defaults).Clone().Normalize();

    public HostEntry Clone()
    {
        var copy = (HostEntry)MemberwiseClone();
        copy.Rdp = Rdp?.Clone();
        copy.Tags = [.. Tags ?? []];
        copy.Apps = [.. (Apps ?? []).Where(a => a is not null).Select(a => a.Clone())];
        return copy;
    }
}
