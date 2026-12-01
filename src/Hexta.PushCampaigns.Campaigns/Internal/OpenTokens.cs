using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>
/// Signs and checks the open token carried in every campaign push: campaign id, expiry and recipient id, signed with
/// HMAC-SHA256. Format: base64url(payload) "." base64url(signature), where payload is the campaign id (16 bytes), the
/// expiry in Unix seconds (8 bytes, big-endian) and the recipient id in UTF-8. The key is never logged or returned.
/// </summary>
internal sealed class OpenTokens
{
    /// <summary>The shortest key accepted.</summary>
    public const int MinKeyLength = 32;

    /// <summary>Longer tokens are refused before any work (a recipient id of up to about 600 bytes fits).</summary>
    private const int MaxTokenLength = 1024;

    private const int HeaderLength = 16 + 8;

    private readonly byte[] _key;
    private readonly TimeSpan _lifetime;

    public OpenTokens(CampaignOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Validation guarantees a key; an empty one here only happens with validation turned off, and then no token
        // can be checked (every check fails) rather than all being signed with a guessable key.
        var key = options.Endpoints?.OpenTokenKey?.Trim();
        _key = string.IsNullOrEmpty(key) ? [] : Encoding.UTF8.GetBytes(key);
        _lifetime = TimeSpan.FromDays(Math.Max(1, options.Endpoints?.OpenTokenDays ?? 30));
    }

    /// <summary>A token for a recipient of a campaign, valid from <paramref name="now"/> for the configured days.</summary>
    public string Create(Guid campaignId, string recipientId, DateTimeOffset now)
    {
        var recipient = Encoding.UTF8.GetBytes(recipientId);
        var payload = new byte[HeaderLength + recipient.Length];
        campaignId.TryWriteBytes(payload.AsSpan(0, 16));
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(16, 8), (now + _lifetime).ToUnixTimeSeconds());
        recipient.CopyTo(payload.AsSpan(HeaderLength));
        return Base64Url(payload) + "." + Base64Url(Sign(payload));
    }

    /// <summary>Reads a token: false when it is malformed, wrongly signed or expired.</summary>
    public bool TryRead(string? token, DateTimeOffset now, out Guid campaignId, out string recipientId)
    {
        campaignId = Guid.Empty;
        recipientId = string.Empty;
        if (_key.Length == 0 || string.IsNullOrEmpty(token) || token.Length > MaxTokenLength)
        {
            return false;
        }

        var dot = token.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0 || dot == token.Length - 1
            || !TryFromBase64Url(token[..dot], out var payload)
            || !TryFromBase64Url(token[(dot + 1)..], out var signature)
            || payload.Length <= HeaderLength
            || !CryptographicOperations.FixedTimeEquals(signature, Sign(payload)))
        {
            return false;
        }

        var expires = BinaryPrimitives.ReadInt64BigEndian(payload.AsSpan(16, 8));
        if (now.ToUnixTimeSeconds() > expires)
        {
            return false;
        }

        campaignId = new Guid(payload.AsSpan(0, 16));
        recipientId = Encoding.UTF8.GetString(payload.AsSpan(HeaderLength));
        return true;
    }

    private byte[] Sign(byte[] payload) => HMACSHA256.HashData(_key, payload);

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool TryFromBase64Url(string text, out byte[] bytes)
    {
        var base64 = text.Replace('-', '+').Replace('_', '/');
        base64 += (base64.Length % 4) switch
        {
            2 => "==",
            3 => "=",
            _ => string.Empty,
        };

        bytes = new byte[base64.Length];
        if (Convert.TryFromBase64String(base64, bytes, out var written))
        {
            bytes = bytes[..written];
            return true;
        }

        bytes = [];
        return false;
    }
}
