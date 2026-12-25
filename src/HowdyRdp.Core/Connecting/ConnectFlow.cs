using HowdyRdp.Core.Credentials;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Connecting;

/// <summary>接続の準備で、画面に聞くこと。Core は画面を持たないので、画面側がこれを実装する。</summary>
public interface IConnectPrompts
{
    /// <summary>パスワードが保存されていないときに聞く。キャンセルなら null。</summary>
    PasswordAnswer? AskPassword(HostEntry host);

    /// <summary>はじめて内蔵に保存する前の説明。続けるなら true。</summary>
    bool ConfirmFirstKey();
}

/// <summary>入力されたパスワードと、内蔵に保存するかどうか。</summary>
public sealed record PasswordAnswer(string Password, bool SaveToVault);

public enum ConnectPreparationStatus
{
    /// <summary>パスワードがそろったので、接続してよい。</summary>
    Ready,

    /// <summary>パスワードの入力をキャンセルした。</summary>
    InputCancelled,

    /// <summary>Hello の確認か、KeePassXC の画面をキャンセルした。</summary>
    HelloCancelled,

    /// <summary>パスワードを取り出せなかった。</summary>
    Failed,
}

/// <summary>接続の準備の結果。</summary>
public sealed class ConnectPreparation
{
    internal ConnectPreparation(ConnectPreparationStatus status, HostEntry host, string? password = null, string? message = null, VaultSaveResult? save = null, HostEntry? sessionHost = null)
    {
        Status = status;
        Host = host;
        SessionHost = sessionHost ?? host;
        Password = password;
        Message = message;
        Save = save;
    }

    public ConnectPreparationStatus Status { get; }

    /// <summary>接続するホスト。編集したあとなら新しい設定のもの。</summary>
    public HostEntry Host { get; }

    /// <summary>
    /// セッションに渡すホスト (写し)。実際に使った保管先が入っている (ログに書く)。一覧には書き戻さない。
    /// </summary>
    public HostEntry SessionHost { get; }

    /// <summary>
    /// ホストのユーザー名が空のとき、ログオンに使う KeePassXC のエントリのユーザー名。なければ null。
    /// ログや一覧に入らないように、ホストには入れない。
    /// </summary>
    public string? LogonUserName { get; init; }

    /// <summary><see cref="ConnectPreparationStatus.Ready"/> のときだけ入る。</summary>
    public string? Password { get; private set; }

    /// <summary><see cref="ConnectPreparationStatus.Failed"/> のときのエラーの文。キャンセルのときは、KeePassXC の画面でやめたときの文。</summary>
    public string? Message { get; }

    /// <summary>入力したパスワードを内蔵に保存しようとしたときの結果。保存しなかったなら null。</summary>
    public VaultSaveResult? Save { get; }

    public bool IsReady => Status == ConnectPreparationStatus.Ready;

    /// <summary>下の帯に出す文。出さないなら null (既定の表示に戻す)。</summary>
    public string? StatusText => Status switch
    {
        ConnectPreparationStatus.HelloCancelled => Message ?? "本人確認がキャンセルされました。パスワードは取り出していません。",
        _ => null,
    };

    /// <summary>接続に渡したあと、手元の参照を消す。</summary>
    public void ForgetPassword() => Password = null;
}

/// <summary>
/// 接続の流れ (画面に依存しない部分)。
/// パスワードを取り出す (内蔵なら Windows Hello の確認は保管庫の中で出る) → 保存がなければ聞く (保存を選べば Hello で保存) →
/// 接続できなかった理由をログに書く → 接続を始めたら最終接続の日時を残す。
/// RDP のコントロールと、同じホストのタブへの切り替えは画面側に残す。
/// </summary>
public sealed class ConnectFlow
{
    private readonly HostRepository _hosts;
    private readonly CredentialSourceRegistry _sources;
    private readonly BuiltInVault _vault;
    private readonly ConnectionLog _log;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<CredentialSourceKind> _defaultSource;

