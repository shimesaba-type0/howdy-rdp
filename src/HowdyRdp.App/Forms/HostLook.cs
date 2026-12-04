namespace HowdyRdp.App.Forms;

/// <summary>セッションのウィンドウに出す、ホストの見た目。Color は "#RRGGBB" か null。</summary>
internal sealed record HostLook(string? Color, string? GroupName)
{
    public static readonly HostLook None = new(null, null);
}
