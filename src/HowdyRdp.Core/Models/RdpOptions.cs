namespace HowdyRdp.Core.Models;

/// <summary>リモートの音をどこで鳴らすか (mstsc の「リモート オーディオ」)。値は RDP コントロールの AudioRedirectionMode と同じ。</summary>
public enum RdpAudioMode
{
    /// <summary>このコンピューターで再生する。</summary>
    ThisComputer = 0,

    /// <summary>リモート コンピューターで再生する。</summary>
    RemoteComputer = 1,

    /// <summary>再生しない。</summary>
    DoNotPlay = 2,
}

/// <summary>Windows キーの組み合わせ (Alt+Tab など) をどちらに送るか。値は RDP コントロールの KeyboardHookMode と同じ。</summary>
public enum RdpKeyboardMode
{
    /// <summary>このコンピューター。</summary>
    ThisComputer = 0,

    /// <summary>リモート コンピューター (RDP の画面を選んでいるとき)。</summary>
    RemoteComputer = 1,

    /// <summary>全画面表示のときだけ (mstsc の既定)。howdy-rdp は全画面にしないので、実質このコンピューター。</summary>
    FullScreenOnly = 2,
}

/// <summary>接続速度 (mstsc の「エクスペリエンス」)。値は RDP コントロールの NetworkConnectionType と同じ。</summary>
public enum RdpConnectionType
{
    Modem = 1,
    LowSpeedBroadband = 2,
    Satellite = 3,
    HighSpeedBroadband = 4,
    Wan = 5,
    Lan = 6,
    AutoDetect = 7,
}

/// <summary>
/// RDP の接続設定。mstsc の「画面」「ローカル リソース」「エクスペリエンス」に当たるもの。
/// 設定画面で全体の既定値を決め、ホストごとに上書きできる。
/// </summary>
public sealed class RdpOptions
{
    /// <summary>選べる解像度。</summary>
    public static readonly IReadOnlyList<(int Width, int Height)> Resolutions =
    [
        (1280, 720),
        (1280, 800),
        (1366, 768),
        (1440, 900),
        (1600, 900),
        (1680, 1050),
        (1920, 1080),
        (1920, 1200),
        (2560, 1440),
        (3840, 2160),
    ];

    /// <summary>選べる色の深度 (ビット)。</summary>
    public static readonly IReadOnlyList<int> ColorDepths = [15, 16, 24, 32];

    // 画面
    public int DesktopWidth { get; set; } = 1920;

    public int DesktopHeight { get; set; } = 1080;

    public int ColorDepth { get; set; } = 32;

    // ローカル リソース
    public RdpAudioMode AudioMode { get; set; } = RdpAudioMode.ThisComputer;

    /// <summary>このコンピューターのマイクをリモートで使う。</summary>
    public bool AudioCapture { get; set; }

    public RdpKeyboardMode KeyboardMode { get; set; } = RdpKeyboardMode.FullScreenOnly;

    public bool RedirectClipboard { get; set; } = true;

    public bool RedirectPrinters { get; set; } = true;

    /// <summary>このコンピューターのドライブをすべてリモートから見えるようにする。</summary>
    public bool RedirectDrives { get; set; }

    public bool RedirectSmartCards { get; set; } = true;

    // エクスペリエンス
    public RdpConnectionType ConnectionType { get; set; } = RdpConnectionType.AutoDetect;

    public bool BitmapCache { get; set; } = true;

    /// <summary>接続が切れたら自動で再接続する。</summary>
    public bool AutoReconnect { get; set; } = true;

    public RdpOptions Clone() => (RdpOptions)MemberwiseClone();

    /// <summary>ファイルから読んだ値がおかしいときは既定値に戻す。</summary>
    public RdpOptions Normalize()
    {
        if (!Resolutions.Contains((DesktopWidth, DesktopHeight)))
        {
            (DesktopWidth, DesktopHeight) = (1920, 1080);
        }

        if (!ColorDepths.Contains(ColorDepth))
        {
            ColorDepth = 32;
        }

        if (!Enum.IsDefined(AudioMode))
        {
            AudioMode = RdpAudioMode.ThisComputer;
        }

        if (!Enum.IsDefined(KeyboardMode))
        {
            KeyboardMode = RdpKeyboardMode.FullScreenOnly;
        }

        if (!Enum.IsDefined(ConnectionType))
        {
            ConnectionType = RdpConnectionType.AutoDetect;
        }

        return this;
    }
}
