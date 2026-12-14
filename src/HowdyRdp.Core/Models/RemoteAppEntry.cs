namespace HowdyRdp.Core.Models;

/// <summary>
/// アプリだけ接続 (RemoteApp) で開く、接続先のアプリ 1 つ。ホストごとに持つ。
/// アプリの窓だけが、このコンピューターのデスクトップに普通の窓として出る (リモートのデスクトップは出ない)。
/// </summary>
public sealed class RemoteAppEntry
{
    /// <summary>名前の最大の文字数。</summary>
    public const int MaxNameLength = 60;

    /// <summary>パスの最大の文字数。</summary>
    public const int MaxPathLength = 260;

    /// <summary>引数の最大の文字数。</summary>
    public const int MaxArgumentsLength = 1000;

    /// <summary>1 ホストに登録できるアプリの数。</summary>
    public const int MaxPerHost = 30;

    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>ボタンやメニューに出す名前。空ならファイル名を出す。</summary>
    public string Name { get; set; } = "";

    /// <summary>接続先での実行ファイルのパス (例: C:\Windows\System32\mmc.exe)。</summary>
    public string Path { get; set; } = "";

    /// <summary>引数 (例: eventvwr.msc)。なければ ""。</summary>
    public string Arguments { get; set; } = "";

    /// <summary>出すときの名前。</summary>
    public string Title => Name.Trim().Length > 0 ? Name.Trim() : FileNameOf(Path);

    /// <summary>パスと引数を 1 行で (一覧の 2 行目やツールチップ用)。</summary>
    public string CommandLine => Arguments.Trim().Length > 0 ? $"{Path.Trim()} {Arguments.Trim()}" : Path.Trim();

    public RemoteAppEntry Clone() => (RemoteAppEntry)MemberwiseClone();

    /// <summary>前後の空白を取り、null を "" にする。</summary>
    public RemoteAppEntry Normalize()
    {
        Name = (Name ?? "").Trim();
        Path = (Path ?? "").Trim();
        Arguments = (Arguments ?? "").Trim();
        return this;
    }

    /// <summary>
    /// 読み込んだ一覧を整える。null とパスの空のものを除き、空白を取り、同じ Id の 2 つ目からは新しい Id にし、
    /// <see cref="MaxPerHost"/> 個までにする。
    /// </summary>
    public static List<RemoteAppEntry> CleanList(IEnumerable<RemoteAppEntry?>? apps)
    {
        var result = new List<RemoteAppEntry>();
        var ids = new HashSet<Guid>();
        foreach (var app in apps ?? [])
        {
            if (app is null)
            {
                continue;
            }

            app.Normalize();
            if (app.Path.Length == 0)
            {
                continue;
            }

            if (app.Id == Guid.Empty || !ids.Add(app.Id))
            {
                app.Id = Guid.NewGuid();
                ids.Add(app.Id);
            }

            result.Add(app);
            if (result.Count == MaxPerHost)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>入力を確かめる。問題がなければ null、あれば画面に出す文。</summary>
    public static string? Validate(string? name, string? path, string? arguments)
    {
        name = (name ?? "").Trim();
        path = (path ?? "").Trim();
        arguments = (arguments ?? "").Trim();

        if (path.Length == 0)
        {
            return "接続先での実行ファイルのパスを入れてください (例: C:\\Windows\\System32\\cmd.exe)。";
        }

        if (path.Length > MaxPathLength)
        {
            return $"パスは {MaxPathLength} 文字までです。";
        }

        if (path.Contains('"'))
        {
            return "パスに「\"」は入れられません (空白があってもそのまま入れてください)。";
        }

        if (!IsAbsolute(path))
        {
            return "パスは「C:\\」のようなドライブか「\\\\」から始まる、接続先での完全なパスにしてください。";
        }

        if (name.Length > MaxNameLength)
        {
            return $"名前は {MaxNameLength} 文字までです。";
        }

        if (arguments.Length > MaxArgumentsLength)
        {
            return $"引数は {MaxArgumentsLength} 文字までです。";
        }

        if (name.Any(char.IsControl) || path.Any(char.IsControl) || arguments.Any(char.IsControl))
        {
            return "改行などの制御文字は入れられません。";
        }

        return null;
    }

    /// <summary>"C:\..." か "\\server\..." の形か。</summary>
    public static bool IsAbsolute(string path) =>
        (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\')
        || (path.Length >= 3 && path.StartsWith(@"\\", StringComparison.Ordinal) && path[2] != '\\');

    /// <summary>パスのファイル名 (Windows の区切り「\」で切る。Linux で動かしても同じ結果にする)。</summary>
    public static string FileNameOf(string? path)
    {
        var p = (path ?? "").Trim();
        var i = p.LastIndexOf('\\');
        return i >= 0 ? p[(i + 1)..] : p;
    }
}
