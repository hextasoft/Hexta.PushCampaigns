using System.Buffers;
using System.Text;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Firebase.Internal;

/// <summary>
/// Checks <see cref="FirebasePushOptions"/> at start-up: exactly one credential source, a key that parses, a file that
/// exists. Messages name the setting, never its value.
/// </summary>
internal sealed class FirebaseOptionsValidator(IEnumerable<ExternalFirebaseApp> externalApps)
    : IValidateOptions<FirebasePushOptions>
{
    private const string Prefix = "PushCampaigns:Firebase:";

    public ValidateOptionsResult Validate(string? name, FirebasePushOptions options)
    {
        var appCount = externalApps.Count();
        if (appCount > 1)
        {
            return ValidateOptionsResult.Fail("More than one FirebaseApp was passed to AddFirebase. Pass one.");
        }

        var sources = new List<string>();
        if (appCount == 1)
        {
            sources.Add("FirebaseApp");
        }

        if (options.Credential is not null)
        {
            sources.Add("Credential");
        }

        if (!string.IsNullOrWhiteSpace(options.CredentialJson))
        {
            sources.Add("CredentialJson");
        }

        if (!string.IsNullOrWhiteSpace(options.CredentialFile))
        {
            sources.Add("CredentialFile");
        }

        if (options.UseApplicationDefaultCredentials)
        {
            sources.Add("UseApplicationDefaultCredentials");
        }

        if (sources.Count == 0)
        {
            return ValidateOptionsResult.Fail(
                $"No Firebase credentials are configured. Set exactly one of {Prefix}CredentialJson, {Prefix}CredentialFile " +
                $"or {Prefix}UseApplicationDefaultCredentials, or pass a credential or FirebaseApp in code.");
        }

        if (sources.Count > 1)
        {
            return ValidateOptionsResult.Fail(
                $"More than one Firebase credential source is set ({string.Join(", ", sources)}). Set exactly one.");
        }

        if (sources[0] == "CredentialJson" && !IsServiceAccountKey(options.CredentialJson!))
        {
            return ValidateOptionsResult.Fail(
                $"{Prefix}CredentialJson is not a valid service-account key (expected the key's JSON, or base64 of it).");
        }

        if (sources[0] == "CredentialFile" && KeyFileProblem(options.CredentialFile!) is { } problem)
        {
            return ValidateOptionsResult.Fail($"The file named in {Prefix}CredentialFile {problem}");
        }

        return ValidateOptionsResult.Success;
    }

    private static string? KeyFileProblem(string path)
    {
        if (!File.Exists(path))
        {
            return "does not exist.";
        }

        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "can't be read. Check that the application's user may read it.";
        }

        // The app's google-services.json is the usual mix-up: it is valid JSON, but not a key.
        return IsServiceAccountKey(json, mayBeBase64: false)
            ? null
            : "is not a valid service-account key. Use the key from the Firebase console (Project settings, Service accounts), not the app's google-services.json.";
    }

    private static bool IsServiceAccountKey(string value, bool mayBeBase64 = true)
    {
        try
        {
            CredentialFactory.FromJson<ServiceAccountCredential>(mayBeBase64 ? FirebaseCredentials.DecodeJson(value) : value);
            return true;
        }
#pragma warning disable CA1031 // Any parse failure means "not a valid key"; the exception text may contain key material, so it is dropped.
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }
}

/// <summary>
/// Firebase Cloud Messaging limits, checked before sending so a bad message fails fast with a clear reason. Firebase
/// remains the final judge: anything it still rejects comes back as <see cref="PushErrorCategory.ProviderRejected"/>.
/// </summary>
internal sealed class FirebaseLimitsValidator : IPushNotificationValidator
{
    /// <summary>FCM payload limit for most messages.</summary>
    public const int MaxPayloadBytes = 4096;

    /// <summary>FCM payload limit for messages to topics (and topic conditions).</summary>
    public const int MaxTopicPayloadBytes = 2048;

    /// <summary>FCM keeps an undelivered message for at most four weeks.</summary>
    public static readonly TimeSpan MaxTimeToLive = TimeSpan.FromDays(28);

    /// <summary>APNs allows a collapse id of at most 64 bytes.</summary>
    public const int MaxCollapseKeyBytes = 64;

    // The Firebase Admin SDK's own topic check: ^[a-zA-Z0-9-_.~%]+$
    private static readonly SearchValues<char> TopicCharacters =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_.~%");

    public PushError? Validate(PushNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);

        if (notification.Target is TopicTarget topic)
        {
            var name = topic.Name.StartsWith("/topics/", StringComparison.Ordinal) ? topic.Name["/topics/".Length..] : topic.Name;
            if (name.Length == 0 || name.AsSpan().IndexOfAnyExcept(TopicCharacters) >= 0)
            {
                return Invalid("Firebase topic names may contain only letters, digits and - _ . ~ %.");
            }
        }

        foreach (var key in notification.Data.Keys)
        {
            if (IsReservedKey(key))
            {
                return Invalid("Firebase reserves the data keys \"from\", \"message_type\" and keys starting with \"google.\" or \"gcm.\".");
            }
        }

        if (notification.TimeToLive > MaxTimeToLive)
        {
            return Invalid("Firebase keeps messages for at most 4 weeks (time to live).");
        }

        if (notification.CollapseKey is { } collapseKey && Encoding.UTF8.GetByteCount(collapseKey) > MaxCollapseKeyBytes)
        {
            return Invalid("The collapse key must be at most 64 bytes (Apple's limit).");
        }

        var limit = notification.Target is TopicTarget or ConditionTarget ? MaxTopicPayloadBytes : MaxPayloadBytes;
        if (PayloadBytes(notification) > limit)
        {
            return Invalid($"The message is larger than Firebase allows ({limit} bytes for title, body, image and data).");
        }

        return null;
    }

    /// <summary>An estimate of the payload FCM counts: notification text and data keys and values, in UTF-8.</summary>
    internal static int PayloadBytes(PushNotification notification)
    {
        var total = Bytes(notification.Title) + Bytes(notification.Body) + Bytes(notification.ImageUrl?.AbsoluteUri);
        foreach (var (key, value) in notification.Data)
        {
            total += Bytes(key) + Bytes(value);
        }

        if (notification.Link is { } link)
        {
            total += Bytes(PushNotification.LinkDataKey) + Bytes(link.OriginalString);
        }

        return total;
    }

    private static int Bytes(string? text) => text is null ? 0 : Encoding.UTF8.GetByteCount(text);

    private static bool IsReservedKey(string key) =>
        key.Equals("from", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("message_type", StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("google.", StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("gcm.", StringComparison.OrdinalIgnoreCase);

    private static PushError Invalid(string message) => new(PushErrorCategory.InvalidRequest, message);
}
