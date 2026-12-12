using System.Security.Cryptography;
using System.Text.Json;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Transfer;

/// <summary>エクスポートで選んだこと (画面で選ぶ)。</summary>
public sealed record ExportChoices(BackupKind Kind, ExportProtection Protection, bool IncludePasswords, string? Passphrase)
{
    /// <summary>ホストを入れるか (「設定だけ」でなければ入れる)。</summary>
    public bool WithHosts => Kind != BackupKind.Settings;

    /// <summary>
    /// パスワードの中身をパスフレーズで暗号化したファイルに入れるか。
    /// 入れるときは、取り出すために Hello の確認が出る。どの PC でも取り出せるので、画面で先に確かめる。
    /// </summary>
    public bool PutsPlainPasswords => WithHosts && IncludePasswords && Protection == ExportProtection.Passphrase;
}

/// <summary>エクスポートの結果。</summary>
public enum BackupStatus
{
    Done,

    /// <summary>Hello の確認がキャンセルされた。</summary>
    HelloCancelled,

    Failed,
}

/// <summary>エクスポートの結果と、画面に出す文。</summary>
public sealed record ExportOutcome(BackupStatus Status, string? What = null, string? Error = null)
{
    /// <summary>下の帯に出す文。</summary>
    public string? StatusText => Status switch
    {
        BackupStatus.Done => $"{What}をエクスポートしました。",
        BackupStatus.HelloCancelled => "本人確認がキャンセルされたので、エクスポートしていません。",
        _ => null,
    };

    /// <summary>エラーとして出す文。</summary>
    public string? ErrorText => Status == BackupStatus.Failed ? $"エクスポートできませんでした。\n{Error}" : null;
}

/// <summary>ファイルを開いた結果。</summary>
public enum BackupOpenStatus
{
    Opened,

    /// <summary>パスフレーズの入力をやめた。</summary>
    Cancelled,

    /// <summary>Hello の確認がキャンセルされた。</summary>
    HelloCancelled,

    /// <summary>パスフレーズが違うか、この PC の鍵では開けない。</summary>
    CannotDecrypt,

    /// <summary>ファイルを読めない (壊れている、形式が違う など)。</summary>
    Unreadable,
}

/// <summary>ファイルを開いた結果と、画面に出す文。</summary>
public sealed record BackupOpenOutcome(BackupOpenStatus Status, HostExportDocument? Document = null, string? Error = null)
{
    public string? StatusText => Status == BackupOpenStatus.HelloCancelled ? "本人確認がキャンセルされたので、インポートしていません。" : null;

    public string? ErrorText => Status switch
    {
        BackupOpenStatus.CannotDecrypt => "ファイルを開けませんでした。パスフレーズが違うか、この PC の鍵では開けないファイルです (Hello で暗号化したものは、暗号化した PC でしか開けません)。",
        BackupOpenStatus.Unreadable => $"ファイルを読めませんでした。\n{Error}",
        _ => null,
    };
}

/// <summary>インポートで選んだこと (画面で選ぶ)。</summary>
public sealed record ImportChoices(bool RestoreHosts, ImportConflictMode Mode, bool RestoreSettings, bool RestorePasswords);

/// <summary>
/// バックアップのエクスポートとインポートの流れ。ファイルを選ぶ画面や確認のダイアログは呼ぶ側が出す。
/// パスワードの中身を扱ったら、終わったところで消す。
/// </summary>
public sealed class BackupFlow
{
    private readonly HostRepository _hosts;
    private readonly BuiltInVault _vault;
    private readonly SettingsRepository _settings;
    private readonly ConnectionLog _log;
    private readonly string? _appVersion;
    private readonly Func<string, bool> _folderExists;

    public BackupFlow(HostRepository hosts, BuiltInVault vault, SettingsRepository settings, ConnectionLog log, string? appVersion, Func<string, bool>? folderExists = null)
    {
        _hosts = hosts;
        _vault = vault;
        _settings = settings;
        _log = log;
        _appVersion = appVersion;
        _folderExists = folderExists ?? Directory.Exists;
    }

    /// <summary>内蔵に保存しているパスワードのうち、エクスポートできる件数 (Hello は出ない)。</summary>
    public int SavedPasswordCount => SavedPasswords()?.Items.Count ?? 0;

    /// <summary>選んだ内容でファイルに書き出す。</summary>
    public async Task<ExportOutcome> ExportAsync(string path, ExportChoices choices)
    {
        var doc = HostImporter.CreateBackup(
            choices.Kind,
            _hosts,
            choices.WithHosts && choices.IncludePasswords && !choices.PutsPlainPasswords ? SavedPasswords() : null,
            BackupSettings.From(_settings.Current, _hosts.Lock),
            _appVersion);
        try
        {
            if (choices.PutsPlainPasswords)
            {
                var plain = await _vault.ExportPlainAsync(HostIds()).ConfigureAwait(true);
                doc.PasswordsForPassphrase = plain.ToDictionary(p => p.Key.ToString("D"), p => p.Value);
                plain.Clear();
            }

            var passphrase = choices.Passphrase;
            await Task.Run(() => HostExportFile.WriteAsync(path, doc, choices.Protection, passphrase, _vault.KeyProvider)).ConfigureAwait(true);
            var passwordCount = doc.PasswordsForPassphrase?.Count ?? doc.Passwords?.Items.Count ?? 0;
            var what = !choices.WithHosts
                ? "設定"
                : (choices.IncludePasswords ? $"ホスト {doc.Hosts.Count} 件とパスワード {passwordCount} 件" : $"ホスト {doc.Hosts.Count} 件")
                  + (doc.HasSettings ? "と設定" : "");
            return new ExportOutcome(BackupStatus.Done, what);
        }
        catch (VaultKeyException ex) when (ex.Error == VaultKeyError.Cancelled)
        {
            return new ExportOutcome(BackupStatus.HelloCancelled);
        }
        catch (Exception ex) when (ex is VaultKeyException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return new ExportOutcome(BackupStatus.Failed, Error: ex.Message);
        }
        finally
        {
            doc.PasswordsForPassphrase?.Clear();
        }
    }

