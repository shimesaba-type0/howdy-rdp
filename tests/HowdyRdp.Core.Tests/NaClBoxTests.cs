using System.Security.Cryptography;
using System.Text;
using HowdyRdp.Core.KeePassXc;

namespace HowdyRdp.Core.Tests;

/// <summary>KeePassXC との通信の暗号化。NaCl の資料 (Cryptography in NaCl) にある例と同じ結果になるか。</summary>
public class NaClBoxTests
{
    private static readonly byte[] AliceSecret = Convert.FromHexString("77076d0a7318a57d3c16c17251b26645df4c2f92ebc0992ac177fba51db92c2a");
    private static readonly byte[] BobSecret = Convert.FromHexString("5dab087e624a8a4b79e17f8b83800ee66f3bb1292618b6fd1c2f8b27ff88e0eb");
    private static readonly byte[] BobPublic = Convert.FromHexString("de9edb7d7b7dc1b4d35b61c2ece435373f8343c85b78674dadfc7e146f882b4f");
    private static readonly byte[] Nonce = Convert.FromHexString("69696ee955b62b73cd62bda875fc73d68219e0036b7a0b37");

    private static readonly byte[] Message = Convert.FromHexString(
        "be075fc53c81f2d5cf141316ebeb0c7b5228c52a4c62cbd44b66849b64244ffce5ecbaaf33bd751a1ac728d45e6c61296cdc3c01233561f41db66cce314adb31" +
        "0e3be8250c46f06dceea3a7fa1348057e2f6556ad6b1318a024a838f21af1fde048977eb48f59ffd4924ca1c60902e52f0a089bc76897040e082f93776384864" +
        "5e0705");

    private static readonly byte[] Sealed = Convert.FromHexString(
        "f3ffc7703f9400e52a7dfb4b3d3305d98e993b9f48681273c29650ba32fc76ce48332ea7164d96a4476fb8c531a1186ac0dfc17c98dce87b4da7f011ec48c972" +
        "71d2c20f9b928fe2270d6fb863d51738b48eeee314a7cc8ab932164548e526ae90224368517acfeabd6bb3732bc0e9da99832b61ca01b6de56244a9e88d5f9b3" +
        "7973f622a43d14a6599b1f654cb45a74e355a5");

    [Fact]
    public void Seal_MatchesTheNaClExample()
    {
        var alice = new NaClBox(AliceSecret);

        Assert.Equal(Convert.ToHexString(Sealed), Convert.ToHexString(alice.Seal(Message, Nonce, BobPublic)));
    }

    [Fact]
    public void Open_MatchesTheNaClExample()
    {
        var bob = new NaClBox(BobSecret);

        Assert.Equal(Convert.ToHexString(BobPublic), Convert.ToHexString(bob.PublicKey));
        Assert.Equal(Convert.ToHexString(Message), Convert.ToHexString(bob.Open(Sealed, Nonce, new NaClBox(AliceSecret).PublicKey)));
    }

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
