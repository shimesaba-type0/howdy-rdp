using System.Security.Cryptography;
using System.Text;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.Core.Vault;

/// <summary>
/// 内蔵保管庫。パスワードを取り出すときと保存するときに、鍵の提供元 (Windows Hello) に署名を求める。
/// 省略時間が設定されていれば、その間だけ導出した鍵をメモリに置く。
/// </summary>
public sealed class BuiltInVault
{
    private readonly string _path;
    private readonly IVaultKeyProvider _keyProvider;
    private readonly Func<DateTimeOffset> _now;
    private readonly object _gate = new();

    private byte[]? _cachedKey;
    private DateTimeOffset _cachedUntil;

    public BuiltInVault(AppPaths paths, IVaultKeyProvider keyProvider, Func<DateTimeOffset>? now = null)
    {
        _path = paths.VaultFile;
        _keyProvider = keyProvider;
        _now = now ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Hello を省略する時間。0 なら毎回確認する。</summary>
    public TimeSpan SkipDuration { get; set; } = TimeSpan.Zero;

    public bool IsInitialized => Load() is { Salt.Length: > 0 };

    public int Count => Load()?.Items.Count ?? 0;

    public bool HasPassword(Guid hostId) => Load()?.Items.ContainsKey(Key(hostId)) == true;

    public Task<VaultKeyStatus> GetKeyStatusAsync() => _keyProvider.GetStatusAsync();

    /// <summary>このホストのパスワードを取り出す。保存されていなければ null。</summary>
    public async Task<string?> GetPasswordAsync(Guid hostId)
    {
        var doc = Load();
        if (doc is null || !doc.Items.TryGetValue(Key(hostId), out var item))
        {
            return null;
        }

        var key = await GetKeyAsync(doc).ConfigureAwait(true);
        byte[]? plain = null;
        try
        {
            plain = VaultCrypto.Decrypt(key, item, VaultCrypto.ItemAad(hostId));
            return Encoding.UTF8.GetString(plain);
        }
        catch (CryptographicException ex)
        {
            throw new VaultKeyException(VaultKeyError.Other, "このホストのパスワードを復号できませんでした。保存し直してください。", ex);
        }
        finally
        {
            if (plain is not null)
            {
                CryptographicOperations.ZeroMemory(plain);
            }

            ReleaseKey(key);
        }
    }

    /// <summary>パスワードを暗号化して保存する。初回は鍵の作成と保管庫の初期化も行う。省略時間の中でも、毎回 Hello で確認する。</summary>
    public async Task SetPasswordAsync(Guid hostId, string password)
    {
        var doc = Load();
        byte[] key;
        if (doc is null || doc.Salt.Length == 0)
        {
            (doc, key) = await InitializeAsync().ConfigureAwait(true);
        }
        else
        {
            key = await GetKeyAsync(doc, alwaysAsk: true).ConfigureAwait(true);
        }

        var plain = Encoding.UTF8.GetBytes(password);
        try
        {
            doc.Items[Key(hostId)] = VaultCrypto.Encrypt(key, plain, VaultCrypto.ItemAad(hostId));
            JsonFile.Write(_path, doc);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            ReleaseKey(key);
        }
    }

    /// <summary>このホストのパスワードを消す。Hello は不要。</summary>
    public void Remove(Guid hostId)
    {
        var doc = Load();
        if (doc is not null && doc.Items.Remove(Key(hostId)))
        {
            JsonFile.Write(_path, doc);
        }
    }

    /// <summary>鍵の提供元 (Windows Hello)。エクスポートを Hello で暗号化するときにも使う。</summary>
    public IVaultKeyProvider KeyProvider => _keyProvider;

    /// <summary>
    /// 指定したホストの暗号化済みデータを、暗号化したまま取り出す (エクスポート用)。Hello は不要。
    /// 1 件もなければ null。復号にはこの PC の Hello の鍵が要る。
    /// </summary>
    public VaultDocument? ExportEncrypted(IEnumerable<Guid> hostIds)
    {
        var doc = Load();
        if (doc is null || doc.Salt.Length == 0)
        {
            return null;
        }

        var items = new Dictionary<string, VaultItem>();
        foreach (var id in hostIds)
        {
            if (doc.Items.TryGetValue(Key(id), out var item))
            {
                items[Key(id)] = item;
            }
        }

        return items.Count == 0 ? null : new VaultDocument { Version = doc.Version, Salt = doc.Salt, Check = doc.Check, Items = items };
    }

    /// <summary>
    /// 指定したホストのパスワードを、まとめて復号して取り出す (パスフレーズで暗号化するエクスポート用)。
    /// Hello の確認は 1 回。保存されていないホストは入らない。
    /// </summary>
    public async Task<Dictionary<Guid, string>> ExportPlainAsync(IEnumerable<Guid> hostIds)
    {
        var result = new Dictionary<Guid, string>();
        var doc = Load();
        var ids = hostIds.Where(id => doc?.Items.ContainsKey(Key(id)) == true).ToList();
        if (doc is null || ids.Count == 0)
        {
            return result;
        }

        var key = await GetKeyAsync(doc, alwaysAsk: true).ConfigureAwait(true);
        try
        {
            foreach (var id in ids)
            {
                byte[]? plain = null;
                try
                {
                    plain = VaultCrypto.Decrypt(key, doc.Items[Key(id)], VaultCrypto.ItemAad(id));
                    result[id] = Encoding.UTF8.GetString(plain);
                }
                catch (CryptographicException ex)
                {
                    throw new VaultKeyException(VaultKeyError.Other, "パスワードを復号できないホストがあります。保存し直してください。", ex);
                }
                finally
                {
                    if (plain is not null)
                    {
                        CryptographicOperations.ZeroMemory(plain);
                    }
                }
            }

            return result;
        }
        finally
        {
            ReleaseKey(key);
        }
    }

    /// <summary>
    /// パスワードをまとめて暗号化して保存する (パスフレーズのエクスポートからのインポート用)。
    /// Hello の確認は 1 回 (保管庫がまだなければ、鍵を作る分も)。
    /// </summary>
    public async Task<int> ImportPlainAsync(IReadOnlyDictionary<Guid, string> passwords)
    {
        if (passwords.Count == 0)
        {
            return 0;
        }

        var doc = Load();
        byte[] key;
        if (doc is null || doc.Salt.Length == 0)
        {
            (doc, key) = await InitializeAsync().ConfigureAwait(true);
        }
        else
        {
            key = await GetKeyAsync(doc, alwaysAsk: true).ConfigureAwait(true);
        }

        try
        {
            foreach (var (id, password) in passwords)
            {
                var plain = Encoding.UTF8.GetBytes(password);
                try
                {
                    doc.Items[Key(id)] = VaultCrypto.Encrypt(key, plain, VaultCrypto.ItemAad(id));
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(plain);
                }
            }

            JsonFile.Write(_path, doc);
            return passwords.Count;
        }
        finally
        {
            ReleaseKey(key);
        }
    }

    /// <summary>
    /// エクスポートした暗号化済みデータを取り込む。map は (エクスポートしたときの Id, 取り込んだ先の Id)。
    /// エクスポートした保管庫の鍵をこの PC の Hello で作れたときだけ戻せる (同じ PC で、鍵を作り直していないとき)。
    /// 戻せないときは <see cref="VaultKeyException"/> (KeyMismatch / KeyMissing / Unsupported)。
    /// </summary>
    /// <returns>取り込んだ件数。</returns>
    public async Task<int> ImportEncryptedAsync(VaultDocument exported, IReadOnlyList<(Guid From, Guid To)> map)
    {
        var pairs = map.Where(m => exported.Items.ContainsKey(Key(m.From))).ToList();
        if (pairs.Count == 0)
        {
            return 0;
        }

        var status = await _keyProvider.GetStatusAsync().ConfigureAwait(true);
        if (status != VaultKeyStatus.Ready)
        {
            throw new VaultKeyException(
                status == VaultKeyStatus.Unsupported ? VaultKeyError.Unsupported : VaultKeyError.KeyMissing,
                "この PC には、パスワードをエクスポートしたときの鍵がありません。");
        }

        var local = Load();
        var sameVault = local is not null && local.Salt.Length > 0 && local.Salt.AsSpan().SequenceEqual(exported.Salt);

        // エクスポートした保管庫の鍵 (同じ保管庫なら、いつもの鍵と同じ)
        var exportKey = sameVault ? await GetKeyAsync(local!, alwaysAsk: true).ConfigureAwait(true) : await DeriveVerifiedAsync(exported).ConfigureAwait(true);
        byte[]? localKey = null;
        try
        {
            if (local is null || local.Salt.Length == 0)
            {
                // この PC の保管庫がまだない: エクスポートした保管庫をそのまま使う (同じ鍵)
                local = new VaultDocument { Salt = exported.Salt, Check = exported.Check };
                localKey = (byte[])exportKey.Clone();
            }
            else
            {
                localKey = sameVault ? (byte[])exportKey.Clone() : await GetKeyAsync(local, alwaysAsk: true).ConfigureAwait(true);
            }

            foreach (var (from, to) in pairs)
            {
                byte[]? plain = null;
                try
                {
                    plain = VaultCrypto.Decrypt(exportKey, exported.Items[Key(from)], VaultCrypto.ItemAad(from));
                    local.Items[Key(to)] = VaultCrypto.Encrypt(localKey, plain, VaultCrypto.ItemAad(to));
                }
                catch (CryptographicException ex)
                {
                    throw new VaultKeyException(VaultKeyError.Other, "エクスポートしたパスワードのデータが壊れています。", ex);
                }
                finally
                {
                    if (plain is not null)
                    {
                        CryptographicOperations.ZeroMemory(plain);
                    }
                }
            }

            JsonFile.Write(_path, local);
            return pairs.Count;
        }
        finally
        {
            ReleaseKey(exportKey);
            if (localKey is not null)
            {
                ReleaseKey(localKey);
            }
        }
    }

    /// <summary>別の保管庫 (エクスポートしたもの) の鍵を、この PC の Hello で作って確かめる。</summary>
    private async Task<byte[]> DeriveVerifiedAsync(VaultDocument doc)
    {
        var signature = await _keyProvider.SignAsync(VaultCrypto.BuildChallenge(doc.Salt)).ConfigureAwait(true);
        var key = VaultCrypto.DeriveKey(signature, doc.Salt);
        CryptographicOperations.ZeroMemory(signature);
        if (!VaultCrypto.VerifyCheck(key, doc.Check))
        {
            CryptographicOperations.ZeroMemory(key);
            throw new VaultKeyException(
                VaultKeyError.KeyMismatch,
                "エクスポートしたパスワードは、この PC の今の鍵では開けません (別の PC か、鍵を作り直した後)。");
        }

        return key;
    }

    /// <summary>
    /// 鍵を作り直す。保存済みのパスワードはすべて消える (古い鍵がないと復号できないため)。
    /// </summary>
    public async Task ResetAsync()
    {
        ClearCache();
        if (File.Exists(_path))
        {
            File.Delete(_path);
        }

        await _keyProvider.DeleteAsync().ConfigureAwait(true);
        var (_, key) = await InitializeAsync().ConfigureAwait(true);
        ReleaseKey(key);
    }

    /// <summary>メモリに置いた鍵を消す。PC のロック時や終了時に呼ぶ。</summary>
    public void ClearCache()
    {
        lock (_gate)
        {
            if (_cachedKey is not null)
            {
                CryptographicOperations.ZeroMemory(_cachedKey);
                _cachedKey = null;
            }

            _cachedUntil = DateTimeOffset.MinValue;
        }
    }

    /// <summary>鍵 (なければ作る) で新しい保管庫を作り、文書と導出した鍵を返す。鍵は呼び出し側で消す。</summary>
    private async Task<(VaultDocument Doc, byte[] Key)> InitializeAsync()
    {
        var status = await _keyProvider.GetStatusAsync().ConfigureAwait(true);
        if (status == VaultKeyStatus.Unsupported)
        {
            throw new VaultKeyException(VaultKeyError.Unsupported, "Windows Hello が設定されていません。");
        }

        if (status == VaultKeyStatus.Missing)
        {
            await _keyProvider.CreateAsync().ConfigureAwait(true);
        }

        var salt = VaultCrypto.NewSalt();
        var signature = await _keyProvider.SignAsync(VaultCrypto.BuildChallenge(salt)).ConfigureAwait(true);
        var key = VaultCrypto.DeriveKey(signature, salt);
        CryptographicOperations.ZeroMemory(signature);

        var doc = new VaultDocument { Salt = salt, Check = VaultCrypto.CreateCheck(key) };
        JsonFile.Write(_path, doc);
        Remember(key);
        return (doc, key);
    }

    /// <summary>
    /// 保管庫の鍵を作る (Hello の確認)。省略時間の中なら、覚えている鍵を使う。
    /// alwaysAsk が true なら省略時間の中でも Hello を聞く (パスワードの保存・変更、取り込み、中身のエクスポート)。
    /// 省略を使ってよいのは、接続のためにパスワードを読むときだけ。
    /// </summary>
    private async Task<byte[]> GetKeyAsync(VaultDocument doc, bool alwaysAsk = false)
    {
        lock (_gate)
        {
            if (!alwaysAsk && _cachedKey is not null && _now() < _cachedUntil)
            {
                return (byte[])_cachedKey.Clone();
            }
        }

        var signature = await _keyProvider.SignAsync(VaultCrypto.BuildChallenge(doc.Salt)).ConfigureAwait(true);
        var key = VaultCrypto.DeriveKey(signature, doc.Salt);
        CryptographicOperations.ZeroMemory(signature);

        if (!VaultCrypto.VerifyCheck(key, doc.Check))
        {
            CryptographicOperations.ZeroMemory(key);
            throw new VaultKeyException(
                VaultKeyError.KeyMismatch,
                "このPCの鍵が保管庫を作ったときの鍵と違います。鍵を作り直して、パスワードを入れ直してください。");
        }

        Remember(key);
        return key;
    }

    private void Remember(byte[] key)
    {
        lock (_gate)
        {
            if (SkipDuration <= TimeSpan.Zero)
            {
                return;
            }

            if (_cachedKey is not null)
            {
                CryptographicOperations.ZeroMemory(_cachedKey);
            }

            _cachedKey = (byte[])key.Clone();
            _cachedUntil = _now() + SkipDuration;
        }
    }

    private static void ReleaseKey(byte[] key) => CryptographicOperations.ZeroMemory(key);

    private VaultDocument? Load() => JsonFile.Read<VaultDocument>(_path);

    private static string Key(Guid hostId) => hostId.ToString("D");
}
