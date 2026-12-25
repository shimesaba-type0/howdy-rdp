namespace HowdyRdp.Core.Models;

/// <summary>
/// ホスト一覧のグループ (フォルダー)。2 段まで入れ子にできる (親のグループの下に子のグループ)。
/// 子の下にはグループを作れない。
/// </summary>
public sealed class HostGroup
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "";

    /// <summary>グループの色 ("#RRGGBB")。null なら色なし (子なら親の色を使う)。中のホストに個別の色があれば、そちらが優先。</summary>
    public string? Color { get; set; }

    /// <summary>親のグループ。null ならいちばん上の段。</summary>
    public Guid? ParentId { get; set; }

    /// <summary>ホスト一覧で閉じているか。親を閉じると、子もまとめて隠れる。</summary>
    public bool Collapsed { get; set; }

    /// <summary>
    /// このグループだけの接続設定。null なら親の設定を使う (親もなければ設定画面の既定値)。
    /// 中のグループとホストのうち、自分の設定を持たないものはこの設定を使う。
    /// </summary>
    public RdpOptions? Rdp { get; set; }

    /// <summary>
    /// このグループのパスワードの保管先。null なら親の設定を使う (親もなければ全体の既定)。
    /// 中のグループとホストのうち、自分で決めていないものはこれを使う。
    /// </summary>
    public CredentialSourceKind? Source { get; set; }

    public HostGroup Clone()
    {
        var copy = (HostGroup)MemberwiseClone();
        copy.Rdp = Rdp?.Clone();
        return copy;
    }
}
