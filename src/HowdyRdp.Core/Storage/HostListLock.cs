using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HowdyRdp.Core.Transfer;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Storage;

/// <summary>起動時のロック。ロックするときは、ホスト一覧 (hosts.json) をまるごと暗号化する。</summary>
public enum HostListLockKind
{
    /// <summary>ロックしない。ホスト一覧は平文の JSON。</summary>
    None,

    /// <summary>起動時に Windows Hello で開く。</summary>
    WindowsHello,

    /// <summary>起動時にマスターパスワードで開く。</summary>
    MasterPassword,

    /// <summary>起動時に Windows Hello でもマスターパスワードでも開ける。</summary>
    HelloOrMasterPassword,
}

/// <summary>
/// ホスト一覧を開く 1 つの方法 (Hello かマスターパスワード)。
/// ホスト一覧を暗号化した鍵 (データ鍵) を、この方法で作った鍵で包んで持つ。どれか 1 つで包みを開ければ、一覧を開ける。
/// </summary>
public sealed class HostListLockSlot
{
    /// <summary>WindowsHello か MasterPassword。</summary>
    public HostListLockKind Kind { get; set; }

    /// <summary>マスターパスワードのときは "PBKDF2-SHA256"、Hello のときは "HKDF-SHA256"。</summary>
    public string Kdf { get; set; } = "";

    /// <summary>マスターパスワードのときの PBKDF2 の回数。Hello のときは 0。</summary>
    public int Iterations { get; set; }

    public byte[] Salt { get; set; } = [];

    /// <summary>データ鍵を、この方法の鍵で AES-256-GCM で包んだもの。</summary>
    public VaultItem WrappedKey { get; set; } = new();
}

/// <summary>暗号化したホスト一覧のファイル (hosts.json)。中身はホスト名・アドレス・ユーザー名・グループ・メモを含む一覧全体。</summary>
public sealed class LockedHostFile
{
    public const string FormatName = "howdy-rdp-hosts-locked";

    public string Format { get; set; } = FormatName;

    /// <summary>
    /// 2: データ鍵を Hello とマスターパスワードのそれぞれで包む (どちらでも開ける)。
    /// 1: 0.1.24 - 0.1.25 の形。Hello かマスターパスワードの鍵で、直接暗号化している。読めるが、次に保存するときに 2 にする。
    /// </summary>
    public int Version { get; set; } = 2;

    public HostListLockKind Lock { get; set; }

    /// <summary>開く方法 (Version 2)。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<HostListLockSlot>? Slots { get; set; }

    /// <summary>Version 1 だけ。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Kdf { get; set; }

    /// <summary>Version 1 だけ。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Iterations { get; set; }

    /// <summary>Version 1 だけ。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? Salt { get; set; }

    /// <summary>ホスト一覧の JSON を AES-256-GCM で暗号化したもの。</summary>
    public VaultItem Data { get; set; } = new();
}

/// <summary>ホスト一覧を開いている間だけメモリに置く鍵。保存のたびに使う。閉じるときに消す。</summary>
public sealed class HostListKey : IDisposable
{
    private readonly byte[] _key;
    private readonly byte[]? _legacyKey;

    internal HostListKey(byte[] dataKey, IReadOnlyList<HostListLockSlot> slots, byte[]? legacyKey = null)
    {
        _key = dataKey;
        Slots = slots;
        _legacyKey = legacyKey;
        Kind = HostListLock.KindOf(slots);
    }

    /// <summary>開く方法の組み合わせ。</summary>
    public HostListLockKind Kind { get; }

    /// <summary>開く方法 (包んだデータ鍵)。保存のたびにそのまま書く。</summary>
    internal IReadOnlyList<HostListLockSlot> Slots { get; }

    internal byte[] Key => _key;

    /// <summary>Version 1 のファイルを開くときの鍵 (0.1.24 - 0.1.25 で作ったファイル)。</summary>
    internal byte[]? LegacyKey => _legacyKey;

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(_key);
        if (_legacyKey is not null)
        {
            CryptographicOperations.ZeroMemory(_legacyKey);
        }
    }
}

/// <summary>ホスト一覧が開けなかった (マスターパスワードが違う、Hello の鍵が変わった、ファイルが壊れている)。</summary>
public sealed class HostListUnlockException : Exception
{
    public HostListUnlockException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>起動時のロックの鍵を作る・確かめる。</summary>
public static class HostListLock
{
    /// <summary>マスターパスワードの PBKDF2 の回数 (エクスポートのパスフレーズと同じ)。</summary>
    public const int PasswordIterations = HostExportFile.PassphraseIterations;

