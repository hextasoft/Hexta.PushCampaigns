namespace Hexta.PushCampaigns.Campaigns;

/// <summary>
/// Everything about campaigns that differs between applications. Bound from the configuration section
/// <see cref="SectionName"/>; every value has a default, and invalid values stop the application at start-up.
/// </summary>
public sealed class CampaignOptions
{
    /// <summary>The default configuration section name: "PushCampaigns:Campaigns".</summary>
    public const string SectionName = "PushCampaigns:Campaigns";

    /// <summary>The time zone for schedules and quiet hours: an IANA or Windows id. Default "Asia/Kolkata".</summary>
    public string TimeZone { get; set; } = "Asia/Kolkata";

    /// <summary>When campaign pushes are never sent. Default 21:00 to 09:00.</summary>
    public QuietHoursOptions QuietHours { get; set; } = new();

    /// <summary>The most campaign pushes one person gets in 7 days, across all senders. 1 to 50; default 2.</summary>
    public int WeeklyCap { get; set; } = 2;

    /// <summary>The language every campaign must have text in, and the fallback. Default "en".</summary>
    public string DefaultLanguage { get; set; } = "en";

    /// <summary>The languages a campaign can be written in. Default English only.</summary>
    public IList<LanguageOptions> Languages { get; set; } = [];

    /// <summary>Picture limits.</summary>
    public ImageOptions Image { get; set; } = new();

    /// <summary>Text limits.</summary>
    public TextOptions Text { get; set; } = new();

    /// <summary>The Android notification channel campaign pushes use.</summary>
    public ChannelOptions Channel { get; set; } = new();

    /// <summary>Who may send campaigns.</summary>
    public SendersOptions Senders { get; set; } = new();

    /// <summary>The audience choices the campaign editor offers, in order. Default none (everyone).</summary>
    public IList<DimensionOptions> Dimensions { get; set; } = [];

    /// <summary>Places in the application a campaign can link to, offered as a list in the editor.</summary>
    public IList<LinkOptions> Links { get; set; } = [];

    /// <summary>The festival calendar that suggests campaigns.</summary>
    public FestivalCalendarOptions FestivalCalendar { get; set; } = new();

    /// <summary>How long results are kept.</summary>
    public RetentionOptions Retention { get; set; } = new();

    /// <summary>Database names, used by a storage package.</summary>
    public StorageOptions Storage { get; set; } = new();

    /// <summary>
    /// Recipients per chunk when a campaign goes out: their results are recorded and the dispatcher's hold renewed
    /// after each chunk. 1 to 10,000; default 1,000.
    /// </summary>
    public int SendChunkSize { get; set; } = 1_000;

    /// <summary>The HTTP endpoints and open tokens.</summary>
    public EndpointOptions Endpoints { get; set; } = new();

    /// <summary>Background sending.</summary>
    public DispatcherOptions Dispatcher { get; set; } = new();

    /// <summary>The languages in effect: <see cref="Languages"/>, or English alone when none are configured.</summary>
    public IReadOnlyList<LanguageOptions> EffectiveLanguages =>
        Languages.Count > 0 ? [.. Languages] : [new LanguageOptions { Code = "en", Name = "English" }];
}

/// <summary>A window, in <see cref="CampaignOptions.TimeZone"/>, when campaign pushes wait. It may cross midnight.</summary>
public sealed class QuietHoursOptions
{
    /// <summary>Start of the window, "HH:mm". Default "21:00". Both empty means no quiet hours.</summary>
    public string? From { get; set; } = "21:00";

    /// <summary>End of the window, "HH:mm". Default "09:00".</summary>
    public string? To { get; set; } = "09:00";
}

/// <summary>A language a campaign can be written in.</summary>
public sealed class LanguageOptions
{
    /// <summary>The language code, for example "en", "hi" or "ta". Matched to device and person languages by prefix.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>The name shown in the editor, for example "हिन्दी".</summary>
    public string Name { get; set; } = string.Empty;
}

