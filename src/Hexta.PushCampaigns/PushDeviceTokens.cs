using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace Hexta.PushCampaigns;

/// <summary>
/// The one canonical form of a browser's Web Push subscription as a device token, so the same browser is always the
/// same token whichever way it reached the application (a subscription object, the browser's own
/// <c>JSON.stringify(subscription)</c>, or a product's stored endpoint and keys).
/// </summary>
/// <remarks>
/// The canonical token is compact JSON with exactly these members, in this order:
/// <c>{"endpoint":"…","keys":{"p256dh":"…","auth":"…"}}</c>. The endpoint is the absolute https address in its
/// normalised form (<see cref="Uri.AbsoluteUri"/>: lower-case scheme and host, no default port); the keys are trimmed.
/// Other members such as <c>expirationTime</c> are dropped. Phone tokens are left as they are (trimmed).
/// </remarks>
public static class PushDeviceTokens
{
    /// <summary>The canonical token of a browser subscription.</summary>
    /// <param name="endpoint">The push service address (absolute, https).</param>
    /// <param name="p256dh">The browser's public key (<c>keys.p256dh</c>).</param>
    /// <param name="auth">The browser's authentication secret (<c>keys.auth</c>).</param>
    /// <returns>The token.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The endpoint is not an absolute https address, or a key is empty.</exception>
    public static string Browser(Uri endpoint, string p256dh, string auth)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(p256dh);
        ArgumentNullException.ThrowIfNull(auth);
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("The endpoint must be an absolute https address.", nameof(endpoint));
        }

        if (string.IsNullOrWhiteSpace(p256dh) || string.IsNullOrWhiteSpace(auth))
        {
            throw new ArgumentException("The subscription keys must not be empty.", string.IsNullOrWhiteSpace(p256dh) ? nameof(p256dh) : nameof(auth));
        }

        var buffer = new System.Buffers.ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("endpoint", endpoint.AbsoluteUri);
            writer.WriteStartObject("keys");
            writer.WriteString("p256dh", p256dh.Trim());
            writer.WriteString("auth", auth.Trim());
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>
    /// The canonical token of a browser subscription given as text, or null when the endpoint is not an absolute
    /// https address or a key is empty.
    /// </summary>
    /// <param name="endpoint">The push service address.</param>
    /// <param name="p256dh">The browser's public key.</param>
    /// <param name="auth">The browser's authentication secret.</param>
    /// <returns>The token, or null.</returns>
    public static string? TryBrowser(string? endpoint, string? p256dh, string? auth) =>
        Uri.TryCreate(endpoint?.Trim(), UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps
            && !string.IsNullOrWhiteSpace(p256dh) && !string.IsNullOrWhiteSpace(auth)
            ? Browser(address, p256dh, auth)
            : null;

    /// <summary>
    /// Reads a token that holds a browser subscription as JSON (<c>endpoint</c>, <c>keys.p256dh</c>,
    /// <c>keys.auth</c>; other members ignored) and gives its canonical form. Key sizes are not checked here (the
    /// Web Push provider does that when sending).
    /// </summary>
    /// <param name="token">The token.</param>
    /// <param name="canonical">The canonical token, when it is a subscription.</param>
    /// <returns>True when the token is a browser subscription.</returns>
    public static bool TryNormalizeBrowser([NotNullWhen(true)] string? token, [NotNullWhen(true)] out string? canonical)
    {
        canonical = null;
        var trimmed = token?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed[0] != '{' || trimmed.Length > 8192)
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(trimmed);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("endpoint", out var endpoint) || endpoint.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("keys", out var keys) || keys.ValueKind != JsonValueKind.Object
                || !keys.TryGetProperty("p256dh", out var p256dh) || p256dh.ValueKind != JsonValueKind.String
                || !keys.TryGetProperty("auth", out var auth) || auth.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            canonical = TryBrowser(endpoint.GetString(), p256dh.GetString(), auth.GetString());
            return canonical is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// The canonical form of any device token: a browser subscription in its canonical JSON, anything else trimmed.
    /// Use it wherever tokens are compared or stored.
    /// </summary>
    /// <param name="token">The token.</param>
    /// <returns>The canonical token.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="token"/> is null.</exception>
    public static string Normalize(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return TryNormalizeBrowser(token, out var canonical) ? canonical : token.Trim();
    }
}
