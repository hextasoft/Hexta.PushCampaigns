using System.Security.Cryptography;
using System.Text;
using Hexta.PushCampaigns.WebPush.Internal;

namespace Hexta.PushCampaigns.WebPush.Tests;

public sealed class EncryptionTests
{
    // RFC 8291 Appendix A (https://www.rfc-editor.org/rfc/rfc8291#appendix-A).
    private const string Plaintext = "V2hlbiBJIGdyb3cgdXAsIEkgd2FudCB0byBiZSBhIHdhdGVybWVsb24";
    private const string ApplicationServerPublic = "BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8";
    private const string ApplicationServerPrivate = "yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw";
    private const string UserAgentPublic = "BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4";
    private const string UserAgentPrivate = "q1dXpw3UpT5VOmu_cf_v6ih07Aems3njxI-JWgLcM94";
    private const string AuthSecret = "BTBZMqHH6r4Tts7J_aSIgg";
    private const string Salt = "DGv6ra1nlYgDCS1FRnbzlw";
    private const string Header = "DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8";
    private const string Ciphertext = "8pfeW0KbunFT06SuDKoJH9Ql87S1QUrdirN6GcG7sFz1y1sqLgVi1VhjVkHsUoEsbI_0LpXMuGvnzQ";

    private static byte[] Decode(string value) =>
        Base64Url.TryDecode(value, out var bytes) ? bytes : throw new FormatException(value);

    private static ECDiffieHellman Key(string publicKey, string privateKey) => ECDiffieHellman.Create(new ECParameters
    {
        Curve = ECCurve.NamedCurves.nistP256,
        Q = EcKeys.FromUncompressedPoint(Decode(publicKey)),
        D = Decode(privateKey),
    });

    [Fact]
    public void Encrypts_the_rfc_8291_test_vector_byte_for_byte()
    {
        using var applicationServerKey = Key(ApplicationServerPublic, ApplicationServerPrivate);

        var body = WebPushEncryptor.Encrypt(
            Decode(Plaintext), Decode(UserAgentPublic), Decode(AuthSecret), applicationServerKey, Decode(Salt));

        Assert.Equal(Header + Ciphertext, Base64Url.Encode(body.AsSpan(0, 86)) + Base64Url.Encode(body.AsSpan(86)));
        Assert.Equal(Decode(Header), body[..86]);
        Assert.Equal(Decode(Ciphertext), body[86..]);
    }

    [Fact]
    public void The_test_decryptor_reads_the_rfc_8291_test_vector()
    {
        using var userAgentKey = Key(UserAgentPublic, UserAgentPrivate);

        var plaintext = TestDecryptor.Decrypt([.. Decode(Header), .. Decode(Ciphertext)], userAgentKey, Decode(AuthSecret));

        Assert.Equal("When I grow up, I want to be a watermelon", Encoding.UTF8.GetString(plaintext));
    }

    [Fact]
    public void Round_trips_with_a_fresh_key_and_salt_every_time()
    {
        using var browser = new TestBrowser();
        var message = Encoding.UTF8.GetBytes("""{"notification":{"title":"புதிய மாம்பழம் வந்துவிட்டது"}}""");
        var publicKey = Decode(browser.Subscription.P256dh);

        var first = WebPushEncryptor.Encrypt(message, publicKey, browser.AuthSecret);
        var second = WebPushEncryptor.Encrypt(message, publicKey, browser.AuthSecret);

        Assert.Equal(message, browser.Decrypt(first));
        Assert.Equal(message, browser.Decrypt(second));
        Assert.NotEqual(first[..16], second[..16]);   // salt
        Assert.NotEqual(first[21..86], second[21..86]); // ephemeral public key
        Assert.Equal(86 + message.Length + 1 + 16, first.Length);
    }

    [Fact]
    public void The_largest_payload_fills_exactly_4096_bytes_and_one_more_byte_is_refused()
    {
        using var browser = new TestBrowser();
        var publicKey = Decode(browser.Subscription.P256dh);

        var body = WebPushEncryptor.Encrypt(new byte[WebPushEncryptor.MaxPlaintextLength], publicKey, browser.AuthSecret);

        Assert.Equal(3993, WebPushEncryptor.MaxPlaintextLength);
        Assert.Equal(4096, body.Length);
        Assert.Throws<ArgumentException>(() =>
            WebPushEncryptor.Encrypt(new byte[WebPushEncryptor.MaxPlaintextLength + 1], publicKey, browser.AuthSecret));
    }

    [Fact]
    public void Rejects_a_browser_key_that_is_not_on_the_curve_and_a_short_auth_secret()
    {
        using var browser = new TestBrowser();
        var notOnCurve = new byte[65];
        notOnCurve[0] = 0x04;
        notOnCurve[64] = 1;

        Assert.ThrowsAny<CryptographicException>(() => WebPushEncryptor.Encrypt([1, 2, 3], notOnCurve, browser.AuthSecret));
        Assert.ThrowsAny<CryptographicException>(() =>
            WebPushEncryptor.Encrypt([1, 2, 3], Decode(browser.Subscription.P256dh), new byte[15]));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("a", false)]
    [InlineData("AQ", true)]
    [InlineData("AQ==", true)]
    [InlineData("-_-_", true)]
    [InlineData("+/+/", true)]
    [InlineData("not base64!", false)]
    public void Decodes_url_safe_base64(string text, bool valid)
    {
        Assert.Equal(valid, Base64Url.TryDecode(text, out _));
    }
}