    /// <summary>
    /// ファイルを開く。パスフレーズで暗号化したものは、パスフレーズを聞いて開く (null ならやめる)。
    /// Hello で暗号化したものは、この PC の鍵で開く。
    /// </summary>
    public async Task<BackupOpenOutcome> OpenAsync(string path, Func<string?> askPassphrase)
    {
        try
        {
            var content = HostExportFile.Read(path);
            if (content.Document is not null)
            {
                return new BackupOpenOutcome(BackupOpenStatus.Opened, content.Document);
            }

            if (content.Encrypted is { Protection: ExportProtection.Passphrase } env)
            {
                var pass = askPassphrase();
                if (pass is null)
                {
                    return new BackupOpenOutcome(BackupOpenStatus.Cancelled);
                }

                var doc = await Task.Run(() => HostExportFile.DecryptWithPassphrase(env, pass)).ConfigureAwait(true);
                return new BackupOpenOutcome(BackupOpenStatus.Opened, doc);
            }

            var helloDoc = await HostExportFile.DecryptWithHelloAsync(content.Encrypted!, _vault.KeyProvider).ConfigureAwait(true);
            return new BackupOpenOutcome(BackupOpenStatus.Opened, helloDoc);
        }
        catch (VaultKeyException ex) when (ex.Error == VaultKeyError.Cancelled)
        {
            return new BackupOpenOutcome(BackupOpenStatus.HelloCancelled);
        }
        catch (CryptographicException)
        {
            return new BackupOpenOutcome(BackupOpenStatus.CannotDecrypt);
        }
        catch (Exception ex) when (ex is VaultKeyException or IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return new BackupOpenOutcome(BackupOpenStatus.Unreadable, Error: ex.Message);
        }
    }

    /// <summary>インポートの画面に出す、ホストとパスワードの件数。</summary>
    public ImportPreview Preview(HostExportDocument doc) => HostImporter.Preview(_hosts, doc);

    /// <summary>設定を戻したときに気をつけること (起動時のロックの違い、ログの保存先がない など)。</summary>
    public IReadOnlyList<string> SettingsNotes(HostExportDocument doc) =>
        doc.HasSettings ? doc.Settings!.Notes(_hosts.Lock, _folderExists) : [];

    /// <summary>インポートをやめた。パスワードの中身を消す。</summary>
    public static void Discard(HostExportDocument doc) => doc.PasswordsForPassphrase?.Clear();

    /// <summary>選んだ分を戻す。パスワードを戻すときは Hello の確認が出る。</summary>
    /// <returns>結果をまとめた文 (改行で区切る)。</returns>
    public async Task<string> ApplyAsync(HostExportDocument doc, ImportChoices choices)
    {
        try
        {
            var lines = new List<string>();
            var result = new ImportResult();
            if (choices.RestoreHosts)
            {
                result = HostImporter.Apply(_hosts, doc, choices.Mode);
                lines.Add($"ホストを {result.Added} 件追加、{result.Replaced} 件上書き、{result.Skipped} 件そのままにしました。");
                if (result.GroupsAdded > 0)
                {
                    lines.Add($"グループを {result.GroupsAdded} 件追加しました。");
                }
            }

            if (choices.RestoreSettings && doc.HasSettings)
            {
                var notes = SettingsNotes(doc);
                var settings = _settings.Current;
                doc.Settings!.ApplyTo(settings, _folderExists);
                _settings.Save(settings);
                _log.Configure(_settings.Current.Log);

                // 設定の画面で変えたときと同じく、Hello を省略する時間もすぐに合わせる
                _vault.SkipDuration = TimeSpan.FromMinutes(_settings.Current.HelloSkipMinutes);
                _vault.ClearCache();
                lines.Add("設定を戻しました。");
                lines.AddRange(notes);
            }

            var message = string.Join("\n", lines);
            if (choices.RestorePasswords && (doc.Passwords is not null || doc.PasswordsForPassphrase is not null) && result.PasswordMap.Count > 0)
            {
                try
                {
                    int count;
                    if (doc.PasswordsForPassphrase is not null)
                    {
                        var plain = HostImporter.MapPlainPasswords(doc, result);
                        try
                        {
                            count = await _vault.ImportPlainAsync(plain).ConfigureAwait(true);
                        }
                        finally
                        {
                            plain.Clear();
                        }
                    }
                    else
                    {
                        count = await _vault.ImportEncryptedAsync(doc.Passwords!, result.PasswordMap).ConfigureAwait(true);
                    }
                    message += $"\nパスワードを {count} 件戻しました。";
                }
                catch (VaultKeyException ex) when (ex.Error == VaultKeyError.Cancelled)
                {
                    message += "\n本人確認がキャンセルされたので、パスワードは戻していません。接続するときに入れ直してください。";
                }
                catch (VaultKeyException ex)
                {
                    message += $"\nパスワードは戻せませんでした。接続するときに入れ直してください。\n({ex.Message})";
                }
            }

            return message;
        }
        finally
        {
            Discard(doc);
        }
    }

    private IEnumerable<Guid> HostIds() => _hosts.All.Select(h => h.Id);

    private VaultDocument? SavedPasswords() => _vault.ExportEncrypted(HostIds());
}
