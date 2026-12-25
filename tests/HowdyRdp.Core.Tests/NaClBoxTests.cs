using System.Security.Cryptography;
using System.Text;
using HowdyRdp.Core.KeePassXc;

namespace HowdyRdp.Core.Tests;

/// <summary>KeePassXC との通信の暗号化。KeePassXC のテスト (tests/TestBrowser.cpp) にある鍵と文で、同じ結果になるか。</summary>
public class NaClBoxTests
{
    private static readonly byte[] ClientPublic = Convert.FromBase64String("UIIPObeoya1G8g1M5omgyoPR/j1mR1HlYHu0wHCgMhA=");
    private static readonly byte[] ServerSecret = Convert.FromBase64String("tbPQcghxfOgbmsnEqG2qMIj1W2+nh+lOJcNsHncaz1Q=");
    private static readonly byte[] Nonce = Convert.FromBase64String("zBKdvTjL5bgWaKMCTut/8soM/uoMrFoZ");
    private static readonly byte[] Message = Encoding.UTF8.GetBytes("{\n    \"action\": \"test-action\"\n}\n");
    private const string Sealed = "+zjtntnk4rGWSl/Ph7Vqip/swvgeupk4lNgHEm2OO3ujNr0OMz6eQtGwjtsj+/rP";

    [Fact]
    public void Seal_MatchesKeePassXc() =>
        Assert.Equal(Sealed, Convert.ToBase64String(new NaClBox(ServerSecret).Seal(Message, Nonce, ClientPublic)));

    [Fact]
    public void Open_MatchesKeePassXc() =>
        Assert.Equal(Message, new NaClBox(ServerSecret).Open(Convert.FromBase64String(Sealed), Nonce, ClientPublic));

    /// <summary>公開鍵の作り方。RFC 7748 の 6.1 にある Bob の鍵。</summary>
    [Fact]
    public void PublicKey_MatchesRfc7748() =>
        Assert.Equal(
            "DE9EDB7D7B7DC1B4D35B61C2ECE435373F8343C85B78674DADFC7E146F882B4F",
            Convert.ToHexString(new NaClBox(Convert.FromHexString("5DAB087E624A8A4B79E17F8B83800EE66F3BB1292618B6FD1C2F8B27FF88E0EB")).PublicKey));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(5000)]
    public void RoundTrip(int length)
    {
        var a = new NaClBox();
        var b = new NaClBox();
        var text = Encoding.UTF8.GetBytes(new string('x', length));

        Assert.Equal(text, b.Open(a.Seal(text, Nonce, b.PublicKey), Nonce, a.PublicKey));
    }

    [Fact]
    public void Open_RejectsAnyChange()
    {
        var a = new NaClBox();
        var b = new NaClBox();
        var box = a.Seal("password"u8.ToArray(), Nonce, b.PublicKey);
        for (var i = 0; i < box.Length; i++)
        {
            var changed = (byte[])box.Clone();
            changed[i] ^= 1;
            Assert.ThrowsAny<CryptographicException>(() => b.Open(changed, Nonce, a.PublicKey));
        }

        Assert.ThrowsAny<CryptographicException>(() => b.Open(box[..10], Nonce, a.PublicKey));
        Assert.ThrowsAny<CryptographicException>(() => new NaClBox().Open(box, Nonce, a.PublicKey));
    }
}
