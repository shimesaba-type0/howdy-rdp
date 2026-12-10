using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Transfer;

/// <summary>ファイル全体の暗号化の方法。</summary>
public enum ExportProtection
{
    /// <summary>暗号化しない (読める JSON)。別の PC でもそのまま開ける。</summary>
    None,

    /// <summary>パスフレーズで暗号化。別の PC でも、パスフレーズがあれば開ける。</summary>
    Passphrase,

    /// <summary>この PC の Windows Hello の鍵で暗号化。この PC でしか開けない (鍵を作り直すと開けない)。</summary>
    Hello,
}

/// <summary>ファイル全体を暗号化したときの入れ物。</summary>
public sealed class EncryptedExportEnvelope
{
    public const string FormatName = "howdy-rdp-hosts-encrypted";

    public string Format { get; set; } = FormatName;

    public int Version { get; set; } = 1;

    public ExportProtection Protection { get; set; }

    /// <summary>鍵の作り方。"PBKDF2-SHA256" か "Hello-HKDF-SHA256"。</summary>
    public string Kdf { get; set; } = "";

    public int Iterations { get; set; }

    public byte[] Salt { get; set; } = [];

    public byte[] Nonce { get; set; } = [];

    /// <summary>AES-256-GCM の暗号文と 16 バイトの認証タグ。</summary>
    public byte[] Data { get; set; } = [];
}

/// <summary>エクスポートのファイルの読み書き。暗号化は任意 (パスフレーズか Hello)。</summary>
public static class HostExportFile
{
    /// <summary>PBKDF2-SHA256 の回数 (OWASP の 2023 年の推奨値)。</summary>
    public const int PassphraseIterations = 600_000;

    /// <summary>パスフレーズの長さ。使えるのは半角の英大文字・英小文字・数字・ハイフン・アンダーバーだけ。</summary>
    public const int MinPassphraseLength = 32;

    public const int MaxPassphraseLength = 128;

    /// <summary>
    /// バックアップの既定のファイル名。backup_howdy-rdp_&lt;種類&gt;_yyyy-MM-dd-HH-mm-ss_&lt;保護方式&gt;.json。
    /// 種類は all・hosts・settings、保護方式は plain (暗号化なし)・passphrase・hello (この PC でしか開けない)。
    /// 秒まで入れて、同じ日に何度取っても名前がぶつからないようにする。
    /// </summary>
    public static string DefaultFileName(BackupKind kind, ExportProtection protection, DateTime time) =>
        $"backup_howdy-rdp_{KindName(kind)}_{time:yyyy-MM-dd-HH-mm-ss}_{ProtectionName(protection)}.json";

    /// <summary>ファイル名に入れる種類の名前。</summary>
    public static string KindName(BackupKind kind) => kind switch
    {
        BackupKind.All => "all",
        BackupKind.Settings => "settings",
        _ => "hosts",
    };

    /// <summary>ファイル名に入れる保護方式の名前。</summary>
    public static string ProtectionName(ExportProtection protection) => protection switch
    {
        ExportProtection.Passphrase => "passphrase",
        ExportProtection.Hello => "hello",
        _ => "plain",
    };

    /// <summary>パスフレーズに使える文字か (A-Z、a-z、0-9、-、_)。</summary>
    public static bool IsPassphraseChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';

