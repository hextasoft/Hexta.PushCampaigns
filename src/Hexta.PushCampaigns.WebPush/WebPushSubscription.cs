using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Hexta.PushCampaigns.WebPush.Internal;

namespace Hexta.PushCampaigns.WebPush;

/// <summary>
/// A browser's push subscription: the push service endpoint and the browser's keys. The provider takes it as a device
/// token in the browser's own JSON form (<see cref="ToToken"/>), so it fits <see cref="PushTarget.Device(string)"/> and
/// <see cref="PushTarget.Devices"/> and comes back unchanged as <see cref="PushDelivery.Recipient"/>.
/// </summary>
/// <remarks><see cref="ToString"/> never prints the endpoint or keys.</remarks>
public sealed record WebPushSubscription
{
    /// <summary>Creates a subscription from its three parts, as a browser's <c>PushSubscription.toJSON()</c> gives them.</summary>
    /// <param name="endpoint">The push service URL for this browser.</param>
    /// <param name="p256dh">The browser's P-256 public key (<c>keys.p256dh</c>), URL-safe base64.</param>
    /// <param name="auth">The browser's 16-byte authentication secret (<c>keys.auth</c>), URL-safe base64.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public WebPushSubscription(Uri endpoint, string p256dh, string auth)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(p256dh);
        ArgumentNullException.ThrowIfNull(auth);
        Endpoint = endpoint;
        P256dh = p256dh;
        Auth = auth;
    }

    /// <summary>The push service URL for this browser.</summary>
    public Uri Endpoint { get; }

    /// <summary>The browser's P-256 public key, URL-safe base64 (65 bytes decoded).</summary>
    public string P256dh { get; }

    /// <summary>The browser's authentication secret, URL-safe base64 (16 bytes decoded).</summary>
    public string Auth { get; }

    /// <summary>
    /// The device token for this subscription: compact JSON, the same as the browser's
    /// <c>JSON.stringify(subscription)</c> without <c>expirationTime</c>:
    /// <c>{"endpoint":"…","keys":{"p256dh":"…","auth":"…"}}</c>.
    /// </summary>
    /// <returns>The token.</returns>
    public string ToToken()
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("endpoint", Endpoint.OriginalString);
            writer.WriteStartObject("keys");
            writer.WriteString("p256dh", P256dh);
            writer.WriteString("auth", Auth);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>
    /// Reads a device token: the subscription JSON a browser gives (<c>endpoint</c> and <c>keys.p256dh</c>,
    /// <c>keys.auth</c>; other members are ignored). Checks the shape, the absolute https endpoint and the key sizes.
    /// </summary>
    /// <param name="token">The token.</param>
    /// <param name="subscription">The subscription, when the token is valid.</param>
    /// <returns>True when the token is a valid subscription.</returns>
    public static bool TryParse([NotNullWhen(true)] string? token, [NotNullWhen(true)] out WebPushSubscription? subscription)
    {
        subscription = null;
        if (string.IsNullOrEmpty(token) || token.Length > 4096 || token[0] != '{')
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(token);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("endpoint", out var endpointElement) || endpointElement.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("keys", out var keys) || keys.ValueKind != JsonValueKind.Object ||
                !keys.TryGetProperty("p256dh", out var p256dhElement) || p256dhElement.ValueKind != JsonValueKind.String ||
                !keys.TryGetProperty("auth", out var authElement) || authElement.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            if (!Uri.TryCreate(endpointElement.GetString(), UriKind.Absolute, out var endpoint) ||
                endpoint.Scheme != Uri.UriSchemeHttps)
            {
                return false;
            }

            var p256dh = p256dhElement.GetString()!;
            var auth = authElement.GetString()!;
            if (!Base64Url.TryDecode(p256dh, out var publicKey) || publicKey.Length != 65 || publicKey[0] != 0x04 ||
                !Base64Url.TryDecode(auth, out var secret) || secret.Length != 16)
            {
                return false;
            }

            subscription = new WebPushSubscription(endpoint, p256dh, auth);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Reads a device token; see <see cref="TryParse"/>.</summary>
    /// <param name="token">The token.</param>
    /// <returns>The subscription.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="token"/> is null.</exception>
    /// <exception cref="FormatException">The token is not a valid subscription. The message never includes it.</exception>
    public static WebPushSubscription Parse(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return TryParse(token, out var subscription)
            ? subscription
            : throw new FormatException("The token is not a valid Web Push subscription (endpoint and keys.p256dh, keys.auth).");
    }

    /// <summary>Returns "WebPushSubscription". The endpoint and keys are never included.</summary>
    /// <returns>"WebPushSubscription".</returns>
    public override string ToString() => "WebPushSubscription";
}
