namespace HowdyRdp.Core.Models;

/// <summary>接続ログの設定。</summary>
public sealed class LogSettings
{
    public const string DefaultFileNameFormat = "connections-%Y-%m.jsonl";

    /// <summary>接続ログを自動で取るか。既定は取る。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>保存先のフォルダー。空なら %APPDATA%\howdy-rdp\logs。%USERPROFILE% などの環境変数も使える。</summary>
    public string Directory { get; set; } = "";

    /// <summary>ファイル名の書式。記号は <see cref="Storage.LogFileName.Tokens"/>。</summary>
    public string FileNameFormat { get; set; } = DefaultFileNameFormat;

    public LogSettings Clone() => (LogSettings)MemberwiseClone();

    public LogSettings Normalize()
    {
        Directory = (Directory ?? "").Trim();
        FileNameFormat = (FileNameFormat ?? "").Trim();
        if (FileNameFormat.Length == 0 || FileNameFormat.Length > 200)
        {
            FileNameFormat = DefaultFileNameFormat;
        }

        return this;
    }
}