    /// <summary>使えない文字がはじめて出てくる位置 (0 から)。なければ -1。</summary>
    public static int FindInvalidPassphraseChar(string passphrase)
    {
        for (var i = 0; i < passphrase.Length; i++)
        {
            if (!IsPassphraseChar(passphrase[i]))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>使えるパスフレーズなら null、だめならその理由。</summary>
    public static string? ValidatePassphrase(string passphrase, string label = "パスフレーズ")
    {
        var invalid = FindInvalidPassphraseChar(passphrase);
        if (invalid >= 0)
        {
            return $"{label}に使えない文字があります ({invalid + 1} 文字目)。使えるのは半角の英字 (大文字・小文字)、数字、ハイフン (-)、アンダーバー (_) だけです。";
        }

        if (passphrase.Length < MinPassphraseLength)
        {
            return $"{label}は {MinPassphraseLength} 文字以上にしてください (今は {passphrase.Length} 文字)。";
        }

        if (passphrase.Length > MaxPassphraseLength)
        {
            return $"{label}は {MaxPassphraseLength} 文字以内にしてください (今は {passphrase.Length} 文字)。";
        }

        return null;
    }

    private static readonly byte[] HelloChallengePrefix = Encoding.ASCII.GetBytes("howdy-rdp/export/challenge/v1");
    private static readonly byte[] HelloKdfInfo = Encoding.ASCII.GetBytes("howdy-rdp/export/key/v1");

    internal static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static byte[] Serialize(HostExportDocument doc) => JsonSerializer.SerializeToUtf8Bytes(doc, Options);

    /// <summary>書き出す。Passphrase のときは passphrase、Hello のときは keyProvider が要る。</summary>
    public static async Task WriteAsync(string path, HostExportDocument doc, ExportProtection protection, string? passphrase = null, IVaultKeyProvider? keyProvider = null)
    {
        if (doc.PasswordsForPassphrase is { Count: > 0 } && protection != ExportProtection.Passphrase)
        {
            throw new InvalidOperationException("パスワードの中身は、パスフレーズで暗号化するときだけ入れられます。");
        }

        var plain = Serialize(doc);
        try
        {
            byte[] bytes = protection switch
            {
                ExportProtection.None => (byte[])plain.Clone(),
                ExportProtection.Passphrase => JsonSerializer.SerializeToUtf8Bytes(EncryptWithPassphrase(plain, passphrase ?? ""), Options),
                ExportProtection.Hello => JsonSerializer.SerializeToUtf8Bytes(await EncryptWithHelloAsync(plain, keyProvider ?? throw new ArgumentNullException(nameof(keyProvider))).ConfigureAwait(true), Options),
                _ => throw new ArgumentOutOfRangeException(nameof(protection)),
            };
            var temp = path + ".tmp";
            await File.WriteAllBytesAsync(temp, bytes).ConfigureAwait(true);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>ファイルを読んで、暗号化されているかどうかを返す (中身はまだ開かない)。</summary>
    public static ExportFileContent Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var json = JsonDocument.Parse(bytes);
        var format = json.RootElement.TryGetProperty("Format", out var f) ? f.GetString() : null;
        return format switch
        {
            HostExportDocument.FormatName => new ExportFileContent(JsonSerializer.Deserialize<HostExportDocument>(bytes, Options), null),
            EncryptedExportEnvelope.FormatName => new ExportFileContent(null, JsonSerializer.Deserialize<EncryptedExportEnvelope>(bytes, Options)),
            _ => throw new InvalidDataException("howdy-rdp のエクスポートのファイルではありません。"),
        };
    }

    public static EncryptedExportEnvelope EncryptWithPassphrase(byte[] plain, string passphrase)
    {
        if (ValidatePassphrase(passphrase) is { } error)
        {
            throw new ArgumentException(error, nameof(passphrase));
        }

        var env = new EncryptedExportEnvelope
        {
            Protection = ExportProtection.Passphrase,
            Kdf = "PBKDF2-SHA256",
            Iterations = PassphraseIterations,
            Salt = RandomNumberGenerator.GetBytes(32),
        };
        var key = PassphraseKey(passphrase, env.Salt, env.Iterations);
        try
        {
            Seal(env, key, plain);
            return env;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public static async Task<EncryptedExportEnvelope> EncryptWithHelloAsync(byte[] plain, IVaultKeyProvider keyProvider)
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

        var env = new EncryptedExportEnvelope
        {
            Protection = ExportProtection.Hello,
            Kdf = "Hello-HKDF-SHA256",
            Salt = RandomNumberGenerator.GetBytes(32),
        };
        var key = await HelloKeyAsync(keyProvider, env.Salt).ConfigureAwait(true);
        try
        {
            Seal(env, key, plain);
            return env;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>パスフレーズで開く。違うときは <see cref="CryptographicException"/>。</summary>
    public static HostExportDocument DecryptWithPassphrase(EncryptedExportEnvelope env, string passphrase)
    {
        if (env.Protection != ExportProtection.Passphrase || env.Kdf != "PBKDF2-SHA256" || env.Iterations < 100_000 || env.Iterations > 10_000_000)
        {
            throw new InvalidDataException("パスフレーズで暗号化したファイルではありません。");
        }

        var key = PassphraseKey(passphrase, env.Salt, env.Iterations);
        try
        {
            return Open(env, key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>この PC の Hello で開く。鍵が違うときは <see cref="CryptographicException"/>。</summary>
    public static async Task<HostExportDocument> DecryptWithHelloAsync(EncryptedExportEnvelope env, IVaultKeyProvider keyProvider)
    {
        if (env.Protection != ExportProtection.Hello)
        {
            throw new InvalidDataException("Hello で暗号化したファイルではありません。");
        }

        if (await keyProvider.GetStatusAsync().ConfigureAwait(true) != VaultKeyStatus.Ready)
        {
            throw new VaultKeyException(VaultKeyError.KeyMissing, "この PC には、このファイルを暗号化したときの鍵がありません。");
        }

        var key = await HelloKeyAsync(keyProvider, env.Salt).ConfigureAwait(true);
        try
        {
            return Open(env, key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>パスフレーズは UTF-8 のバイト列にしてから鍵を作る (使える文字は ASCII の英数字と - _ だけなので、1 文字 1 バイト)。</summary>
    private static byte[] PassphraseKey(string passphrase, byte[] salt, int iterations)
    {
        var pass = Encoding.UTF8.GetBytes(passphrase);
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
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, signature, VaultCrypto.KeySize, salt, HelloKdfInfo);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(signature);
        }
    }

    /// <summary>ヘッダー (方式・鍵の作り方・回数・salt) も認証に含める。書き換えたら開けない。</summary>
    private static byte[] Aad(EncryptedExportEnvelope env) =>
        Encoding.UTF8.GetBytes($"{EncryptedExportEnvelope.FormatName}|{env.Version}|{env.Protection}|{env.Kdf}|{env.Iterations}|{Convert.ToBase64String(env.Salt)}");

    private static void Seal(EncryptedExportEnvelope env, byte[] key, byte[] plain)
    {
        var item = VaultCrypto.Encrypt(key, plain, Aad(env));
        env.Nonce = item.Nonce;
        env.Data = item.Data;
    }

    private static HostExportDocument Open(EncryptedExportEnvelope env, byte[] key)
    {
        var plain = VaultCrypto.Decrypt(key, new VaultItem { Nonce = env.Nonce, Data = env.Data }, Aad(env));
        try
        {
            var doc = JsonSerializer.Deserialize<HostExportDocument>(plain, Options);
            if (doc is null || doc.Format != HostExportDocument.FormatName)
            {
                throw new InvalidDataException("中身が howdy-rdp のエクスポートではありません。");
            }

            return doc;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }
}

/// <summary>読んだファイル。暗号化していなければ Document、していれば Encrypted。</summary>
public sealed record ExportFileContent(HostExportDocument? Document, EncryptedExportEnvelope? Encrypted);