    private const string PasswordKdf = "PBKDF2-SHA256";
    private const string HelloKdf = "HKDF-SHA256";

    // Version 1 (0.1.24 - 0.1.25) の Hello の鍵の作り方。読むときだけ使う
    private static readonly byte[] V1HelloChallengePrefix = Encoding.ASCII.GetBytes("howdy-rdp/hosts/challenge/v1");
    private static readonly byte[] V1HelloKdfInfo = Encoding.ASCII.GetBytes("howdy-rdp/hosts/key/v1");

    private static readonly byte[] SlotHelloChallengePrefix = Encoding.ASCII.GetBytes("howdy-rdp/hosts/slot-challenge/v2");
    private static readonly byte[] SlotHelloKdfInfo = Encoding.ASCII.GetBytes("howdy-rdp/hosts/slot-key/v2");

    /// <summary>Hello で開けるか。</summary>
    public static bool UsesHello(HostListLockKind kind) =>
        kind is HostListLockKind.WindowsHello or HostListLockKind.HelloOrMasterPassword;

    /// <summary>マスターパスワードで開けるか。</summary>
    public static bool UsesPassword(HostListLockKind kind) =>
        kind is HostListLockKind.MasterPassword or HostListLockKind.HelloOrMasterPassword;

    /// <summary>
    /// マスターパスワードの規則。バックアップのパスフレーズと同じ (32 - 128 文字、半角の英字・数字と - _)。
    /// 合っていれば null、違えば理由。
    /// </summary>
    public static string? ValidateMasterPassword(string password) =>
        HostExportFile.ValidatePassphrase(password, "マスターパスワード");

    /// <summary>ファイルのロックの種類。ファイルがない・平文なら None。</summary>
    public static HostListLockKind Detect(string path) => ReadHeader(path)?.Lock ?? HostListLockKind.None;

    /// <summary>暗号化したホスト一覧なら、その中身 (暗号文のまま)。平文やファイルがなければ null。</summary>
    public static LockedHostFile? ReadHeader(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var bytes = File.ReadAllBytes(path);
        return ParseHeader(bytes);
    }

    internal static LockedHostFile? ParseHeader(byte[] bytes)
    {
        using var json = JsonDocument.Parse(bytes);
        if (json.RootElement.ValueKind != JsonValueKind.Object
            || !json.RootElement.TryGetProperty(nameof(LockedHostFile.Format), out var format)
            || format.ValueKind != JsonValueKind.String
            || format.GetString() != LockedHostFile.FormatName)
        {
            return null;
        }

        LockedHostFile? header;
        try
        {
            header = JsonSerializer.Deserialize<LockedHostFile>(bytes, JsonFile.Options);
        }
        catch (JsonException ex)
        {
            throw new HostListUnlockException("ホスト一覧のファイルが壊れています。", ex);
        }

        if (header is null || !IsWellFormed(header))
        {
            throw new HostListUnlockException("ホスト一覧のファイルが壊れています。");
        }

        if (header.Version == 2)
        {
            header.Lock = KindOf(header.Slots!);
        }

        return header;
    }

    /// <summary>新しいマスターパスワードだけで開くロックを作る (重いので UI スレッドの外で呼ぶ)。</summary>
    public static HostListKey CreateWithPassword(string password)
    {
        var dataKey = RandomNumberGenerator.GetBytes(VaultCrypto.KeySize);
        return new HostListKey(dataKey, [PasswordSlot(password, dataKey)]);
    }

    /// <summary>Windows Hello だけで開くロックを作る (Hello の確認が出る。鍵がまだなければ作る分も)。</summary>
    public static Task<HostListKey> CreateWithHelloAsync(IVaultKeyProvider keyProvider) =>
        CreateAsync(HostListLockKind.WindowsHello, null, keyProvider);

