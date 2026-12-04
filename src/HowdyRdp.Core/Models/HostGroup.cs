namespace HowdyRdp.Core.Models;

/// <summary>ホスト一覧のグループ (フォルダー)。入れ子にはしない。</summary>
public sealed class HostGroup
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "";

    /// <summary>グループの色 ("#RRGGBB")。null なら色なし。中のホストに個別の色があれば、そちらが優先。</summary>
    public string? Color { get; set; }

    /// <summary>ホスト一覧で閉じているか。</summary>
    public bool Collapsed { get; set; }

    public HostGroup Clone() => (HostGroup)MemberwiseClone();
}
