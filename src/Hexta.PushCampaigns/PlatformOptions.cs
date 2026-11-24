namespace Hexta.PushCampaigns;

/// <summary>Android-only settings for a notification.</summary>
public sealed record AndroidPushOptions
{
    /// <summary>The notification channel id (Android 8 and later). The app must create the channel.</summary>
    public string? ChannelId { get; init; }

    /// <summary>A notification with the same tag replaces the previous one in the notification tray.</summary>
    public string? Tag { get; init; }

    /// <summary>The icon colour, in the form #rrggbb.</summary>
    public string? Color { get; init; }

    /// <summary>The drawable resource name of the small icon.</summary>
    public string? Icon { get; init; }

    /// <summary>The intent action started when the user taps the notification.</summary>
    public string? ClickAction { get; init; }
}

/// <summary>Apple (APNs) settings for a notification.</summary>
public sealed record ApplePushOptions
{
    /// <summary>The number shown on the app icon; 0 clears it. Must not be negative.</summary>
    public int? Badge { get; init; }

    /// <summary>The notification category, which selects the actions the app defined for it.</summary>
    public string? Category { get; init; }

    /// <summary>Groups related notifications in Notification Centre.</summary>
    public string? ThreadId { get; init; }

    /// <summary>Wakes the app in the background (content-available). Apple limits how often this happens.</summary>
    public bool ContentAvailable { get; init; }

    /// <summary>
    /// Lets the app's Notification Service Extension change the content (needed to show images). Providers set it
    /// automatically when the notification has an image.
    /// </summary>
    public bool MutableContent { get; init; }
}

/// <summary>Browser (Web Push) settings for a notification.</summary>
public sealed record WebPushOptions
{
    /// <summary>The icon shown with the notification. Must be an absolute https URI.</summary>
    public Uri? Icon { get; init; }

    /// <summary>A small monochrome image for the status bar. Must be an absolute https URI.</summary>
    public Uri? Badge { get; init; }

    /// <summary>Keeps the notification on screen until the user acts on it.</summary>
    public bool RequireInteraction { get; init; }
}