    /// <summary>
    /// ロックを作る・変える。
    /// <list type="bullet">
    /// <item>新しいマスターパスワードを渡したとき、または今のロックがないときは、データ鍵から作り直す (古いファイルの写しと古いパスワードでは開けなくなる)。</item>
    /// <item>そうでなければ今のデータ鍵を使い続け、残す方法の包みはそのまま使う (Hello を足すときだけ Hello の確認が出る)。</item>
    /// </list>
    /// マスターパスワードの PBKDF2 は重いので、UI スレッドの外で呼ぶか、待たせてよい画面から呼ぶ。
    /// </summary>
    public static async Task<HostListKey> CreateAsync(HostListLockKind kind, string? newPassword, IVaultKeyProvider? hello, HostListKey? current = null)
    {
        if (kind == HostListLockKind.None)
        {
            throw new ArgumentException("ロックの種類がありません。", nameof(kind));
        }

        var hasNewPassword = !string.IsNullOrEmpty(newPassword);
        if (hasNewPassword && ValidateMasterPassword(newPassword!) is { } error)
        {
            throw new ArgumentException(error, nameof(newPassword));
        }

        var keep = current is not null && !hasNewPassword;
        var oldPasswordSlot = keep ? current!.Slots.FirstOrDefault(s => s.Kind == HostListLockKind.MasterPassword) : null;
        var oldHelloSlot = keep ? current!.Slots.FirstOrDefault(s => s.Kind == HostListLockKind.WindowsHello) : null;
        if (UsesPassword(kind) && !hasNewPassword && oldPasswordSlot is null)
        {
            throw new ArgumentException("マスターパスワードを入れてください。", nameof(newPassword));
        }

        if (UsesHello(kind) && oldHelloSlot is null && hello is null)
        {
            throw new ArgumentNullException(nameof(hello));
        }

        var dataKey = keep ? (byte[])current!.Key.Clone() : RandomNumberGenerator.GetBytes(VaultCrypto.KeySize);
        try
        {
            var slots = new List<HostListLockSlot>();
            if (UsesHello(kind))
            {
                slots.Add(oldHelloSlot ?? await HelloSlotAsync(hello!, dataKey).ConfigureAwait(true));
            }

            if (UsesPassword(kind))
            {
                slots.Add(oldPasswordSlot ?? PasswordSlot(newPassword!, dataKey));
            }

            return new HostListKey(dataKey, slots);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(dataKey);
            throw;
        }
    }

    /// <summary>
    /// マスターパスワードで、暗号化したホスト一覧の鍵を取り出す (重いので UI スレッドの外で呼ぶ)。
    /// パスワードが違えば <see cref="HostListUnlockException"/>。
    /// </summary>
    public static HostListKey UnlockWithPassword(LockedHostFile header, string password)
    {
        if (header.Version == 1)
        {
            if (header.Lock != HostListLockKind.MasterPassword || header.Kdf != PasswordKdf || !IterationsOk(header.Iterations ?? 0))
            {
                throw new HostListUnlockException("このホスト一覧はマスターパスワードでは開けません。");
            }

            var legacy = PasswordKey(password, header.Salt!, header.Iterations!.Value);
            VerifyV1(header, legacy, "マスターパスワードが違います。");

            // 同じ PBKDF2 の結果で包みを作る (パスワードの入れ直しはいらない)。次の保存から Version 2
            var dataKey = RandomNumberGenerator.GetBytes(VaultCrypto.KeySize);
            var upgraded = new HostListLockSlot { Kind = HostListLockKind.MasterPassword, Kdf = PasswordKdf, Iterations = header.Iterations!.Value, Salt = header.Salt! };
            upgraded.WrappedKey = VaultCrypto.Encrypt(legacy, dataKey, SlotAad(upgraded));
            return new HostListKey(dataKey, [upgraded], legacy);
        }

        var slot = header.Slots!.FirstOrDefault(s => s.Kind == HostListLockKind.MasterPassword)
            ?? throw new HostListUnlockException("このホスト一覧はマスターパスワードでは開けません。");
        var kek = PasswordKey(password, slot.Salt, slot.Iterations);
        return new HostListKey(Unwrap(slot, kek, "マスターパスワードが違います。"), header.Slots!);
    }

