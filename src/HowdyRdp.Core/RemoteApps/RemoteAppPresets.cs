using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.RemoteApps;

/// <summary>
/// アプリを足すときに選べる、Windows に最初から入っているアプリ。
/// パスは Windows が C: に入っている前提。違うときは、足したあとでパスを直す。
/// エクスプローラーは入れない (アプリだけ接続で開くと、タスク バーごとデスクトップが出てしまうため)。
/// </summary>
public static class RemoteAppPresets
{
    public static IReadOnlyList<RemoteAppEntry> All { get; } =
    [
        New("コマンド プロンプト", @"C:\Windows\System32\cmd.exe"),
        New("PowerShell", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe"),
        New("イベント ビューアー", @"C:\Windows\System32\mmc.exe", "eventvwr.msc"),
        New("サービス", @"C:\Windows\System32\mmc.exe", "services.msc"),
        New("コンピューターの管理", @"C:\Windows\System32\mmc.exe", "compmgmt.msc"),
        New("タスク マネージャー", @"C:\Windows\System32\Taskmgr.exe"),
        New("文字コード表 (動くかの確認用)", @"C:\Windows\System32\charmap.exe"),
    ];

    /// <summary>
    /// サインアウト (アプリだけ接続の画面の「サインアウト」で使う)。接続先で logoff.exe を開くと、そのセッションが終わる。
    /// 一覧には出さない。
    /// </summary>
    public static RemoteAppEntry SignOut => New("サインアウト", @"C:\Windows\System32\logoff.exe");

    /// <summary>サインアウトのためのものか (開いたアプリの一覧に出さない)。</summary>
    public static bool IsSignOut(RemoteAppEntry app) =>
        string.Equals(app.Path, SignOut.Path, StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(app.Arguments);

    /// <summary>
    /// 開いたままのアプリを戻す (アプリを選ばずにつなぐときに使う)。
    /// アプリだけ接続は、接続先で何か 1 つ開くまで、開いたままのアプリの窓を手元に出さない。
    /// rundll32.exe を引数なしで開くと、窓を出さずにすぐ終わるので、これを開いて窓を戻させる。一覧には出さない。
    /// </summary>
    public static RemoteAppEntry Resume => New("開いたままのアプリを戻す", @"C:\Windows\System32\rundll32.exe");

    /// <summary>開いたままのアプリを戻すためのものか (開いたアプリの一覧やログに出さない)。</summary>
    public static bool IsResume(RemoteAppEntry app) =>
        string.Equals(app.Path, Resume.Path, StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(app.Arguments);

    /// <summary>選んだものの写し (Id は新しくする)。</summary>
    public static RemoteAppEntry Copy(RemoteAppEntry preset)
    {
        var copy = preset.Clone();
        copy.Id = Guid.NewGuid();
        return copy;
    }

    private static RemoteAppEntry New(string name, string path, string arguments = "") =>
        new() { Name = name, Path = path, Arguments = arguments };
}
