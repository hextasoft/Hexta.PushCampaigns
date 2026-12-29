using System.Globalization;

namespace Hexta.PushCampaigns.Images.Internal;

/// <summary>
/// What the object-storage picture stores share: how keys are made, which keys belong to the store, public addresses
/// and the settings checks. Compiled into each package, so they need no package of their own.
/// </summary>
internal static class ImageStoreRules
{
    public const string DefaultKeyPrefix = "push-campaigns";

    /// <summary>The longest a signed address may live: S3 and Azure user delegation keys both stop at 7 days.</summary>
    public const int MaxSignedUrlDays = 7;

    /// <summary>Pictures never change under a key, so phones and CDNs may keep them.</summary>
    public const string CacheControl = "public, max-age=31536000, immutable";

    // Leaves room for "/yyyy/MM/", a GUID and the extension within the 200 characters a key may have.
    private const int MaxPrefixLength = 100;

    /// <summary>A unique key: "{prefix}/yyyy/MM/{guid}{extension}". Never made from campaign text.</summary>
    public static string NewKey(string prefix, string extension, DateTimeOffset now)
    {
        var safe = extension is ".jpg" or ".png" or ".webp" ? extension : ".bin";
        return string.Create(CultureInfo.InvariantCulture, $"{prefix.Trim('/')}/{now.UtcDateTime:yyyy}/{now.UtcDateTime:MM}/{Guid.NewGuid():N}{safe}");
    }

    /// <summary>
    /// True when the key is in the store's own folder. Keys come back from the campaign editor, so an address is signed
    /// only for these; otherwise an editor could get a public link to any private file in the same storage.
    /// </summary>
    public static bool IsOwnKey(string prefix, string key) =>
        key.StartsWith(prefix.Trim('/') + "/", StringComparison.Ordinal);

    public static Uri PublicUrl(Uri publicBaseUrl, string key)
    {
        var address = publicBaseUrl.AbsoluteUri;
        return new Uri(address.EndsWith('/') ? address + key : address + "/" + key);
    }

    /// <summary>The settings both stores have. Messages name the setting, never its value.</summary>
    public static void Check(List<string> failures, string section, Uri? publicBaseUrl, string? keyPrefix, int signedUrlDays, Func<string, bool> isValidKey)
    {
        if (publicBaseUrl is not null
            && (!publicBaseUrl.IsAbsoluteUri || publicBaseUrl.Scheme != Uri.UriSchemeHttps
                || publicBaseUrl.Query.Length > 0 || publicBaseUrl.Fragment.Length > 0))
        {
            failures.Add($"{section}:PublicBaseUrl must be an absolute https address without a query, such as \"https://cdn.example.com/\".");
        }

        var prefix = keyPrefix?.Trim('/');
        if (string.IsNullOrEmpty(prefix) || prefix.Length > MaxPrefixLength || !isValidKey(prefix))
        {
            failures.Add($"{section}:KeyPrefix must be a folder name of 1 to {MaxPrefixLength} letters, digits and / _ - . characters, such as \"{DefaultKeyPrefix}\".");
        }

        if (signedUrlDays is < 1 or > MaxSignedUrlDays)
        {
            failures.Add($"{section}:SignedUrlDays must be between 1 and {MaxSignedUrlDays}.");
        }
    }
}
