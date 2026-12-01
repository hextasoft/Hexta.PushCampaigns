using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.WebPush.Internal;

/// <summary>
/// Makes the VAPID <c>Authorization</c> header (RFC 8292): an ES256 JWT for the push service's origin, cached per
/// origin until an hour before it expires. Owns the private key; disposed with the container.
/// </summary>
internal sealed class VapidSigner : IDisposable
{
    /// <summary>How long a token is valid. RFC 8292 allows at most 24 hours.</summary>
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(12);

    /// <summary>A cached token is replaced when less than this is left.</summary>
    public static readonly TimeSpan RenewBefore = TimeSpan.FromHours(1);

    /// <summary>Push services are few; the cache is cleared if it ever grows past this.</summary>
    public const int MaxCachedOrigins = 64;

    private static readonly string JwtHeader = Base64Url.Encode("""{"typ":"JWT","alg":"ES256"}"""u8);

    private readonly ECDsa _key;
    private readonly string _publicKey;
    private readonly string _subject;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, CachedHeader> _cache = new(StringComparer.Ordinal);

    public VapidSigner(IOptions<WebPushProviderOptions> options, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        var value = options.Value;
        _key = CreateKey(value.PublicKey, value.PrivateKey)
            ?? throw new InvalidOperationException("The VAPID keys in PushCampaigns:WebPush are not valid.");
        _publicKey = value.PublicKey!;
        _subject = value.Subject!;
        _timeProvider = timeProvider;
    }

    /// <summary>The header value for a request to <paramref name="endpoint"/>: <c>vapid t=&lt;jwt&gt;, k=&lt;public key&gt;</c>.</summary>
    public string AuthorizationFor(Uri endpoint)
    {
        var audience = endpoint.GetLeftPart(UriPartial.Authority);
        var now = _timeProvider.GetUtcNow();
        if (_cache.TryGetValue(audience, out var cached) && cached.ExpiresAt - now > RenewBefore)
        {
            return cached.Value;
        }

        if (_cache.Count >= MaxCachedOrigins)
        {
            _cache.Clear();
        }

        var expiresAt = now + TokenLifetime;
        var header = $"vapid t={CreateToken(audience, expiresAt)}, k={_publicKey}";
        _cache[audience] = new CachedHeader(header, expiresAt);
        return header;
    }

    internal string CreateToken(string audience, DateTimeOffset expiresAt)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("aud", audience);
            writer.WriteNumber("exp", expiresAt.ToUnixTimeSeconds());
            writer.WriteString("sub", _subject);
            writer.WriteEndObject();
        }

        var signingInput = JwtHeader + "." + Base64Url.Encode(buffer.WrittenSpan);

        // The default signature format of ECDsa.SignData is IEEE P1363 (r || s, 64 bytes), which JWS ES256 requires.
        var signature = _key.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256);
        return signingInput + "." + Base64Url.Encode(signature);
    }

    /// <summary>
    /// Imports the key pair and checks the two halves belong together (a signature made with the private key verifies
    /// with the public key). Returns null when anything is wrong; never says what the keys are.
    /// </summary>
    internal static ECDsa? CreateKey(string? publicKey, string? privateKey)
    {
        if (!Base64Url.TryDecode(publicKey, out var publicBytes) || publicBytes.Length != EcKeys.PublicKeyLength ||
            publicBytes[0] != 0x04 ||
            !Base64Url.TryDecode(privateKey, out var privateBytes) || privateBytes.Length != EcKeys.PrivateKeyLength)
        {
            return null;
        }

        ECDsa? key = null;
        try
        {
            var point = EcKeys.FromUncompressedPoint(publicBytes);
            key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = point, D = privateBytes });
            using var verifier = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = point });
            var probe = "vapid key check"u8.ToArray();
            if (!verifier.VerifyData(probe, key.SignData(probe, HashAlgorithmName.SHA256), HashAlgorithmName.SHA256))
            {
                key.Dispose();
                return null;
            }

            return key;
        }
        catch (CryptographicException)
        {
            key?.Dispose();
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(privateBytes);
        }
    }

    public void Dispose() => _key.Dispose();

    private sealed record CachedHeader(string Value, DateTimeOffset ExpiresAt);
}