/// <summary>Picture limits.</summary>
public sealed class ImageOptions
{
    /// <summary>The largest picture in bytes. 1 KiB to 5 MiB; default 1 MiB.</summary>
    public long MaxBytes { get; set; } = 1024 * 1024;

    /// <summary>The width-to-height ratio the editor asks for, "W:H". Default "2:1".</summary>
    public string AspectRatio { get; set; } = "2:1";
}

/// <summary>Text limits.</summary>
public sealed class TextOptions
{
    /// <summary>The longest title. 10 to 200; default 65.</summary>
    public int TitleMax { get; set; } = 65;

    /// <summary>The longest body. 20 to 1,000; default 240.</summary>
    public int BodyMax { get; set; } = 240;
}

/// <summary>The Android notification channel for campaigns, apart from the application's other alerts.</summary>
public sealed class ChannelOptions
{
    /// <summary>The channel id the app creates. Default "offers".</summary>
    public string AndroidChannelId { get; set; } = "offers";

    /// <summary>The channel name people see in Android settings. Default "Offers and tips".</summary>
    public string AndroidChannelName { get; set; } = "Offers and tips";
}

/// <summary>The two kinds of sender.</summary>
public sealed class SendersOptions
{
    /// <summary>The platform (the application's owner) sending to the application's users.</summary>
    public SenderOptions Platform { get; set; } = new()
    {
        Policy = "PlatformAdmin",
    };

    /// <summary>A tenant (one business) sending to its own customers who said yes to offers.</summary>
    public SenderOptions Tenant { get; set; } = new()
    {
        Policy = "TenantAdmin",
        WeeklyCapPerTenant = 3,
        RequireOptIn = true,
    };

    /// <summary>The settings for one kind of sender.</summary>
    /// <param name="kind">The kind of sender.</param>
    /// <returns>Its settings.</returns>
    public SenderOptions For(PushSenderKind kind) => kind == PushSenderKind.Tenant ? Tenant : Platform;

    /// <summary>The device kinds in effect for a sender: its <see cref="SenderOptions.Devices"/>, or the default.</summary>
    /// <param name="kind">The kind of sender.</param>
    /// <returns>The device kinds it reaches.</returns>
    public IReadOnlyList<PushDeviceKind> DevicesFor(PushSenderKind kind)
    {
        var configured = For(kind).Devices;
        if (configured.Count > 0)
        {
            return [.. configured.Distinct()];
        }

        return kind == PushSenderKind.Tenant
            ? [PushDeviceKind.Browser]
            : [PushDeviceKind.Android, PushDeviceKind.Ios, PushDeviceKind.Browser];
    }
}

/// <summary>The settings for one kind of sender.</summary>
public sealed class SenderOptions
{
    /// <summary>Whether this kind of sender can send. Default true.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The authorization policy name the endpoints package requires for this sender's pages.</summary>
    public string Policy { get; set; } = string.Empty;

    /// <summary>
    /// The kinds of device this sender reaches. Empty means the default: Android, iPhone and browser for the platform,
    /// browser for tenants.
    /// </summary>
    public IList<PushDeviceKind> Devices { get; set; } = [];

    /// <summary>
    /// Tenant senders: the most campaign pushes one customer gets from the same tenant in 7 days, on top of
    /// <see cref="CampaignOptions.WeeklyCap"/>. Null means only the overall cap.
    /// </summary>
    public int? WeeklyCapPerTenant { get; set; }

    /// <summary>
    /// True: only people who said yes to offers are sent campaigns. False: everyone except those who said no.
    /// </summary>
    public bool RequireOptIn { get; set; }
}

/// <summary>One audience choice in the editor: a fact the application knows about each recipient.</summary>
public sealed class DimensionOptions
{
    /// <summary>The fact key in <see cref="PushRecipient.Facts"/>, for example "state" or "plan".</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The label in the editor, for example "States".</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>How the editor asks for it and how it is matched.</summary>
    public DimensionType Type { get; set; } = DimensionType.MultiSelect;

    /// <summary>The values to pick from, when listed in configuration.</summary>
    public IList<string> Options { get; set; } = [];

