namespace HowdyRdp.Core.Models;

/// <summary>
/// ホストの右クリックメニューで、何をどう出すか (ツリーとホスト一覧で同じ)。画面に依存しない部分だけをここで決める。
/// 選べない項目は消さずに灰色で残す (場所が動くと押し間違えるため)。
/// </summary>
/// <param name="DesktopActive">デスクトップで接続中 (接続を始めてから切断するまで)。</param>
/// <param name="AppActive">アプリだけ接続で接続中。</param>
/// <param name="AppSignedIn">アプリだけ接続で、接続先にサインインまで終わっている。</param>
public sealed record HostMenuState(bool DesktopActive, bool AppActive, bool AppSignedIn)
{
    /// <summary>1 つ目の項目の文字。ダブルクリックと同じ動き。</summary>
    public string ConnectText =>
        DesktopActive ? "このタブに切り替え"
        : AppActive ? "デスクトップで接続"
        : "接続";

    public const string AdminText = "管理用セッションで接続";

    /// <summary>管理用セッションで接続できるか。もうデスクトップでつながっていれば、切断してから。</summary>
    public bool CanConnectAdmin => !DesktopActive;

    /// <summary>「管理用セッションで接続」の説明か、選べないわけ。</summary>
    public string AdminNote => CanConnectAdmin
        ? "共用のリモート デスクトップ サーバーに、管理のために入ります (mstsc /admin と同じ)。接続先の管理者だけが使えます。"
        : "デスクトップで接続中です。切断してから使えます。";

    public bool CanDisconnect => DesktopActive || AppActive;

    /// <summary>デスクトップとアプリだけ接続の両方がつながっているので、どちらを切断するか選ぶ。</summary>
    public bool ChooseDisconnect => DesktopActive && AppActive;

    /// <summary>
    /// サインアウトできるか。接続先で logoff.exe を開いて終わらせるので、アプリだけ接続のときだけ。
    /// デスクトップの接続には、こちらからサインアウトする手段がまだない。
    /// </summary>
    public bool CanSignOut => AppActive && AppSignedIn;

    /// <summary>サインアウトを選べないときの説明。選べるなら null。</summary>
    public string? SignOutNote =>
        CanSignOut ? null
        : AppActive ? "接続先にサインインしてから使えます。"
        : DesktopActive ? "デスクトップの接続は、接続先のスタート メニューからサインアウトしてください。"
        : "接続していません。";

    public static string FavoriteText(bool favorite) => favorite ? "お気に入りから外す" : "お気に入りに入れる";
}