    /// <summary>Windows Hello で、暗号化したホスト一覧の鍵を取り出す (Hello の確認が出る)。</summary>
    public static async Task<HostListKey> UnlockWithHelloAsync(LockedHostFile header, IVaultKeyProvider keyProvider)
    {
        const string wrongKey = "この PC の Windows Hello の鍵では開けません (鍵が作り直された、または別の PC のファイル)。";
        if (header.Version == 1)
        {
            if (header.Lock != HostListLockKind.WindowsHello || header.Kdf != HelloKdf)
            {
                throw new HostListUnlockException("このホスト一覧は Windows Hello では開けません。");
            }

            var legacy = await HelloKeyAsync(keyProvider, header.Salt!, V1HelloChallengePrefix, V1HelloKdfInfo).ConfigureAwait(true);
            VerifyV1(header, legacy, wrongKey);

            // Hello の包みを作り直す (このときだけ Hello の確認がもう 1 回出る)。次の保存から Version 2
            var dataKey = RandomNumberGenerator.GetBytes(VaultCrypto.KeySize);
            try
            {
                return new HostListKey(dataKey, [await HelloSlotAsync(keyProvider, dataKey).ConfigureAwait(true)], legacy);
            }
            catch
            {
                CryptographicOperations.ZeroMemory(dataKey);
                CryptographicOperations.ZeroMemory(legacy);
                throw;
            }
        }

        var slot = header.Slots!.FirstOrDefault(s => s.Kind == HostListLockKind.WindowsHello)
            ?? throw new HostListUnlockException("このホスト一覧は Windows Hello では開けません。");
        var kek = await HelloKeyAsync(keyProvider, slot.Salt, SlotHelloChallengePrefix, SlotHelloKdfInfo).ConfigureAwait(true);
        return new HostListKey(Unwrap(slot, kek, wrongKey), header.Slots!);
    }

    /// <summary>今の鍵の開け方 (暗号文なし)。今のマスターパスワードや Hello を確かめるときに使う。</summary>
    public static LockedHostFile HeaderOf(HostListKey key) =>
        new() { Version = 2, Lock = key.Kind, Slots = [.. key.Slots] };

    /// <summary>2 つの鍵が同じか。</summary>
    public static bool SameKey(HostListKey a, HostListKey b) =>
        CryptographicOperations.FixedTimeEquals(a.Key, b.Key);

    internal static HostListLockKind KindOf(IEnumerable<HostListLockSlot> slots)
    {
        var hello = slots.Any(s => s.Kind == HostListLockKind.WindowsHello);
        var password = slots.Any(s => s.Kind == HostListLockKind.MasterPassword);
        return (hello, password) switch
        {
            (true, true) => HostListLockKind.HelloOrMasterPassword,
            (true, false) => HostListLockKind.WindowsHello,
            (false, true) => HostListLockKind.MasterPassword,
            _ => HostListLockKind.None,
        };
    }

    /// <summary>ホスト一覧の JSON を暗号化する。</summary>
    internal static LockedHostFile Seal(HostListKey key, byte[] plain)
    {
        var file = new LockedHostFile { Version = 2, Lock = key.Kind, Slots = [.. key.Slots] };
        file.Data = VaultCrypto.Encrypt(key.Key, plain, DataAad(file));
        return file;
    }

    /// <summary>暗号化したホスト一覧を開く。鍵が違えば <see cref="HostListUnlockException"/>。返した配列は呼び出し側で消す。</summary>
    internal static byte[] Open(HostListKey key, LockedHostFile file)
    {
        if (file.Version == 1)
        {
            if (key.LegacyKey is null)
            {
                throw new HostListUnlockException("ホスト一覧の鍵が合いません。");
            }

            try
            {
                return VaultCrypto.Decrypt(key.LegacyKey, file.Data, V1Aad(file));
            }
            catch (CryptographicException ex)
            {
                throw new HostListUnlockException("ホスト一覧の鍵が合いません。", ex);
            }
        }

        try
        {
            return VaultCrypto.Decrypt(key.Key, file.Data, DataAad(file));
        }
        catch (CryptographicException ex)
        {
            throw new HostListUnlockException("ホスト一覧の鍵が合いません (ファイルが壊れているか、別のホスト一覧の鍵です)。", ex);
        }
    }

    private static bool IsWellFormed(LockedHostFile header) => header.Version switch
    {
        1 => header.Lock is HostListLockKind.WindowsHello or HostListLockKind.MasterPassword
            && header.Kdf is not null && header.Salt is { Length: >= 16 },
        2 => header.Slots is { Count: > 0 } slots
            && slots.All(s =>
                (s.Kind == HostListLockKind.MasterPassword && s.Kdf == PasswordKdf && IterationsOk(s.Iterations)
                    || s.Kind == HostListLockKind.WindowsHello && s.Kdf == HelloKdf)
                && s.Salt.Length >= 16)
            && slots.Select(s => s.Kind).Distinct().Count() == slots.Count,
        _ => false,
    };

    private static bool IterationsOk(int iterations) => iterations is >= 100_000 and <= 10_000_000;

