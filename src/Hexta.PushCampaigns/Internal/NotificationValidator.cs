using System.Buffers;

namespace Hexta.PushCampaigns.Internal;

/// <summary>
/// Provider-neutral checks on a notification, run before the provider's and the application's own validators.
/// Device tokens are checked one by one elsewhere (<see cref="TokenRules"/>), so one bad token does not stop a list.
/// </summary>
internal static class NotificationValidator
{
    private static readonly SearchValues<char> HexDigits =
        SearchValues.Create("0123456789abcdefABCDEF");

    public static PushError? Validate(PushNotification notification, PushCampaignsOptions options)
    {
        return ValidateTarget(notification.Target, options)
            ?? ValidateContent(notification)
            ?? ValidateData(notification)
            ?? ValidateDelivery(notification)
            ?? ValidatePlatforms(notification);
    }

    private static PushError? ValidateTarget(PushTarget target, PushCampaignsOptions options) => target switch
    {
        DeviceListTarget { Tokens.Count: 0 } => Invalid("The device list is empty."),
        DeviceListTarget list when list.Tokens.Count > options.MaxDevicesPerSend =>
            Invalid($"The device list has more than {options.MaxDevicesPerSend} tokens (MaxDevicesPerSend)."),
        TopicTarget topic when string.IsNullOrWhiteSpace(topic.Name) => Invalid("The topic name is empty."),
        TopicTarget topic when HasWhiteSpaceOrControl(topic.Name) =>
            Invalid("The topic name contains spaces or control characters."),
        ConditionTarget condition when string.IsNullOrWhiteSpace(condition.Expression) =>
            Invalid("The condition is empty."),
        _ => null,
    };

    private static PushError? ValidateContent(PushNotification notification)
    {
        if (notification.IsDataOnly && notification.Data.Count == 0)
        {
            return Invalid("The notification has no title, body, image or data.");
        }

        if (notification.ImageUrl is not null && !IsAbsoluteHttps(notification.ImageUrl))
        {
            return Invalid("The image URL must be an absolute https address.");
        }

        if (notification.Link is not null && !IsSafeLink(notification.Link))
        {
            return Invalid("The link must be an absolute https address or an app link (not javascript, data or file).");
        }

        return null;
    }

    private static PushError? ValidateData(PushNotification notification)
    {
        foreach (var (key, value) in notification.Data)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return Invalid("A data key is empty.");
            }

            if (value is null)
            {
                return Invalid("A data value is null. Data values must be strings; use an empty string for no value.");
            }
        }

        if (notification.Link is not null && notification.Data.ContainsKey(PushNotification.LinkDataKey))
        {
            return Invalid("The data key \"link\" is reserved when Link is set. Remove it from Data or leave Link empty.");
        }

        return null;
    }

    private static PushError? ValidateDelivery(PushNotification notification)
    {
        if (notification.Priority is { } priority && !Enum.IsDefined(priority))
        {
            return Invalid("The priority is not a known value.");
        }

        if (notification.TimeToLive < TimeSpan.Zero)
        {
            return Invalid("The time to live must not be negative.");
        }

        if (notification.Sound is not null && string.IsNullOrWhiteSpace(notification.Sound))
        {
            return Invalid("The sound is empty. Use null for no sound, or \"default\".");
        }

        if (notification.CollapseKey is not null && string.IsNullOrWhiteSpace(notification.CollapseKey))
        {
            return Invalid("The collapse key is empty. Use null for none.");
        }

        return null;
    }

    private static PushError? ValidatePlatforms(PushNotification notification)
    {
        if (notification.Android?.Color is { } color && !IsHexColor(color))
        {
            return Invalid("The Android colour must be in the form #rrggbb.");
        }

        if (notification.Apple?.Badge < 0)
        {
            return Invalid("The Apple badge must not be negative.");
        }

        if (notification.Web?.Icon is { } icon && !IsAbsoluteHttps(icon))
        {
            return Invalid("The web icon must be an absolute https address.");
        }

        if (notification.Web?.Badge is { } badge && !IsAbsoluteHttps(badge))
        {
            return Invalid("The web badge must be an absolute https address.");
        }

        return null;
    }

    private static PushError Invalid(string message) => new(PushErrorCategory.InvalidRequest, message);

    private static bool IsAbsoluteHttps(Uri uri) => uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps;

    private static bool IsSafeLink(Uri uri) =>
        uri.IsAbsoluteUri &&
        uri.Scheme is not ("javascript" or "data" or "file" or "vbscript") &&
        (uri.Scheme != Uri.UriSchemeHttp || uri.IsLoopback);

    private static bool IsHexColor(string color) =>
        color.Length == 7 && color[0] == '#' && color.AsSpan(1).IndexOfAnyExcept(HexDigits) < 0;

    private static bool HasWhiteSpaceOrControl(string text)
    {
        foreach (var character in text)
        {
            if (char.IsWhiteSpace(character) || char.IsControl(character))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks a single device token without looking at the rest of the notification.</summary>
    internal static class TokenRules
    {
        /// <summary>Tokens longer than this are rejected before reaching any provider (FCM tokens are about 160 characters).</summary>
        public const int MaxTokenLength = 4096;

        public static PushError? Check(string? token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return new PushError(PushErrorCategory.InvalidToken, "The device token is empty.");
            }

            if (token.Length > MaxTokenLength)
            {
                return new PushError(PushErrorCategory.InvalidToken, "The device token is too long.");
            }

            if (HasWhiteSpaceOrControl(token))
            {
                return new PushError(PushErrorCategory.InvalidToken, "The device token contains spaces or control characters.");
            }

            return null;
        }
    }
}
