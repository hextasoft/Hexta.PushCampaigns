using System.Buffers;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.WebPush.Internal;

/// <summary>
/// Checks <see cref="WebPushProviderOptions"/> at start-up: a contact subject, keys of the right size that belong
/// together, sane limits. Messages name the setting, never its value.
/// </summary>
internal sealed class WebPushOptionsValidator : IValidateOptions<WebPushProviderOptions>
{
    private const string Prefix = "PushCampaigns:WebPush:";

    public ValidateOptionsResult Validate(string? name, WebPushProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Subject))
        {
            failures.Add($"{Prefix}Subject is required: a mailto: address or an https: URL where push services can contact you.");
        }
        else if (!IsValidSubject(options.Subject))
        {
            failures.Add($"{Prefix}Subject must be a mailto: address or an absolute https: URL.");
        }

        if (string.IsNullOrWhiteSpace(options.PublicKey) || string.IsNullOrWhiteSpace(options.PrivateKey))
        {
            failures.Add(
                $"{Prefix}PublicKey and {Prefix}PrivateKey are required (URL-safe base64). Generate a pair once with " +
                "VapidKeyPair.Generate() and keep the private key in a secret store.");
        }
        else
        {
            using var key = VapidSigner.CreateKey(options.PublicKey, options.PrivateKey);
            if (key is null)
            {
                failures.Add(
                    $"{Prefix}PublicKey and {Prefix}PrivateKey are not a valid VAPID key pair (expected a 65-byte P-256 " +
                    "public key and its 32-byte private key, URL-safe base64, from the same pair).");
            }
        }

        if (options.DefaultTimeToLive < TimeSpan.Zero || options.DefaultTimeToLive > WebPushProviderOptions.MaxTimeToLive)
        {
            failures.Add($"{Prefix}DefaultTimeToLive must be between 0 and 28 days.");
        }

        if (options.DefaultUrgency is { } urgency && !Enum.IsDefined(urgency))
        {
            failures.Add($"{Prefix}DefaultUrgency must be VeryLow, Low, Normal or High.");
        }

        if (options.DefaultTopic is not null && !WebPushHeaders.IsValidTopic(options.DefaultTopic))
        {
            failures.Add($"{Prefix}DefaultTopic must be 1-32 characters from letters, digits, - and _.");
        }

        if (options.MaxConcurrentRequests is < 1 or > 64)
        {
            failures.Add($"{Prefix}MaxConcurrentRequests must be between 1 and 64.");
        }

        foreach (var host in options.AllowedEndpointHosts)
        {
            if (string.IsNullOrWhiteSpace(host) || Uri.CheckHostName(host.TrimStart('.')) == UriHostNameType.Unknown)
            {
                failures.Add($"{Prefix}AllowedEndpointHosts must contain host names only, such as fcm.googleapis.com.");
                break;
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsValidSubject(string subject) =>
        Uri.TryCreate(subject, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeMailto && subject.Length > "mailto:".Length));
}

/// <summary>
/// Web Push limits, checked before sending so a bad message fails fast with a clear reason (ADR 0012). The payload is
/// built and measured exactly, so a notification that passes always fits the 4,096-byte encrypted body.
/// </summary>
internal sealed class WebPushLimitsValidator : IPushNotificationValidator
{
    public PushError? Validate(PushNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);

        if (notification.Data.ContainsKey(WebPushPayload.ActionClickKey))
        {
            return Invalid("The data key \"onActionClick\" is reserved for the Web Push tap action.");
        }

        if (notification.Link is { } link && !IsWebLink(link))
        {
            return Invalid("Browsers can only open https links (http only on this computer for testing).");
        }

        var length = WebPushPayload.Build(notification).Length;
        if (length > WebPushEncryptor.MaxPlaintextLength)
        {
            return Invalid(
                $"The message is larger than Web Push allows ({WebPushEncryptor.MaxPlaintextLength} bytes of JSON for " +
                "title, body, image, icons and data).");
        }

        return null;
    }

    private static bool IsWebLink(Uri link) =>
        link.IsAbsoluteUri &&
        (link.Scheme == Uri.UriSchemeHttps || (link.Scheme == Uri.UriSchemeHttp && link.IsLoopback));

    private static PushError Invalid(string message) => new(PushErrorCategory.InvalidRequest, message);
}

/// <summary>RFC 8030 header rules.</summary>
internal static class WebPushHeaders
{
    public const int MaxTopicLength = 32;

    private static readonly SearchValues<char> TopicCharacters =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_");

    /// <summary>A Topic is at most 32 characters of the URL-safe base64 alphabet (RFC 8030 section 5.4).</summary>
    public static bool IsValidTopic(string? topic) =>
        !string.IsNullOrEmpty(topic) && topic.Length <= MaxTopicLength && topic.AsSpan().IndexOfAnyExcept(TopicCharacters) < 0;

    public static string Urgency(WebPushUrgency urgency) => urgency switch
    {
        WebPushUrgency.VeryLow => "very-low",
        WebPushUrgency.Low => "low",
        WebPushUrgency.High => "high",
        _ => "normal",
    };
}
