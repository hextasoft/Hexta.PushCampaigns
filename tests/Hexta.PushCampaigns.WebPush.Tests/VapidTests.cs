using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hexta.PushCampaigns.WebPush.Internal;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.WebPush.Tests;

public sealed class VapidTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 4, 30, 0, TimeSpan.Zero);

    private static VapidSigner Signer(TimeProvider? timeProvider = null, string subject = "mailto:push@example.com") =>
        new(Options.Create(new WebPushProviderOptions
        {
            Subject = subject,
            PublicKey = TestHost.Keys.PublicKey,
            PrivateKey = TestHost.Keys.PrivateKey,
        }), timeProvider ?? new ManualTimeProvider(Start));

    private static byte[] Decode(string value) =>
        Base64Url.TryDecode(value, out var bytes) ? bytes : throw new FormatException(value);

    private static (string Token, string Key) Split(string header)
    {
        Assert.StartsWith("vapid t=", header, StringComparison.Ordinal);
        var parts = header["vapid ".Length..].Split(", ");
        Assert.Equal(2, parts.Length);
        Assert.StartsWith("k=", parts[1], StringComparison.Ordinal);
        return (parts[0]["t=".Length..], parts[1]["k=".Length..]);
    }

    [Fact]
    public void Header_has_an_es256_jwt_for_the_endpoint_origin_and_the_public_key()
    {
        using var signer = Signer();

        var (token, key) = Split(signer.AuthorizationFor(new Uri("https://fcm.googleapis.com:443/fcm/send/abc?x=1")));

        Assert.Equal(TestHost.Keys.PublicKey, key);
        var segments = token.Split('.');
        Assert.Equal(3, segments.Length);

        using var header = JsonDocument.Parse(Decode(segments[0]));
        Assert.Equal("JWT", header.RootElement.GetProperty("typ").GetString());
        Assert.Equal("ES256", header.RootElement.GetProperty("alg").GetString());

        using var claims = JsonDocument.Parse(Decode(segments[1]));
        Assert.Equal("https://fcm.googleapis.com", claims.RootElement.GetProperty("aud").GetString());
        Assert.Equal("mailto:push@example.com", claims.RootElement.GetProperty("sub").GetString());
        Assert.Equal((Start + TimeSpan.FromHours(12)).ToUnixTimeSeconds(), claims.RootElement.GetProperty("exp").GetInt64());
        Assert.DoesNotContain('=', token);
    }

    [Fact]
    public void Signature_verifies_with_the_public_key_and_fails_for_a_changed_token()
    {
        using var signer = Signer();
        var (token, _) = Split(signer.AuthorizationFor(new Uri("https://updates.push.services.mozilla.com/wpush/v2/abc")));
        var segments = token.Split('.');
        var signature = Decode(segments[2]);

        using var verifier = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = EcKeys.FromUncompressedPoint(Decode(TestHost.Keys.PublicKey)),
        });

        Assert.Equal(64, signature.Length); // r || s, as JWS requires (not DER)
        Assert.True(verifier.VerifyData(Encoding.ASCII.GetBytes(segments[0] + "." + segments[1]), signature, HashAlgorithmName.SHA256));
        Assert.False(verifier.VerifyData(Encoding.ASCII.GetBytes(segments[0] + "." + segments[1] + "x"), signature, HashAlgorithmName.SHA256));
    }

    [Fact]
    public void Ports_other_than_443_are_part_of_the_audience()
    {
        using var signer = Signer();

        var (token, _) = Split(signer.AuthorizationFor(new Uri("https://push.example.com:8443/send/1")));

        using var claims = JsonDocument.Parse(Decode(token.Split('.')[1]));
        Assert.Equal("https://push.example.com:8443", claims.RootElement.GetProperty("aud").GetString());
    }

    [Fact]
    public void Tokens_are_reused_per_origin_and_renewed_an_hour_before_expiry()
    {
        var clock = new ManualTimeProvider(Start);
        using var signer = Signer(clock);
        var google = new Uri("https://fcm.googleapis.com/fcm/send/a");

        var first = signer.AuthorizationFor(google);
        var sameOriginOtherSubscription = signer.AuthorizationFor(new Uri("https://fcm.googleapis.com/fcm/send/b"));
        var otherOrigin = signer.AuthorizationFor(new Uri("https://web.push.apple.com/abc"));

        clock.Now = Start + TimeSpan.FromHours(10.9);
        var stillCached = signer.AuthorizationFor(google);
        clock.Now = Start + TimeSpan.FromHours(11.1);
        var renewed = signer.AuthorizationFor(google);

        Assert.Same(first, sameOriginOtherSubscription);
        Assert.NotEqual(first, otherOrigin);
        Assert.Same(first, stillCached);
        Assert.NotEqual(first, renewed);
    }

    [Fact]
    public void Generated_key_pairs_are_valid_and_different()
    {
        var first = VapidKeyPair.Generate();
        var second = VapidKeyPair.Generate();

        Assert.Equal(65, Decode(first.PublicKey).Length);
        Assert.Equal(0x04, Decode(first.PublicKey)[0]);
        Assert.Equal(32, Decode(first.PrivateKey).Length);
        Assert.NotEqual(first.PublicKey, second.PublicKey);
        using var key = VapidSigner.CreateKey(first.PublicKey, first.PrivateKey);
        Assert.NotNull(key);
        Assert.DoesNotContain(first.PrivateKey, first.ToString(), StringComparison.Ordinal);
        Assert.Contains(first.PublicKey, first.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Keys_from_different_pairs_or_of_the_wrong_size_are_refused()
    {
        var first = VapidKeyPair.Generate();
        var second = VapidKeyPair.Generate();

        Assert.Null(VapidSigner.CreateKey(first.PublicKey, second.PrivateKey));
        Assert.Null(VapidSigner.CreateKey(first.PublicKey, first.PublicKey));
        Assert.Null(VapidSigner.CreateKey(first.PrivateKey, first.PrivateKey));
        Assert.Null(VapidSigner.CreateKey("not a key", first.PrivateKey));
        Assert.Null(VapidSigner.CreateKey(null, null));
    }
}