    /// <summary>Version 1 のファイルが、この鍵で開けるかを確かめる。違えば鍵を消して <see cref="HostListUnlockException"/>。</summary>
    private static void VerifyV1(LockedHostFile header, byte[] legacy, string wrongMessage)
    {
        try
        {
            var plain = VaultCrypto.Decrypt(legacy, header.Data, V1Aad(header));
            CryptographicOperations.ZeroMemory(plain);
        }
        catch (CryptographicException ex)
        {
            CryptographicOperations.ZeroMemory(legacy);
            throw new HostListUnlockException(wrongMessage, ex);
        }
    }

    private static HostListLockSlot PasswordSlot(string password, byte[] dataKey)
    {
        if (ValidateMasterPassword(password) is { } error)
        {
            throw new ArgumentException(error, nameof(password));
        }

        var slot = new HostListLockSlot { Kind = HostListLockKind.MasterPassword, Kdf = PasswordKdf, Iterations = PasswordIterations, Salt = VaultCrypto.NewSalt() };
        var kek = PasswordKey(password, slot.Salt, slot.Iterations);
        try
        {
            slot.WrappedKey = VaultCrypto.Encrypt(kek, dataKey, SlotAad(slot));
            return slot;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    private static async Task<HostListLockSlot> HelloSlotAsync(IVaultKeyProvider keyProvider, byte[] dataKey)
    {
        var status = await keyProvider.GetStatusAsync().ConfigureAwait(true);
        if (status == VaultKeyStatus.Unsupported)
        {
            throw new VaultKeyException(VaultKeyError.Unsupported, "Windows Hello が設定されていません。");
        }

        if (status == VaultKeyStatus.Missing)
        {
            await keyProvider.CreateAsync().ConfigureAwait(true);
        }

        var slot = new HostListLockSlot { Kind = HostListLockKind.WindowsHello, Kdf = HelloKdf, Salt = VaultCrypto.NewSalt() };
        var kek = await HelloKeyAsync(keyProvider, slot.Salt, SlotHelloChallengePrefix, SlotHelloKdfInfo).ConfigureAwait(true);
        try
        {
            slot.WrappedKey = VaultCrypto.Encrypt(kek, dataKey, SlotAad(slot));
            return slot;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    private static byte[] Unwrap(HostListLockSlot slot, byte[] kek, string wrongMessage)
    {
        try
        {
            var dataKey = VaultCrypto.Decrypt(kek, slot.WrappedKey, SlotAad(slot));
            if (dataKey.Length != VaultCrypto.KeySize)
            {
                CryptographicOperations.ZeroMemory(dataKey);
                throw new HostListUnlockException("ホスト一覧のファイルが壊れています。");
            }

            return dataKey;
        }
        catch (CryptographicException ex)
        {
            throw new HostListUnlockException(wrongMessage, ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    private static byte[] SlotAad(HostListLockSlot slot) =>
        Encoding.UTF8.GetBytes($"{LockedHostFile.FormatName}/slot|2|{slot.Kind}|{slot.Kdf}|{slot.Iterations}|{Convert.ToBase64String(slot.Salt)}");

    private static byte[] DataAad(LockedHostFile file) =>
        Encoding.UTF8.GetBytes($"{LockedHostFile.FormatName}|2|{string.Join(",", file.Slots!.Select(s => $"{s.Kind}:{Convert.ToBase64String(s.Salt)}"))}");

    private static byte[] V1Aad(LockedHostFile file) =>
        Encoding.UTF8.GetBytes($"{LockedHostFile.FormatName}|{file.Version}|{file.Lock}|{file.Kdf}|{file.Iterations}|{Convert.ToBase64String(file.Salt!)}");

    private static byte[] PasswordKey(string password, byte[] salt, int iterations)
    {
        var pass = Encoding.UTF8.GetBytes(password);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(pass, salt, iterations, HashAlgorithmName.SHA256, VaultCrypto.KeySize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pass);
        }
    }

    private static async Task<byte[]> HelloKeyAsync(IVaultKeyProvider keyProvider, byte[] salt, byte[] prefix, byte[] info)
    {
        var signature = await keyProvider.SignAsync([.. prefix, .. salt]).ConfigureAwait(true);
        try
        {
            if (signature.Length < 32)
            {
                throw new VaultKeyException(VaultKeyError.Other, "Windows Hello の署名が短すぎます。");
            }

            return HKDF.DeriveKey(HashAlgorithmName.SHA256, signature, VaultCrypto.KeySize, salt, info);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(signature);
        }
    }
}
