using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.Commands;

public enum CommandKind
{
    /// <summary>接続する。つながっていれば、そのタブに切り替える。</summary>
    Connect,

    /// <summary>切断してタブを閉じる。</summary>
    Disconnect,

    /// <summary>接続先でサインアウトする (必ず確かめてから)。</summary>
    SignOut,

    /// <summary>タブを別のウィンドウに出す。</summary>
    PopOut,

    /// <summary>別のウィンドウに出したタブを、メインのウィンドウに戻す。</summary>
    PopIn,

    /// <summary>そのタブに切り替える (セッション一覧で選んだとき)。</summary>
    Switch,
}

/// <summary>コマンドの相手。同じホストでも、デスクトップの接続とアプリだけ接続は別のタブ。</summary>
public readonly record struct CommandTarget(Guid HostId, bool AppOnly);

/// <summary>実行すること。相手は 1 つ以上。</summary>
/// <param name="Kind">すること。</param>
/// <param name="Targets">相手。</param>
/// <param name="Admin">管理用セッションで接続する (/admin)。接続のときだけ。</param>
public sealed record CommandAction(CommandKind Kind, IReadOnlyList<CommandTarget> Targets, bool Admin = false);

/// <summary>登録してあるホスト。</summary>
/// <param name="Host">ホスト。</param>
/// <param name="Group">入っているグループの名前。なければ null。</param>
public sealed record CommandHost(HostEntry Host, string? Group);

/// <summary>開いているタブ。</summary>
/// <param name="Host">つないだときのホスト。一覧から消したホストのタブも、これで名前を出せる。</param>
/// <param name="Active">接続中 (接続を始めてから切断するまで)。false なら、切断したまま開いている。</param>
/// <param name="SignedIn">接続先にサインインまで終わっている。</param>
/// <param name="Detached">メインではないウィンドウにある。</param>
/// <param name="CanPopOut">別のウィンドウに出せる (同じウィンドウに、ほかのタブもある)。</param>
/// <param name="Since">サインインした時刻。</param>
/// <param name="Admin">管理用セッションでつないだタブ。</param>
public sealed record CommandSession(CommandTarget Target, HostEntry Host, bool Active, bool SignedIn, bool Detached, bool CanPopOut, DateTimeOffset? Since = null, bool Admin = false);

/// <summary>コマンド入力欄が見る、今の状態。</summary>
/// <param name="Hosts">すべてのホスト (出す順)。</param>
/// <param name="Sessions">開いているすべてのタブ。</param>
/// <param name="HelloSkipMinutes">Windows Hello の確認を省く分数 (0 なら毎回)。</param>
public sealed record CommandContext(IReadOnlyList<CommandHost> Hosts, IReadOnlyList<CommandSession> Sessions, int HelloSkipMinutes);

/// <summary>候補の 1 行。</summary>
public sealed record CommandRow
{
    /// <summary>左の文字 (コマンドかホストの名前)。</summary>
    public required string Text { get; init; }

    /// <summary>名前の後ろに薄く出すユーザー名。出さないなら null。</summary>
    public string? User { get; init; }

    /// <summary>右の説明。</summary>
    public string Note { get; init; } = "";

    /// <summary>この行を選んでいるときに下に出す文。</summary>
    public string Footer { get; init; } = "";

    /// <summary>ホストの行ならそのホスト (色の四角を出す)。</summary>
    public HostEntry? Host { get; init; }

    /// <summary>行の相手。ホストの行だけ。</summary>
    public CommandTarget? Target { get; init; }

    /// <summary>まとめて選んでいるとき、対象に入っているか。まとめて選んでいなければ null。</summary>
    public bool? Checked { get; init; }

    /// <summary>Tab で補ったあとの文字。</summary>
    public string Fill { get; init; } = "";

    /// <summary>Enter で実行すること。null なら、Enter でも <see cref="Fill"/> を入れるだけ。</summary>
    public CommandAction? Action { get; init; }

    /// <summary>選べない行 (灰色)。わけは <see cref="Footer"/>。</summary>
    public bool Disabled { get; init; }

    /// <summary>同じ行か (状態が変わって作り直した前と後で、選んでいた行を探すため)。</summary>
    public bool IsSameRow(CommandRow other) =>
        Text == other.Text && Target == other.Target && Action?.Kind == other.Action?.Kind && Disabled == other.Disabled;
}

/// <summary>打ってある文字に対して、入力欄に出すもの。</summary>
/// <param name="Rows">候補。</param>
/// <param name="Footer">下に出す文 (行ごとの文がないとき)。</param>
public sealed record CommandView(IReadOnlyList<CommandRow> Rows, string Footer)
{
    /// <summary>まとめて選んでいる (Enter は選んでいる行ではなく、印の付いた全部に効く)。</summary>
    public bool Multi { get; init; }

    /// <summary>まとめて選んでいるときに Enter で実行すること。まだ決まらないなら null。</summary>
    public CommandAction? Action { get; init; }

    /// <summary>まとめて選んでいるときに Tab で補ったあとの文字。補うものがなければ null。</summary>
    public string? Fill { get; init; }

    /// <summary>名前の中で当たっているところ (太く出す)。</summary>
    public string Hit { get; init; } = "";
}
