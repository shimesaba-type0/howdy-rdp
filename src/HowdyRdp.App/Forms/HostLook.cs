namespace HowdyRdp.App.Forms;

/// <summary>
/// セッションのウィンドウに出す、ホストの見た目。色は "#RRGGBB" か null。
/// Color はホストに使う色 (ホストの色、なければグループの色)。GroupColor はグループの色 (帯の左に出す)。
/// </summary>
internal sealed record HostLook(string? Color, string? GroupName, string? GroupColor = null)
{
    public static readonly HostLook None = new(null, null);
}