    /// <summary>
    /// A named source of values instead of <see cref="Options"/>: a built-in set ("IndianStates") or "FromProduct"
    /// (asked of <see cref="IPushAudienceSource.GetOptionsAsync"/>). In configuration it is written as
    /// <c>"Options": "IndianStates"</c>.
    /// </summary>
    public string? OptionsSource { get; set; }

    /// <summary>The kinds of sender that may use it. Empty means both.</summary>
    public IList<PushSenderKind> Senders { get; set; } = [];

    /// <summary>The named option sources the package knows.</summary>
    public static class Sources
    {
        /// <summary>Indian states and union territories by GST state code.</summary>
        public const string IndianStates = "IndianStates";

        /// <summary>Asked of the application's <see cref="IPushAudienceSource"/>.</summary>
        public const string FromProduct = "FromProduct";
    }
}

/// <summary>How an audience choice is asked for and matched.</summary>
public enum DimensionType
{
    /// <summary>Any of several values (for example states or plans).</summary>
    MultiSelect = 0,

    /// <summary>Exactly one value.</summary>
    Choice = 1,

    /// <summary>A date fact compared with "within the last N days" or "not within the last N days".</summary>
    DaysAgo = 2,

    /// <summary>The language the person gets the campaign in.</summary>
    Language = 3,

    /// <summary>The kind of device (Android, iPhone, browser); limits which devices are sent to.</summary>
    Device = 4,
}

/// <summary>A place in the application a campaign can link to.</summary>
public sealed class LinkOptions
{
    /// <summary>A unique key, for example "plan".</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The label in the editor, for example "Plan &amp; billing".</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>The path inside the application, starting with "/".</summary>
    public string Path { get; set; } = string.Empty;
}

/// <summary>The festival calendar that suggests campaigns.</summary>
public sealed class FestivalCalendarOptions
{
    /// <summary>Whether the editor shows festival suggestions. Default true.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Which calendar: "BuiltInIndia" (default).</summary>
    public string Source { get; set; } = BuiltInIndia;

    /// <summary>The built-in India calendar.</summary>
    public const string BuiltInIndia = "BuiltInIndia";
}

/// <summary>How long results are kept.</summary>
public sealed class RetentionOptions
{
    /// <summary>Days per-recipient results and events are kept. 7 to 3,650; default 365.</summary>
    public int ResultsDays { get; set; } = 365;
}

/// <summary>Database names for a storage package.</summary>
public sealed class StorageOptions
{
    /// <summary>The database schema. Default "push".</summary>
    public string Schema { get; set; } = "push";

    /// <summary>The prefix of every table name. Default "Push".</summary>
    public string TablePrefix { get; set; } = "Push";
}

/// <summary>Settings for the HTTP endpoints and the open reports from apps.</summary>
public sealed class EndpointOptions
{
    /// <summary>
    /// The authorization policy for the device, preference and action routes. Empty means any signed-in user.
    /// </summary>
    public string? DevicePolicy { get; set; }

    /// <summary>
    /// The secret that signs the open token in every campaign push (HMAC-SHA256), so an app can report an open
    /// before sign-in finishes. At least 32 characters; keep it in a secret store, never in the repository. It is
    /// never logged. Changing it makes tokens already sent unusable.
    /// </summary>
    public string? OpenTokenKey { get; set; }

    /// <summary>How long an open token is accepted after the push is sent, in days. 1 to 365; default 30.</summary>
    public int OpenTokenDays { get; set; } = 30;
}

/// <summary>How campaigns are sent in the background.</summary>
public sealed class DispatcherOptions
{
    /// <summary>
    /// Seconds between dispatcher runs, for the hosted service of the endpoints package. 5 to 3,600; default 60.
    /// </summary>
    public int IntervalSeconds { get; set; } = 60;

    /// <summary>
    /// Seconds a dispatcher run holds a campaign it is sending, renewed after every chunk. When a run stops (a
    /// restart or crash), another run resumes the campaign after this time. 60 to 7,200; default 600.
    /// </summary>
    public int LeaseSeconds { get; set; } = 600;
}
