using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.Credentials;

/// <summary>パスワードの取り出し先。ホストの保管先ごとに 1 つ。</summary>
public interface ICredentialSource
{
    CredentialSourceKind Kind { get; }

    /// <summary>画面に出す名前。</summary>
    string DisplayName { get; }

    /// <summary>
    /// このホストのパスワードを取り出す。本人確認 (Windows Hello) はこの中で行う。
    /// 保存されていなければ <see cref="CredentialResult.NotFound"/>。
    /// </summary>
    Task<CredentialResult> GetPasswordAsync(HostEntry host, CancellationToken cancellationToken = default);
}

public enum CredentialStatus
{
    Ok,
    NotFound,
    Cancelled,
    Unavailable,
    Failed,
}

public sealed record CredentialResult(CredentialStatus Status, string? Password = null, string? Message = null)
{
    /// <summary>保管先にあったユーザー名。ホストのユーザー名が空のときに使う。</summary>
    public string? UserName { get; init; }

    /// <summary>ログに書く文。画面の文 (<see cref="Message"/>) にユーザー名などが入るとき、代わりに書く。</summary>
    public string? LogMessage { get; init; }

    /// <summary>このホストで次から使うと選ばれた、KeePassXC のエントリの ID。</summary>
    public string? EntryToRemember { get; init; }

    // パスワードを文字にしない
    public override string ToString() => $"{nameof(CredentialResult)} {Status}";

    public static CredentialResult Success(string password) => new(CredentialStatus.Ok, password);

    public static CredentialResult NotFound(string? message = null) => new(CredentialStatus.NotFound, Message: message);

    public static CredentialResult Cancelled(string message = "本人確認がキャンセルされました。") => new(CredentialStatus.Cancelled, Message: message);

    public static CredentialResult Unavailable(string message) => new(CredentialStatus.Unavailable, Message: message);

    public static CredentialResult Failed(string message) => new(CredentialStatus.Failed, Message: message);
}
