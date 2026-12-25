using HowdyRdp.Core.Credentials;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Connecting;

/// <summary>
/// ホストの追加・編集・削除と、そのときのパスワードの保存。画面 (ダイアログ) は呼ぶ側が出す。
/// パスワードの保存と変更は、Hello の省略時間の中でも毎回 Hello で確認する (<see cref="VaultSave"/>)。
/// </summary>
public sealed class HostEditor
{
    /// <summary>ログオンに失敗したセッションの画面からパスワードを入れ直して、保存したときのログの文。</summary>
    public const string ReenteredSavedMessage = "ホストの設定からパスワードを入れ直し、内蔵に保存しました。";

    /// <summary>同じく、入れ直したが保存しなかったときのログの文。</summary>
    public const string ReenteredNotSavedMessage = "ホストの設定からパスワードを入れ直しましたが、保存していません。";

    private readonly HostRepository _hosts;
    private readonly BuiltInVault _vault;
    private readonly ConnectionLog _log;
    private readonly Func<CredentialSourceKind> _defaultSource;

    /// <param name="defaultSource">パスワードの保管先の既定 (設定で変わるので、そのつど聞く)。</param>
    public HostEditor(HostRepository hosts, BuiltInVault vault, ConnectionLog log, Func<CredentialSourceKind>? defaultSource = null)
    {
        _defaultSource = defaultSource ?? (() => CredentialSourceKind.BuiltIn);
        _hosts = hosts;
        _vault = vault;
        _log = log;
    }

    /// <summary>今のホストの設定 (編集画面を開く前に読み直す)。</summary>
    public HostEntry Current(HostEntry host) => _hosts.Find(host.Id) ?? host;

    /// <summary>内蔵にパスワードを保存しているか。</summary>
    public bool HasPassword(Guid hostId) => _vault.HasPassword(hostId);

    /// <summary>新しいホストを入れる。パスワードが入っていれば、内蔵に保存する。</summary>
    /// <returns>保存を試したときの結果。保存するものがなければ null。</returns>
    public async Task<VaultSaveResult?> AddAsync(HostEntry host, string password, Func<bool> confirmFirstKey)
    {
        _hosts.Upsert(host);
        return await SavePasswordAsync(host, password, confirmFirstKey).ConfigureAwait(true);
    }

    /// <summary>
    /// 編集したホストを書き込む。このホストの保管先を KeePassXC にしたら、内蔵の分は消す
    /// (全体やグループの設定で KeePassXC になっただけなら、戻せるように残す)。
    /// 新しいパスワードが入っていれば、内蔵に保存する (接続は始めない)。
    /// ログオンに失敗したセッションの画面から開いたときは、入れ直したことをログに書く (パスワードの中身は書かない)。
    /// </summary>
    /// <returns>保存を試したときの結果。保存するものがなければ null。</returns>
    public async Task<VaultSaveResult?> ApplyEditAsync(HostEntry edited, string newPassword, bool fromFailedSession, Func<bool> confirmFirstKey)
    {
        _hosts.Upsert(edited);
        if (edited.Source != CredentialSourceKind.BuiltIn && _vault.HasPassword(edited.Id))
        {
            _vault.Remove(edited.Id);
        }

        var save = await SavePasswordAsync(edited, newPassword, confirmFirstKey).ConfigureAwait(true);
        if (save is not null && fromFailedSession)
        {
            var entry = ConnectionLogEntry.For(ConnectionEvents.PasswordReentered, edited);
            entry.Message = save.Saved ? ReenteredSavedMessage : ReenteredNotSavedMessage;
            _log.Write(entry);
        }

        return save;
    }

    /// <summary>ホストを消す。内蔵に保存したパスワードも消す。</summary>
    public void Delete(Guid hostId)
    {
        _hosts.Remove(hostId);
        _vault.Remove(hostId);
    }

    /// <summary>
    /// 使う保管先が内蔵で、パスワードが入っているときだけ保存する。
    /// 保管先が内蔵でないときは、パスワードの欄は隠れているので、入っていても使わない。
    /// </summary>
    private Task<VaultSaveResult?> SavePasswordAsync(HostEntry host, string password, Func<bool> confirmFirstKey)
    {
        if (password.Length == 0 || _hosts.SourceOf(host, _defaultSource()).Kind != CredentialSourceKind.BuiltIn)
        {
            return Task.FromResult<VaultSaveResult?>(null);
        }

        return SaveAsync();

        async Task<VaultSaveResult?> SaveAsync() =>
            await VaultSave.SaveAsync(_vault, host.Id, password, confirmFirstKey).ConfigureAwait(true);
    }
}
