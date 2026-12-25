using System.Text.Json.Serialization;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.Core.Transfer;

/// <summary>バックアップの種類。</summary>
public enum BackupKind
{
    /// <summary>これがあれば元に戻せるもの (グループ・ホスト・パスワード・設定)。</summary>
    All,

    /// <summary>ホスト一覧だけ (グループ・ホスト・パスワード)。</summary>
    Hosts,

    /// <summary>設定だけ (settings.json の中身。秘密は入れない)。</summary>
    Settings,
}

/// <summary>
/// バックアップに入れる設定。settings.json のうち、ほかの PC へ持っていっても意味があるものだけ。
/// パスワード・マスターパスワード・鍵などの秘密は入れない (設定にはもともと持っていない)。
/// ホスト一覧のウィンドウの位置と大きさは、その PC の画面の話なので入れない。
/// </summary>
public sealed class BackupSettings
{
    /// <summary>Hello の確認を省略する分数。</summary>
    public int HelloSkipMinutes { get; set; }

    /// <summary>RDP の接続設定の既定値。</summary>
    public RdpOptions DefaultRdp { get; set; } = new();

    /// <summary>パスワードの保管先の既定。項目のない古いバックアップなら null (今のまま)。</summary>
    public CredentialSourceKind? DefaultSource { get; set; }

    /// <summary>接続ログの設定 (取るか・保存先・ファイル名の書式)。</summary>
    public LogSettings Log { get; set; } = new();

    /// <summary>ロックの画面で Windows Hello を優先するか。</summary>
    public bool PreferHelloAtUnlock { get; set; }

    /// <summary>コマンド入力欄を出すショートカット。空なら使わない。項目のない古いバックアップなら null (今のまま)。</summary>
    public string? CommandHotKey { get; set; }

    /// <summary>1.1.0-dev.127 のバックアップのショートカット (<see cref="AppSettings.CommandKey"/> と同じ扱い)。もう書かない。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CommandKey { get; set; }

    /// <summary>ホスト一覧の、すりガラスにするところ。項目のない古いバックアップなら null (今のまま)。</summary>
    [JsonConverter(typeof(GlassModeConverter))]
    public GlassMode? MainGlass { get; set; }

    /// <summary>
    /// バックアップを取ったときの起動時のロックの種類 (知らせるためだけ。戻さない)。
    /// ロックはマスターパスワードやその PC の Hello の鍵がないとかけられないので、戻したあとに設定からかけ直す。
    /// </summary>
    public HostListLockKind StartupLock { get; set; }

    public static BackupSettings From(AppSettings settings, HostListLockKind startupLock) => new()
    {
        HelloSkipMinutes = settings.HelloSkipMinutes,
        DefaultRdp = settings.DefaultRdp.Clone(),
        DefaultSource = settings.DefaultSource,
        Log = settings.Log.Clone(),
        PreferHelloAtUnlock = settings.PreferHelloAtUnlock,
        CommandHotKey = settings.CommandKeyInUse,
        MainGlass = settings.MainGlass,
        StartupLock = startupLock,
    };

    /// <summary>
    /// 戻すときに知らせること (戻す前の確認の画面に出す)。
    /// </summary>
    /// <param name="currentLock">今の起動時のロック。</param>
    /// <param name="folderExists">フォルダーがこの PC にあるか (テストで差し替える)。</param>
    public IReadOnlyList<string> Notes(HostListLockKind currentLock, Func<string, bool> folderExists)
    {
        var notes = new List<string>();
        if (LogFolderMissing(folderExists) is { } missing)
        {
            notes.Add($"ログの保存先「{missing}」はこの PC にないので、ログの保存先は今のままにします。");
        }

        if (StartupLock != HostListLockKind.None && StartupLock != currentLock)
        {
            notes.Add($"起動時のロック ({LockName(StartupLock)}) は戻しません。必要なら、設定の「起動時のロック…」でかけ直してください (マスターパスワードやこの PC の Hello が要るため)。");
        }

        return notes;
    }

    /// <summary>設定を戻す。ログの保存先がこの PC にないときは、保存先だけ今のままにする。ウィンドウの位置は今のまま。</summary>
    public void ApplyTo(AppSettings target, Func<string, bool> folderExists)
    {
        var log = (Log ?? new LogSettings()).Clone().Normalize();
        if (LogFolderMissing(folderExists) is not null)
        {
            log.Directory = target.Log.Directory;
        }

        target.HelloSkipMinutes = HelloSkipMinutes;
        target.DefaultRdp = (DefaultRdp ?? new RdpOptions()).Clone();
        target.DefaultSource = DefaultSource ?? target.DefaultSource;
        target.Log = log;
        target.PreferHelloAtUnlock = PreferHelloAtUnlock;
        target.CommandKeyInUse = CommandHotKey ?? HotKey.ChosenInFirstBuild(CommandKey) ?? target.CommandKeyInUse;
        target.MainGlass = MainGlass ?? target.MainGlass;
        target.Normalize();
    }

    /// <summary>ログの保存先 (空なら既定のフォルダー) がこの PC にないとき、その場所。あれば null。</summary>
    private string? LogFolderMissing(Func<string, bool> folderExists)
    {
        var dir = (Log?.Directory ?? "").Trim();
        if (dir.Length == 0)
        {
            return null;
        }

        var expanded = Environment.ExpandEnvironmentVariables(dir);
        return folderExists(expanded) ? null : dir;
    }

    private static string LockName(HostListLockKind kind) => kind switch
    {
        HostListLockKind.WindowsHello => "Windows Hello",
        HostListLockKind.MasterPassword => "マスターパスワード",
        HostListLockKind.HelloOrMasterPassword => "Hello でもマスターパスワードでも",
        _ => "なし",
    };
}
