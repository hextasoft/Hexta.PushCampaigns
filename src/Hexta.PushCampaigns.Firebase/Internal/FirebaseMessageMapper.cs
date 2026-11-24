using System.Globalization;
using FirebaseAdmin.Messaging;

namespace Hexta.PushCampaigns.Firebase.Internal;

/// <summary>Builds Firebase messages from a <see cref="PushNotification"/>. Pure: no I/O, no state.</summary>
internal static class FirebaseMessageMapper
{
    /// <summary>Builds a message for a single device, a topic or a condition.</summary>
    public static Message ToMessage(PushNotification notification, DateTimeOffset now)
    {
        var message = new Message
        {
            Notification = ToNotification(notification),
            Data = ToData(notification),
            Android = ToAndroid(notification),
            Apns = ToApns(notification, now),
            Webpush = ToWebpush(notification),
        };

        switch (notification.Target)
        {
            case DeviceTarget device:
                SetToken(message, device.Token);
                break;
            case TopicTarget topic:
                message.Topic = topic.Name;
                break;
            case ConditionTarget condition:
                message.Condition = condition.Expression;
                break;
            default:
                throw new ArgumentException($"A single message can't be sent to a {notification.Target} target.", nameof(notification));
        }

        return message;
    }

    /// <summary>Builds a multicast message for a list of at most 500 devices.</summary>
    public static MulticastMessage ToMulticast(PushNotification notification, DateTimeOffset now)
    {
        if (notification.Target is not DeviceListTarget list)
        {
            throw new ArgumentException("A multicast message needs a device list target.", nameof(notification));
        }

        var message = new MulticastMessage
        {
            Notification = ToNotification(notification),
            Data = ToData(notification),
            Android = ToAndroid(notification),
            Apns = ToApns(notification, now),
            Webpush = ToWebpush(notification),
        };
        SetTokens(message, list.Tokens);
        return message;
    }

    // FirebaseAdmin 3.6.0 deprecated registration tokens in favour of Firebase installation IDs. Apps still issue
    // registration tokens, so v1 sends to tokens (ADR 0008, decision 2); installation IDs will be a new target type.
    // The suppression covers only these two assignments.
#pragma warning disable CS0618
    private static void SetToken(Message message, string token) => message.Token = token;

    private static void SetTokens(MulticastMessage message, IReadOnlyList<string> tokens) => message.Tokens = tokens;
#pragma warning restore CS0618

    private static Notification? ToNotification(PushNotification notification) => IsDataOnly(notification)
        ? null
        : new Notification
        {
            Title = notification.Title,
            Body = notification.Body,
            ImageUrl = notification.ImageUrl?.AbsoluteUri,
        };

    /// <summary>The data payload, plus <see cref="PushNotification.Link"/> under "link" (ADR 0008, decision 4).</summary>
    private static Dictionary<string, string>? ToData(PushNotification notification)
    {
        if (notification.Data.Count == 0 && notification.Link is null)
        {
            return null;
        }

        var data = new Dictionary<string, string>(notification.Data.Count + 1, StringComparer.Ordinal);
        foreach (var (key, value) in notification.Data)
        {
            data[key] = value;
        }

        if (notification.Link is { } link)
        {
            data[PushNotification.LinkDataKey] = link.OriginalString;
        }

        return data;
    }

    private static AndroidConfig? ToAndroid(PushNotification notification)
    {
        var options = notification.Android;
        AndroidNotification? androidNotification = null;
        if (!IsDataOnly(notification) &&
            (options is not null || notification.Sound is not null))
        {
            androidNotification = new AndroidNotification
            {
                ChannelId = options?.ChannelId,
                Tag = options?.Tag,
                Color = options?.Color,
                Icon = options?.Icon,
                ClickAction = options?.ClickAction,
                Sound = notification.Sound,
            };
        }

        Priority? priority = notification.Priority switch
        {
            PushPriority.High => Priority.High,
            PushPriority.Normal => Priority.Normal,
            _ => null,
        };

        if (priority is null && notification.TimeToLive is null && notification.CollapseKey is null && androidNotification is null)
        {
            return null;
        }

        return new AndroidConfig
        {
            Priority = priority,
            TimeToLive = notification.TimeToLive,
            CollapseKey = notification.CollapseKey,
            Notification = androidNotification,
        };
    }

    private static ApnsConfig? ToApns(PushNotification notification, DateTimeOffset now)
    {
        var options = notification.Apple;
        var background = IsDataOnly(notification) && options?.ContentAvailable == true;
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);

        // Apple requires priority 5 and push type "background" for background (content-available only) pushes.
        if (background)
        {
            headers["apns-priority"] = "5";
            headers["apns-push-type"] = "background";
        }
        else if (notification.Priority is { } priority)
        {
            headers["apns-priority"] = priority == PushPriority.High ? "10" : "5";
        }

        if (notification.CollapseKey is { } collapseKey)
        {
            headers["apns-collapse-id"] = collapseKey;
        }

        if (notification.TimeToLive is { } timeToLive)
        {
            headers["apns-expiration"] = (now + timeToLive).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        }

        var mutableContent = options?.MutableContent == true || (notification.ImageUrl is not null && !IsDataOnly(notification));
        var sound = IsDataOnly(notification) ? null : notification.Sound;
        Aps? aps = null;
        if (options is not null || mutableContent || sound is not null)
        {
            aps = new Aps
            {
                Badge = options?.Badge,
                Category = options?.Category,
                ThreadId = options?.ThreadId,
                ContentAvailable = options?.ContentAvailable == true,
                MutableContent = mutableContent,
                Sound = sound,
            };
        }

        return headers.Count == 0 && aps is null
            ? null
            : new ApnsConfig { Headers = headers.Count == 0 ? null : headers, Aps = aps };
    }

    private static WebpushConfig? ToWebpush(PushNotification notification)
    {
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        if (notification.Priority is { } priority)
        {
            headers["Urgency"] = priority == PushPriority.High ? "high" : "normal";
        }

        if (notification.TimeToLive is { } timeToLive)
        {
            headers["TTL"] = ((long)timeToLive.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        // Web Push topics replace an earlier undelivered message; the protocol allows at most 32 URL-safe characters.
        if (notification.CollapseKey is { } collapseKey && IsWebPushTopic(collapseKey))
        {
            headers["Topic"] = collapseKey;
        }

        var options = notification.Web;
        WebpushNotification? webNotification = null;
        if (!IsDataOnly(notification) && options is not null)
        {
            webNotification = new WebpushNotification
            {
                Icon = options.Icon?.AbsoluteUri,
                Badge = options.Badge?.AbsoluteUri,
                RequireInteraction = options.RequireInteraction ? true : null,
            };
        }

        // Firebase accepts only https links for browsers; app links (myapp://) reach apps through the data payload.
        WebpushFcmOptions? fcmOptions = notification.Link is { Scheme: "https" } link
            ? new WebpushFcmOptions { Link = link.AbsoluteUri }
            : null;

        return headers.Count == 0 && webNotification is null && fcmOptions is null
            ? null
            : new WebpushConfig
            {
                Headers = headers.Count == 0 ? null : headers,
                Notification = webNotification,
                FcmOptions = fcmOptions,
            };
    }

    /// <summary>No title, body or image: a data-only (silent) message, sent without a notification block.</summary>
    internal static bool IsDataOnly(PushNotification notification) =>
        notification.Title is null && notification.Body is null && notification.ImageUrl is null;

    private static bool IsWebPushTopic(string value)
    {
        if (value.Length is 0 or > 32)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_'))
            {
                return false;
            }
        }

        return true;
    }
}
