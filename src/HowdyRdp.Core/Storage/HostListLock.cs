using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
}

/// <summary>暗号化したホスト一覧のファイル (hosts.json)。中身はホスト名・アドレス・ユーザー名・グループ・メモを含む一覧全体。</summary>
public sealed class LockedHostFile
{
    public const string FormatName = "howdy-rdp-hosts-locked";

    public string Format { get; set; } = FormatName;

    public int Version { get; set; } = 1;

    public HostListLockKind Lock { get; set; }

    /// <summary>マスターパスワードのときは "PBKDF2-SHA256"、Hello のときは "HKDF-SHA256"。</summary>
    public string Kdf { get; set; } = "";

    /// <summary>マスターパスワードのときの PBKDF2 の回数。Hello のときは 0。</summary>
    public int Iterations { get; set; }

    public byte[] Salt { get; set; } = [];

    /// <summary>ホスト一覧の JSON を AES-256-GCM で暗号化したもの。</summary>
    public VaultItem Data { get; set; } = new();
}

/// <summary>ホスト一覧を開いている間だけメモリに置く鍵。保存のたびに使う。閉じるときに消す。</summary>
public sealed class HostListKey : IDisposable
{
    private readonly byte[] _key;

    internal HostListKey(HostListLockKind kind, string kdf, int iterations, byte[] salt, byte[] key)
    {
        Kind = kind;
        Kdf = kdf;
        Iterations = iterations;
        Salt = salt;
        _key = key;
    }

    public HostListLockKind Kind { get; }

    internal string Kdf { get; }

    internal int Iterations { get; }

    internal byte[] Salt { get; }

    internal byte[] Key => _key;

    public void Dispose() => CryptographicOperations.ZeroMemory(_key);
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

    private static readonly byte[] HelloChallengePrefix = Encoding.ASCII.GetBytes("howdy-rdp/hosts/challenge/v1");
    private static readonly byte[] HelloKdfInfo = Encoding.ASCII.GetBytes("howdy-rdp/hosts/key/v1");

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

        var header = JsonSerializer.Deserialize<LockedHostFile>(bytes, JsonFile.Options)
            ?? throw new HostListUnlockException("ホスト一覧のファイルが壊れています。");
        if (header.Lock == HostListLockKind.None || header.Salt.Length < 16)
        {
            throw new HostListUnlockException("ホスト一覧のファイルが壊れています。");
        }

        return header;
    }

    /// <summary>新しいマスターパスワードで鍵を作る (重いので UI スレッドの外で呼ぶ)。</summary>
    public static HostListKey CreateWithPassword(string password)
    {
        if (ValidateMasterPassword(password) is { } error)
        {
            throw new ArgumentException(error, nameof(password));
        }

        var salt = VaultCrypto.NewSalt();
        return new HostListKey(HostListLockKind.MasterPassword, PasswordKdf, PasswordIterations, salt, PasswordKey(password, salt, PasswordIterations));
    }

    /// <summary>
    /// マスターパスワードで、暗号化したホスト一覧の鍵を作る (重いので UI スレッドの外で呼ぶ)。
    /// 合っているかは、<see cref="HostRepository"/> が開くときに確かめる。
    /// </summary>
    public static HostListKey UnlockWithPassword(LockedHostFile header, string password)
    {
        if (header.Lock != HostListLockKind.MasterPassword || header.Kdf != PasswordKdf
            || header.Iterations < 100_000 || header.Iterations > 10_000_000)
        {
            throw new HostListUnlockException("このホスト一覧はマスターパスワードでは開けません。");
        }

        return new HostListKey(HostListLockKind.MasterPassword, PasswordKdf, header.Iterations, header.Salt, PasswordKey(password, header.Salt, header.Iterations));
    }

    /// <summary>Windows Hello で新しい鍵を作る (Hello の確認が出る。鍵がまだなければ作る分も)。</summary>
    public static async Task<HostListKey> CreateWithHelloAsync(IVaultKeyProvider keyProvider)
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

        var salt = VaultCrypto.NewSalt();
        return new HostListKey(HostListLockKind.WindowsHello, HelloKdf, 0, salt, await HelloKeyAsync(keyProvider, salt).ConfigureAwait(true));
    }

    /// <summary>Windows Hello で、暗号化したホスト一覧の鍵を作る (Hello の確認が出る)。</summary>
    public static async Task<HostListKey> UnlockWithHelloAsync(LockedHostFile header, IVaultKeyProvider keyProvider)
    {
        if (header.Lock != HostListLockKind.WindowsHello || header.Kdf != HelloKdf)
        {
            throw new HostListUnlockException("このホスト一覧は Windows Hello では開けません。");
        }

        return new HostListKey(HostListLockKind.WindowsHello, HelloKdf, 0, header.Salt, await HelloKeyAsync(keyProvider, header.Salt).ConfigureAwait(true));
    }

    /// <summary>今の鍵の作り方 (暗号文なし)。今のマスターパスワードや Hello を確かめるときに使う。</summary>
    public static LockedHostFile HeaderOf(HostListKey key) =>
        new() { Lock = key.Kind, Kdf = key.Kdf, Iterations = key.Iterations, Salt = key.Salt };

    /// <summary>2 つの鍵が同じか。</summary>
    public static bool SameKey(HostListKey a, HostListKey b) =>
        a.Kind == b.Kind && CryptographicOperations.FixedTimeEquals(a.Key, b.Key);

    /// <summary>ホスト一覧の JSON を暗号化する。</summary>
    internal static LockedHostFile Seal(HostListKey key, byte[] plain)
    {
        var file = new LockedHostFile { Lock = key.Kind, Kdf = key.Kdf, Iterations = key.Iterations, Salt = key.Salt };
        file.Data = VaultCrypto.Encrypt(key.Key, plain, Aad(file));
        return file;
    }

    /// <summary>暗号化したホスト一覧を開く。鍵が違えば <see cref="HostListUnlockException"/>。返した配列は呼び出し側で消す。</summary>
    internal static byte[] Open(HostListKey key, LockedHostFile file)
    {
        if (file.Lock != key.Kind || !file.Salt.AsSpan().SequenceEqual(key.Salt))
        {
            throw new HostListUnlockException("ホスト一覧の鍵が合いません。");
        }

        try
        {
            return VaultCrypto.Decrypt(key.Key, file.Data, Aad(file));
        }
        catch (CryptographicException ex)
        {
            throw new HostListUnlockException(
                key.Kind == HostListLockKind.MasterPassword
                    ? "マスターパスワードが違います。"
                    : "この PC の Windows Hello の鍵では開けません (鍵が作り直された、または別の PC のファイル)。",
                ex);
        }
    }

    private static byte[] Aad(LockedHostFile file) =>
        Encoding.UTF8.GetBytes($"{LockedHostFile.FormatName}|{file.Version}|{file.Lock}|{file.Kdf}|{file.Iterations}|{Convert.ToBase64String(file.Salt)}");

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

    private static async Task<byte[]> HelloKeyAsync(IVaultKeyProvider keyProvider, byte[] salt)
    {
        var signature = await keyProvider.SignAsync([.. HelloChallengePrefix, .. salt]).ConfigureAwait(true);
        try
        {
            if (signature.Length < 32)
            {
                throw new VaultKeyException(VaultKeyError.Other, "Windows Hello の署名が短すぎます。");
            }

            return HKDF.DeriveKey(HashAlgorithmName.SHA256, signature, VaultCrypto.KeySize, salt, HelloKdfInfo);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(signature);
        }
    }
}
