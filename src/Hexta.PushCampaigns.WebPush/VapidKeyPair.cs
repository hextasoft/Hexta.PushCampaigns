using System.Security.Cryptography;
using Hexta.PushCampaigns.WebPush.Internal;

namespace Hexta.PushCampaigns.WebPush;

/// <summary>
/// A VAPID key pair (P-256) in the URL-safe base64 form <see cref="WebPushProviderOptions"/> and browsers use. Generate
/// one once per application, keep the private key in a secret store, and give the public key to the web page that
/// subscribes (<c>applicationServerKey</c>). Changing keys invalidates every existing subscription.
/// </summary>
public sealed class VapidKeyPair
{
    private VapidKeyPair(string publicKey, string privateKey)
    {
        PublicKey = publicKey;
        PrivateKey = privateKey;
    }

    /// <summary>The public key: an uncompressed P-256 point (65 bytes), URL-safe base64 without padding.</summary>
    public string PublicKey { get; }

    /// <summary>The private key: the P-256 scalar (32 bytes), URL-safe base64 without padding. A secret.</summary>
    public string PrivateKey { get; }

    /// <summary>Creates a new random key pair.</summary>
    /// <returns>The key pair.</returns>
    public static VapidKeyPair Generate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var parameters = key.ExportParameters(includePrivateParameters: true);
        try
        {
            return new VapidKeyPair(
                Base64Url.Encode(EcKeys.ToUncompressedPoint(parameters.Q)),
                Base64Url.Encode(EcKeys.FixedLength(parameters.D!)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(parameters.D);
        }
    }

    /// <summary>Returns "VapidKeyPair" and the public key. The private key is never included.</summary>
    /// <returns>A description without the private key.</returns>
    public override string ToString() => $"VapidKeyPair (public key: {PublicKey})";
}
