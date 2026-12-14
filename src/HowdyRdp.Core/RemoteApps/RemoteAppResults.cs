namespace HowdyRdp.Core.RemoteApps;

/// <summary>
/// アプリを開いた結果 (RDP コントロールの OnRemoteProgramResult の lError)。
/// 値は Microsoft の RemoteProgramResult と同じ。
/// </summary>
public static class RemoteAppResults
{
    public const int Ok = 0;
    public const int Locked = 1;
    public const int ProtocolError = 2;
    public const int NotInAllowList = 3;
    public const int NetworkPathDenied = 4;
    public const int FileNotFound = 5;
    public const int Failure = 6;
    public const int HookNotLoaded = 7;

    /// <summary>開けなかったときに画面に出す文。開けたときは null。</summary>
    public static string? Describe(int code) => code switch
    {
        Ok => null,
        Locked => "接続先の画面がロックされていて開けませんでした。",
        ProtocolError => "接続先とのやりとりでエラーが起きて開けませんでした。",
        NotInAllowList => $"接続先がアプリだけ接続を受け付けませんでした。接続先の PC に設定 ({RemoteAppTargetSetting.EnableFileName}) が入っているか確かめてください。ファイルは、ホストの編集の「接続先に入れる設定…」で保存できます。",
        NetworkPathDenied => "ネットワーク上のパスなので、接続先が開くのを止めました。",
        FileNotFound => "接続先にそのファイルが見つかりませんでした。パスを確かめてください。",
        HookNotLoaded => "接続先でアプリを開く準備ができていませんでした。少し待ってからもう一度開いてください。",
        _ => $"開けませんでした (コード {code})。",
    };

    /// <summary>接続先の設定が入っていないときのコードか (画面に「接続先の設定」への案内を出す)。</summary>
    public static bool NeedsTargetSetting(int code) => code == NotInAllowList;
}
