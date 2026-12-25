using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Macs;
using Org.BouncyCastle.Crypto.Parameters;

namespace KeePassXcProbe;

/// <summary>NaCl の crypto_box (X25519 + XSalsa20 + Poly1305)。試し用。</summary>
internal sealed class Box
{
    private readonly X25519PrivateKeyParameters _secret = new(RandomNumberGenerator.GetBytes(32));

    public byte[] PublicKey => _secret.GeneratePublicKey().GetEncoded();

    public byte[] Seal(byte[] plain, byte[] nonce, byte[] theirPublic) => Run(plain, nonce, theirPublic, open: false);

    public byte[] Open(byte[] sealedBytes, byte[] nonce, byte[] theirPublic) => Run(sealedBytes, nonce, theirPublic, open: true);

    private byte[] Run(byte[] input, byte[] nonce, byte[] theirPublic, bool open)
    {
        var agreement = new X25519Agreement();
        agreement.Init(_secret);
        var shared = new byte[32];
        agreement.CalculateAgreement(new X25519PublicKeyParameters(theirPublic), shared, 0);

        var salsa = new XSalsa20Engine();
        salsa.Init(true, new ParametersWithIV(new KeyParameter(HSalsa20(shared, new byte[16])), nonce));
        var macKey = new byte[32];
        salsa.ProcessBytes(new byte[32], 0, 32, macKey, 0);

        var body = open ? input[16..] : input;
        var output = new byte[body.Length];
        salsa.ProcessBytes(body, 0, body.Length, output, 0);

        var mac = new Poly1305();
        mac.Init(new KeyParameter(macKey));
        var cipher = open ? body : output;
        mac.BlockUpdate(cipher, 0, cipher.Length);
        var tag = new byte[16];
        mac.DoFinal(tag, 0);
        if (!open)
        {
            return [.. tag, .. output];
        }

        return CryptographicOperations.FixedTimeEquals(tag, input.AsSpan(0, 16)) ? output : throw new CryptographicException("MAC");
    }

    private static byte[] HSalsa20(byte[] key, byte[] input)
    {
        uint K(int i) => BinaryPrimitives.ReadUInt32LittleEndian(key.AsSpan(i * 4));
        uint N(int i) => BinaryPrimitives.ReadUInt32LittleEndian(input.AsSpan(i * 4));
        uint[] x =
        [
            0x61707865, K(0), K(1), K(2), K(3), 0x3320646e, N(0), N(1), N(2), N(3), 0x79622d32, K(4), K(5), K(6), K(7), 0x6b206574,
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
            Quarter(0, 4, 8, 12); Quarter(5, 9, 13, 1); Quarter(10, 14, 2, 6); Quarter(15, 3, 7, 11);
            Quarter(0, 1, 2, 3); Quarter(5, 6, 7, 4); Quarter(10, 11, 8, 9); Quarter(15, 12, 13, 14);
        }

        var result = new byte[32];
        int[] pick = [0, 5, 10, 15, 6, 7, 8, 9];
        for (var i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(i * 4), x[pick[i]]);
        }

        return result;
    }
}