    /// <param name="defaultSource">パスワードの保管先の既定 (設定で変わるので、そのつど聞く)。</param>
    public ConnectFlow(
        HostRepository hosts,
        CredentialSourceRegistry sources,
        BuiltInVault vault,
        ConnectionLog log,
        Func<DateTimeOffset>? now = null,
        Func<CredentialSourceKind>? defaultSource = null)
    {
        _defaultSource = defaultSource ?? (() => CredentialSourceKind.BuiltIn);
        _hosts = hosts;
        _sources = sources;
        _vault = vault;
        _log = log;
        _now = now ?? (() => DateTimeOffset.Now);
    }

    /// <summary>一覧に入っている最新のホスト。編集したあとなら、新しいホスト名や設定で接続する。</summary>
    public HostEntry Current(HostEntry host) => _hosts.Find(host.Id) ?? host;

    /// <summary>パスワードを用意する。そろわなければ理由をログに書く (パスワードは書かない)。</summary>
    public async Task<ConnectPreparation> PrepareAsync(HostEntry host, IConnectPrompts prompts)
    {
        host = Current(host);
        var source = _hosts.SourceOf(host, _defaultSource()).Kind;
        var used = host.Clone();
        used.OwnSource = source;
        var result = await _sources.Get(source).GetPasswordAsync(used).ConfigureAwait(true);

        switch (result.Status)
        {
            case CredentialStatus.Ok when result.Password is not null:
                if (result.EntryToRemember is { } entry)
                {
                    // 待っている間に編集していたら、編集したほうに書く。接続を始めたとき (MarkConnecting) に一緒に保存される
                    host = Current(host);
                    host.KeePassXcEntry = entry;
                }

                return new ConnectPreparation(ConnectPreparationStatus.Ready, host, result.Password, sessionHost: used)
                {
                    LogonUserName = string.IsNullOrWhiteSpace(used.UserName) && result.UserName is { Length: > 0 } user ? user : null,
                };

            case CredentialStatus.NotFound when source == CredentialSourceKind.BuiltIn:
                var answer = prompts.AskPassword(host);
                if (answer is null)
                {
                    LogCredentialNotUsed(used, "パスワードの入力をキャンセルしました。");
                    return new ConnectPreparation(ConnectPreparationStatus.InputCancelled, host);
                }

                // 保存に失敗しても (Hello のキャンセルなど)、入力されたパスワードで接続は続ける
                var save = answer.SaveToVault
                    ? await VaultSave.SaveAsync(_vault, host.Id, answer.Password, prompts.ConfirmFirstKey).ConfigureAwait(true)
                    : null;
                return new ConnectPreparation(ConnectPreparationStatus.Ready, host, answer.Password, save: save, sessionHost: used);

            case CredentialStatus.Cancelled:
                LogCredentialNotUsed(used, result.LogMessage ?? result.Message ?? "本人確認がキャンセルされました。");
                return new ConnectPreparation(ConnectPreparationStatus.HelloCancelled, host, message: source == CredentialSourceKind.KeePassXc ? result.Message : null);

            default:
                var message = result.Message ?? "パスワードを取り出せませんでした。";
                LogCredentialNotUsed(used, result.LogMessage ?? message);
                return new ConnectPreparation(ConnectPreparationStatus.Failed, host, message: message);
        }
    }

    /// <summary>接続を始めたら呼ぶ。最終接続の日時を一覧に残す。</summary>
    public void MarkConnecting(HostEntry host)
    {
        // KeePassXC の画面を待つ間に編集していたら、編集を消さない。一覧から消していたら、戻さない
        if (_hosts.Find(host.Id) is not { } current)
        {
            return;
        }

        current.LastConnected = _now();
        _hosts.Upsert(current);
    }

    private void LogCredentialNotUsed(HostEntry host, string message)
    {
        var entry = ConnectionLogEntry.For(ConnectionEvents.CredentialNotUsed, host);
        entry.Message = message;
        _log.Write(entry);
    }
}
