namespace Hexta.PushCampaigns.WebPush;

/// <summary>
/// Web Push (browser) settings: the VAPID identity and delivery defaults. <see cref="Subject"/>, <see cref="PublicKey"/>
/// and <see cref="PrivateKey"/> are required and checked when the application starts. Keys are never logged.
/// </summary>
/// <remarks>
/// Named <c>WebPushProviderOptions</c> because <see cref="Hexta.PushCampaigns.WebPushOptions"/> already names the
/// per-notification browser settings in the core package.
/// </remarks>
public sealed class WebPushProviderOptions
{
    /// <summary>The default configuration section name: "PushCampaigns:WebPush".</summary>
    public const string SectionName = "PushCampaigns:WebPush";

    /// <summary>
    /// The name of the <see cref="System.Net.Http.HttpClient"/> the provider gets from <c>IHttpClientFactory</c>:
    /// "Hexta.PushCampaigns.WebPush". Use it with <c>services.AddHttpClient(name)</c> to add handlers or a proxy.
    /// </summary>
    public const string HttpClientName = "Hexta.PushCampaigns.WebPush";

    /// <summary>The longest <see cref="DefaultTimeToLive"/> accepted: 28 days (push services cap it at about this).</summary>
    public static readonly TimeSpan MaxTimeToLive = TimeSpan.FromDays(28);

    /// <summary>
    /// The push services sent to when <see cref="AllowedEndpointHosts"/> is empty: Google (Chrome, Edge on Android and
    /// others), Mozilla (Firefox), Microsoft (Edge on Windows) and Apple (Safari). A host matches when it equals an entry
    /// or ends with "." and the entry.
    /// </summary>
    public static IReadOnlyList<string> KnownPushServiceHosts { get; } =
        ["fcm.googleapis.com", "push.services.mozilla.com", "notify.windows.com", "push.apple.com"];

    /// <summary>
    /// Who push services can contact about this sender: a <c>mailto:</c> address or an <c>https:</c> URL, for example
    /// "mailto:support@example.com". Required (RFC 8292).
    /// </summary>
    public string? Subject { get; set; }

    /// <summary>
    /// The VAPID public key: an uncompressed P-256 point (65 bytes) in URL-safe base64 without padding. The browser
    /// subscribes with the same key (<c>applicationServerKey</c>). Make a pair with <see cref="VapidKeyPair.Generate"/>.
    /// </summary>
    public string? PublicKey { get; set; }

    /// <summary>
    /// The VAPID private key: the P-256 private scalar (32 bytes) in URL-safe base64 without padding. This is a secret:
    /// supply it from a secret store or an environment variable, never from a file committed to source control.
    /// </summary>
    public string? PrivateKey { get; set; }

    /// <summary>
    /// How long a push service keeps a message for an offline browser when the notification sets no
    /// <see cref="PushNotification.TimeToLive"/>. 0 to 28 days; default 28 days.
    /// </summary>
    public TimeSpan DefaultTimeToLive { get; set; } = MaxTimeToLive;

    /// <summary>
    /// The urgency sent when the notification sets no <see cref="PushNotification.Priority"/>. Null sends no
    /// <c>Urgency</c> header, which push services treat as normal.
    /// </summary>
    public WebPushUrgency? DefaultUrgency { get; set; }

    /// <summary>
    /// The <c>Topic</c> header sent when the notification has no usable <see cref="PushNotification.CollapseKey"/>:
    /// a newer message with the same topic replaces an undelivered older one. 1–32 characters from the URL-safe base64
    /// alphabet (letters, digits, - and _). Null sends no topic.
    /// </summary>
    public string? DefaultTopic { get; set; }

    /// <summary>
    /// The push-service hosts the provider may send to. Empty (the default) means <see cref="KnownPushServiceHosts"/>.
    /// A subscription whose endpoint is elsewhere fails as <see cref="PushErrorCategory.InvalidToken"/>. Endpoints come
    /// from browsers, so this keeps the server from being made to call arbitrary addresses.
    /// </summary>
    public IList<string> AllowedEndpointHosts { get; } = [];

    /// <summary>
    /// HTTP requests one provider call sends at once (each subscription is one request). 1–64, default 10. With the
    /// core's <see cref="PushCampaignsOptions.MaxConcurrency"/> the total in flight is at most the product of the two.
    /// </summary>
    public int MaxConcurrentRequests { get; set; } = 10;
}

/// <summary>How urgent a message is (RFC 8030 section 5.3). Browsers on battery may hold back low-urgency messages.</summary>
public enum WebPushUrgency
{
    /// <summary>"very-low": deliver only on power and Wi-Fi, for example advertisements.</summary>
    VeryLow = 0,

    /// <summary>"low": deliver on power or Wi-Fi, for example topic updates.</summary>
    Low = 1,

    /// <summary>"normal": deliver on neither power nor Wi-Fi, for example chats or calendar items.</summary>
    Normal = 2,

    /// <summary>"high": deliver even on low battery, for example incoming calls or time-sensitive alerts.</summary>
    High = 3,
}
