using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Macs;
using Org.BouncyCastle.Crypto.Parameters;

namespace HowdyRdp.Core.KeePassXc;

/// <summary>
/// KeePassXC との通信の暗号化 (NaCl の crypto_box: X25519 + XSalsa20 + Poly1305)。
/// .NET には X25519 と XSalsa20 がないので、その部分は BouncyCastle を使う。
/// </summary>
public sealed class NaClBox
{
    public const int KeySize = 32;
    public const int NonceSize = 24;
    private const int TagSize = 16;

    private readonly X25519PrivateKeyParameters _secret;

    /// <summary>この通信だけで使う鍵を、新しく作る。</summary>
    public NaClBox()
        : this(RandomNumberGenerator.GetBytes(KeySize))
    {
    }

    internal NaClBox(byte[] secretKey)
    {
        _secret = new X25519PrivateKeyParameters(secretKey);
        PublicKey = _secret.GeneratePublicKey().GetEncoded();
    }

    public byte[] PublicKey { get; }

    /// <summary>相手の公開鍵で暗号化する。先頭の 16 バイトは認証タグ。</summary>
    public byte[] Seal(byte[] plain, byte[] nonce, byte[] theirPublicKey)
    {
        var (salsa, mac) = Start(nonce, theirPublicKey);
        var cipher = new byte[plain.Length];
        salsa.ProcessBytes(plain, 0, plain.Length, cipher, 0);
        return [.. TagOf(mac, cipher), .. cipher];
    }

    /// <summary>復号する。</summary>
    /// <exception cref="CryptographicException">鍵が違うか、途中で書き換わっている。</exception>
    public byte[] Open(byte[] sealedData, byte[] nonce, byte[] theirPublicKey)
    {
        if (sealedData.Length < TagSize)
        {
            throw new CryptographicException("データが短すぎます。");
        }

        var (salsa, mac) = Start(nonce, theirPublicKey);
        var cipher = sealedData[TagSize..];
        if (!CryptographicOperations.FixedTimeEquals(TagOf(mac, cipher), sealedData.AsSpan(0, TagSize)))
        {
            throw new CryptographicException("認証タグが合いません。");
        }

        var plain = new byte[cipher.Length];
        salsa.ProcessBytes(cipher, 0, cipher.Length, plain, 0);
        return plain;
    }

    /// <summary>鍵の流れの先頭 32 バイトを Poly1305 の鍵にし、その続きを本文に使う。</summary>
    private (XSalsa20Engine Salsa, Poly1305 Mac) Start(byte[] nonce, byte[] theirPublicKey)
    {
        if (nonce.Length != NonceSize || theirPublicKey.Length != KeySize)
        {
            throw new CryptographicException("鍵か nonce の長さが違います。");
        }

        var agreement = new X25519Agreement();
        agreement.Init(_secret);
        var shared = new byte[agreement.AgreementSize];
        try
        {
            agreement.CalculateAgreement(new X25519PublicKeyParameters(theirPublicKey), shared, 0);
        }
        catch (InvalidOperationException ex)
        {
            throw new CryptographicException("相手の公開鍵が正しくありません。", ex);
        }

        var key = HSalsa20(shared);
        var macKey = new byte[32];
        try
        {
            var salsa = new XSalsa20Engine();
            salsa.Init(true, new ParametersWithIV(new KeyParameter(key), nonce));
            salsa.ProcessBytes(new byte[32], 0, 32, macKey, 0);
            var mac = new Poly1305();
            mac.Init(new KeyParameter(macKey));
            return (salsa, mac);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(shared);
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(macKey);
        }
    }

    private static byte[] TagOf(Poly1305 mac, byte[] cipher)
    {
        mac.BlockUpdate(cipher, 0, cipher.Length);
        var tag = new byte[TagSize];
        mac.DoFinal(tag, 0);
        return tag;
    }

    /// <summary>X25519 の結果から通信の鍵を作る (入力がすべて 0 の HSalsa20。crypto_box_beforenm と同じ)。</summary>
    private static byte[] HSalsa20(byte[] key)
    {
        uint K(int i) => BinaryPrimitives.ReadUInt32LittleEndian(key.AsSpan(i * 4));
        uint[] x =
        [
            0x61707865, K(0), K(1), K(2),
            K(3), 0x3320646e, 0, 0,
            0, 0, 0x79622d32, K(4),
            K(5), K(6), K(7), 0x6b206574,
        ];

        void Quarter(int a, int b, int c, int d)
        {
            x[b] ^= BitOperations.RotateLeft(x[a] + x[d], 7);
            x[c] ^= BitOperations.RotateLeft(x[b] + x[a], 9);
            x[d] ^= BitOperations.RotateLeft(x[c] + x[b], 13);
            x[a] ^= BitOperations.RotateLeft(x[d] + x[c], 18);
        }

        for (var i = 0; i < 10; i++)
        {
            Quarter(0, 4, 8, 12);
            Quarter(5, 9, 13, 1);
            Quarter(10, 14, 2, 6);
            Quarter(15, 3, 7, 11);
            Quarter(0, 1, 2, 3);
            Quarter(5, 6, 7, 4);
            Quarter(10, 11, 8, 9);
            Quarter(15, 12, 13, 14);
        }

        var result = new byte[32];
        ReadOnlySpan<int> pick = [0, 5, 10, 15, 6, 7, 8, 9];
        for (var i = 0; i < pick.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(i * 4), x[pick[i]]);
        }

        return result;
    }
}
