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

    /// <summary>Hello の確認をキャンセルした。</summary>
    HelloCancelled,

    /// <summary>パスワードを取り出せなかった。</summary>
    Failed,
}

/// <summary>接続の準備の結果。</summary>
public sealed class ConnectPreparation
{
    internal ConnectPreparation(ConnectPreparationStatus status, HostEntry host, string? password = null, string? message = null, VaultSaveResult? save = null)
    {
        Status = status;
        Host = host;
        Password = password;
        Message = message;
        Save = save;
    }

    public ConnectPreparationStatus Status { get; }

    /// <summary>接続するホスト。編集したあとなら新しい設定のもの。</summary>
    public HostEntry Host { get; }

    /// <summary><see cref="ConnectPreparationStatus.Ready"/> のときだけ入る。</summary>
    public string? Password { get; private set; }

    /// <summary><see cref="ConnectPreparationStatus.Failed"/> のときのエラーの文。</summary>
    public string? Message { get; }

    /// <summary>入力したパスワードを内蔵に保存しようとしたときの結果。保存しなかったなら null。</summary>
    public VaultSaveResult? Save { get; }

    public bool IsReady => Status == ConnectPreparationStatus.Ready;

    /// <summary>下の帯に出す文。出さないなら null (既定の表示に戻す)。</summary>
    public string? StatusText => Status switch
    {
        ConnectPreparationStatus.HelloCancelled => "本人確認がキャンセルされました。パスワードは取り出していません。",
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

    public ConnectFlow(HostRepository hosts, CredentialSourceRegistry sources, BuiltInVault vault, ConnectionLog log, Func<DateTimeOffset>? now = null)
    {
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
        var result = await _sources.Get(host.Source).GetPasswordAsync(host).ConfigureAwait(true);

        switch (result.Status)
        {
            case CredentialStatus.Ok when result.Password is not null:
                return new ConnectPreparation(ConnectPreparationStatus.Ready, host, result.Password);

            case CredentialStatus.NotFound when host.Source == CredentialSourceKind.BuiltIn:
                var answer = prompts.AskPassword(host);
                if (answer is null)
                {
                    LogCredentialNotUsed(host, "パスワードの入力をキャンセルしました。");
                    return new ConnectPreparation(ConnectPreparationStatus.InputCancelled, host);
                }

                // 保存に失敗しても (Hello のキャンセルなど)、入力されたパスワードで接続は続ける
                var save = answer.SaveToVault
                    ? await VaultSave.SaveAsync(_vault, host.Id, answer.Password, prompts.ConfirmFirstKey).ConfigureAwait(true)
                    : null;
                return new ConnectPreparation(ConnectPreparationStatus.Ready, host, answer.Password, save: save);

            case CredentialStatus.Cancelled:
                LogCredentialNotUsed(host, "本人確認がキャンセルされました。");
                return new ConnectPreparation(ConnectPreparationStatus.HelloCancelled, host);

            default:
                var message = result.Message ?? "パスワードを取り出せませんでした。";
                LogCredentialNotUsed(host, message);
                return new ConnectPreparation(ConnectPreparationStatus.Failed, host, message: message);
        }
    }

    /// <summary>接続を始めたら呼ぶ。最終接続の日時を一覧に残す。</summary>
    public void MarkConnecting(HostEntry host)
    {
        host.LastConnected = _now();
        _hosts.Upsert(host);
    }

    private void LogCredentialNotUsed(HostEntry host, string message)
    {
        var entry = ConnectionLogEntry.For(ConnectionEvents.CredentialNotUsed, host);
        entry.Message = message;
        _log.Write(entry);
    }
}
