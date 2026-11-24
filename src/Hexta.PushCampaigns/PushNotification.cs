using System.Collections.ObjectModel;

namespace Hexta.PushCampaigns;

/// <summary>
/// An immutable push notification: what to show, what data to deliver, and who receives it.
/// </summary>
/// <remarks>
/// Create one with <see cref="ToDevice"/>, <see cref="ToDevices"/>, <see cref="ToTopic"/> or <see cref="ToCondition"/>
/// and add optional parts with a <c>with</c> expression. A notification with no title, body or image, and some data,
/// is a data-only (silent) message. The library does not copy <see cref="Data"/> or the token list: do not change them
/// while a send is running. <see cref="ToString"/> never prints tokens, text or data.
/// </remarks>
public sealed record PushNotification
{
    /// <summary>The data key that carries <see cref="Link"/> to mobile apps. Reserved when <see cref="Link"/> is set.</summary>
    public const string LinkDataKey = "link";

    private readonly PushTarget _target;
    private readonly IReadOnlyDictionary<string, string> _data = ReadOnlyDictionary<string, string>.Empty;

    /// <summary>Creates a notification for the given target.</summary>
    /// <param name="target">Who receives it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    public PushNotification(PushTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        _target = target;
    }

    /// <summary>Creates a notification for one device.</summary>
    /// <param name="token">The device's registration token.</param>
    /// <param name="title">The title shown to the user, or null.</param>
    /// <param name="body">The text shown to the user, or null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="token"/> is null.</exception>
    public static PushNotification ToDevice(string token, string? title = null, string? body = null) =>
        new(PushTarget.Device(token)) { Title = title, Body = body };

    /// <summary>Creates a notification for many devices.</summary>
    /// <param name="tokens">The devices' registration tokens. Duplicates are sent once.</param>
    /// <param name="title">The title shown to the user, or null.</param>
    /// <param name="body">The text shown to the user, or null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
    public static PushNotification ToDevices(IEnumerable<string> tokens, string? title = null, string? body = null) =>
        new(PushTarget.Devices(tokens)) { Title = title, Body = body };

    /// <summary>Creates a notification for every device subscribed to a topic.</summary>
    /// <param name="topic">The topic name, without any "/topics/" prefix.</param>
    /// <param name="title">The title shown to the user, or null.</param>
    /// <param name="body">The text shown to the user, or null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="topic"/> is null.</exception>
    public static PushNotification ToTopic(string topic, string? title = null, string? body = null) =>
        new(PushTarget.Topic(topic)) { Title = title, Body = body };

    /// <summary>Creates a notification for devices matching a topic expression.</summary>
    /// <param name="condition">For example <c>'offers' in topics &amp;&amp; 'english' in topics</c>.</param>
    /// <param name="title">The title shown to the user, or null.</param>
    /// <param name="body">The text shown to the user, or null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="condition"/> is null.</exception>
    public static PushNotification ToCondition(string condition, string? title = null, string? body = null) =>
        new(PushTarget.Condition(condition)) { Title = title, Body = body };

    /// <summary>Who receives the notification. Exactly one target, by construction.</summary>
    /// <exception cref="ArgumentNullException">Set to null.</exception>
    public PushTarget Target
    {
        get => _target;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _target = value;
        }
    }

    /// <summary>The title shown to the user.</summary>
    public string? Title { get; init; }

    /// <summary>The text shown to the user.</summary>
    public string? Body { get; init; }

    /// <summary>A picture shown in the expanded notification. Must be an absolute https URI.</summary>
    public Uri? ImageUrl { get; init; }

    /// <summary>Custom key/value data delivered to the app. Never null; empty by default. Values are strings only.</summary>
    /// <exception cref="ArgumentNullException">Set to null.</exception>
    public IReadOnlyDictionary<string, string> Data
    {
        get => _data;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _data = value;
        }
    }

    /// <summary>
    /// Where a tap should take the user: an absolute https URI or an app link such as <c>myapp://orders/1042</c>.
    /// Providers deliver it to browsers as the notification link and to apps in the data key <see cref="LinkDataKey"/>.
    /// </summary>
    public Uri? Link { get; init; }

    /// <summary>Delivery priority. Null lets the provider use its default.</summary>
    public PushPriority? Priority { get; init; }

    /// <summary>How long the provider keeps the message for an offline device. Null uses the provider's default.</summary>
    public TimeSpan? TimeToLive { get; init; }

    /// <summary>The sound to play: "default" or the name of a sound bundled with the app.</summary>
    public string? Sound { get; init; }

    /// <summary>
    /// A newer message with the same key replaces an older one not yet delivered. Also limits visible duplicates
    /// when a send is retried after a timeout.
    /// </summary>
    public string? CollapseKey { get; init; }

    /// <summary>Android-only settings.</summary>
    public AndroidPushOptions? Android { get; init; }

    /// <summary>Apple (APNs) settings.</summary>
    public ApplePushOptions? Apple { get; init; }

    /// <summary>Browser (Web Push) settings.</summary>
    public WebPushOptions? Web { get; init; }

    /// <summary>True when the notification has no title, body or image: a data-only (silent) message.</summary>
    internal bool IsDataOnly => Title is null && Body is null && ImageUrl is null;

    /// <summary>Returns the kind of target and the recipient count. Never tokens, text or data.</summary>
    public override string ToString() => $"PushNotification {{ Target = {Target} }}";
}

/// <summary>Delivery priority. Each provider maps it to its own values.</summary>
public enum PushPriority
{
    /// <summary>Normal priority: may be delayed to save battery.</summary>
    Normal = 0,

    /// <summary>High priority: delivered at once and may wake the device. Use for time-sensitive messages only.</summary>
    High = 1,
}
