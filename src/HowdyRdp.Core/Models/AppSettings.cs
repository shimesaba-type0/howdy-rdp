namespace HowdyRdp.Core.Models;

public sealed class AppSettings
{
    /// <summary>Hello の確認を省略する分数として選べる値。0 は「接続のたびに確認する」。</summary>
    public static readonly IReadOnlyList<int> AllowedHelloSkipMinutes = [0, 1, 5, 15];

    /// <summary>一度 Hello を通したあと、確認を省略する分数。既定は 0 (毎回確認)。</summary>
    public int HelloSkipMinutes { get; set; }

    /// <summary>RDP の接続設定の既定値。グループやホストごとに上書きできる。</summary>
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

    /// <summary>ホスト一覧の列の幅と、右の詳細の幅 (境目をドラッグして変えたもの)。0.1.44 から。</summary>
    public ListLayout MainList { get; set; } = new();

    /// <summary>接続中のウィンドウの左のツリーを開いているかと、その幅。ウィンドウごとではなく全体で 1 つ。</summary>
    public SessionTreeLayout SessionTree { get; set; } = new();

    /// <summary>コマンド入力欄を出すショートカット (<see cref="HotKey"/> の形)。空なら使わない。</summary>
    public string CommandKey { get; set; } = HotKey.DefaultText;

    public AppSettings Normalize()
    {
        // 空は「使わない」。読めないものは最初のキーに戻す
        CommandKey = CommandKey is "" ? "" : HotKey.TryParse(CommandKey, out var key) ? key.ToString() : HotKey.DefaultText;
        MainList = (MainList ?? new ListLayout()).Normalize();
        SessionTree = (SessionTree ?? new SessionTreeLayout()).Normalize();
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

/// <summary>
/// ホスト一覧の列の幅と、詳細の幅。96 DPI での値 (画面の拡大率に合わせて広げて使う)。
/// メモの列は、残りの幅をぜんぶ使う。
/// </summary>
public sealed class ListLayout
{
    public const int DefaultName = 200;
    public const int DefaultTags = 160;
    public const int DefaultAddress = 170;
    public const int DefaultDetail = 360;

    public const int MinColumn = 60;
    public const int MaxColumn = 600;
    public const int MinDetail = 260;
    public const int MaxDetail = 900;

    public int NameWidth { get; set; } = DefaultName;

    public int TagsWidth { get; set; } = DefaultTags;

    public int AddressWidth { get; set; } = DefaultAddress;

    public int DetailWidth { get; set; } = DefaultDetail;

    public ListLayout Normalize()
    {
        NameWidth = Fix(NameWidth, DefaultName, MinColumn, MaxColumn);
        TagsWidth = Fix(TagsWidth, DefaultTags, MinColumn, MaxColumn);
        AddressWidth = Fix(AddressWidth, DefaultAddress, MinColumn, MaxColumn);
        DetailWidth = Fix(DetailWidth, DefaultDetail, MinDetail, MaxDetail);
        return this;
    }

    public ListLayout Clone() => (ListLayout)MemberwiseClone();

    /// <summary>0 以下 (古い設定で項目がない) なら既定値、範囲の外なら端に寄せる。</summary>
    private static int Fix(int value, int fallback, int min, int max) =>
        value <= 0 ? fallback : Math.Clamp(value, min, max);
}

/// <summary>
/// 接続中のウィンドウの左のツリー。開いているかと、開いたときの幅 (96 DPI での値)。
/// 最初は開いた形。
/// </summary>
public sealed class SessionTreeLayout
{
    public const int DefaultWidth = 240;
    public const int MinWidth = 160;
    public const int MaxWidth = 480;

    public bool Open { get; set; } = true;

    public int Width { get; set; } = DefaultWidth;

    public SessionTreeLayout Normalize()
    {
        Width = Width <= 0 ? DefaultWidth : Math.Clamp(Width, MinWidth, MaxWidth);
        return this;
    }

    public SessionTreeLayout Clone() => (SessionTreeLayout)MemberwiseClone();
}
