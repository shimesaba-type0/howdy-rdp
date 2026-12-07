namespace HowdyRdp.Core.Models;

public sealed class AppSettings
{
    /// <summary>Hello の確認を省略する分数として選べる値。0 は「接続のたびに確認する」。</summary>
    public static readonly IReadOnlyList<int> AllowedHelloSkipMinutes = [0, 1, 5, 15];

    /// <summary>一度 Hello を通したあと、確認を省略する分数。既定は 0 (毎回確認)。</summary>
    public int HelloSkipMinutes { get; set; }

    /// <summary>RDP の接続設定の既定値。ホストごとに上書きできる。</summary>
    public RdpOptions DefaultRdp { get; set; } = new();

    /// <summary>接続ログの設定。</summary>
    public LogSettings Log { get; set; } = new();

    /// <summary>
    /// 起動時のロックが「Hello でもマスターパスワードでも」のとき、ロック画面で Hello を自動で出すか。
    /// 既定はオフ (パスワードを打つ邪魔をしないよう、Hello はボタンを押したときだけ)。
    /// </summary>
    public bool PreferHelloAtUnlock { get; set; }

    /// <summary>ホスト一覧のウィンドウの位置と大きさ (前回閉じたとき)。</summary>
    public WindowPlacement? MainWindow { get; set; }

    public AppSettings Normalize()
    {
        DefaultRdp = (DefaultRdp ?? new RdpOptions()).Normalize();
        Log = (Log ?? new LogSettings()).Normalize();

        if (!AllowedHelloSkipMinutes.Contains(HelloSkipMinutes))
        {
            HelloSkipMinutes = 0;
        }

        return this;
    }
}

/// <summary>ウィンドウの位置と大きさ。</summary>
public sealed class WindowPlacement
{
    public int X { get; set; }

    public int Y { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    public bool Maximized { get; set; }
}
