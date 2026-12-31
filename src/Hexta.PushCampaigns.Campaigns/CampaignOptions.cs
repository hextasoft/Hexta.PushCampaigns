namespace Hexta.PushCampaigns.Campaigns;

/// <summary>
/// Everything about campaigns that differs between applications. Bound from the configuration section
/// <see cref="SectionName"/>; every value has a default, and invalid values stop the application at start-up.
/// </summary>
public sealed class CampaignOptions
{
    /// <summary>The default configuration section name: "PushCampaigns:Campaigns".</summary>
    public const string SectionName = "PushCampaigns:Campaigns";

    /// <summary>
    /// The default time zone (an IANA or Windows id; default "Asia/Kolkata"): quiet hours follow each recipient's own
    /// time zone (their preference, the application's <see cref="PushRecipient.TimeZone"/>, then their device's), and
    /// this one when none is known. Results by day are counted in it too.
    /// </summary>
    public string TimeZone { get; set; } = "Asia/Kolkata";

    /// <summary>When campaign pushes are never sent, on each recipient's own clock. Default 21:00 to 09:00.</summary>
    public QuietHoursOptions QuietHours { get; set; } = new();

    /// <summary>
    /// The most campaign pushes one person gets in 7 days from one kind of sender. 1 to 50; default 2. Counted per
    /// kind (ADR 0014): platform campaigns count only platform pushes, and tenant campaigns count tenant pushes from any
    /// tenant to the same recipient id. The two never add up. <see cref="SenderOptions.WeeklyCapPerTenant"/> adds a
    /// limit per tenant.
    /// </summary>
    public int WeeklyCap { get; set; } = 2;

    /// <summary>The language every campaign must have text in, and the fallback. Default "en".</summary>
    public string DefaultLanguage { get; set; } = "en";

    /// <summary>The languages a campaign can be written in. Default English only.</summary>
    public IList<LanguageOptions> Languages { get; set; } = [];

    /// <summary>Picture limits.</summary>
    public ImageOptions Image { get; set; } = new();

    /// <summary>Text limits, in characters as people see them.</summary>
    public TextOptions Text { get; set; } = new();

    /// <summary>The Android notification channel campaign pushes use.</summary>
    public ChannelOptions Channel { get; set; } = new();

    /// <summary>Who may send campaigns.</summary>
    public SendersOptions Senders { get; set; } = new();

    /// <summary>The audience choices the campaign editor offers, in order. Default none (everyone).</summary>
    public IList<DimensionOptions> Dimensions { get; set; } = [];

    /// <summary>Places in the application a campaign can link to, offered as a list in the editor.</summary>
    public IList<LinkOptions> Links { get; set; } = [];

    /// <summary>
    /// The web application's https address that a link's <see cref="LinkOptions.Path"/> is resolved against for
    /// browsers, for example "https://app.example.com". Browser pushes carry the page in the data key
    /// <see cref="CampaignDataKeys.Url"/>: this address plus the path, or the path alone when this is empty (a service
    /// worker resolves it against its own origin). Optional.
    /// </summary>
    public string? LinkBaseUrl { get; set; }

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

    /// <summary>
    /// Words in a campaign's text replaced per recipient, written as <c>{FirstName}</c>. Default (none configured): FirstName from the
    /// fact "firstName", "there" when the person has none. A word in braces that is not configured is refused.
    /// </summary>
    public IList<PersonalisationOptions> Personalisation { get; set; } = [];

    /// <summary>The personalisation words in effect: <see cref="Personalisation"/>, or FirstName alone when none are configured.</summary>
    public IReadOnlyList<PersonalisationOptions> EffectivePersonalisation =>
        Personalisation.Count > 0 ? [.. Personalisation] : [new PersonalisationOptions()];

    /// <summary>
    /// Scheduling a campaign that reaches more people than this needs an explicit confirmation in the endpoints (the
    /// editor shows the count first). 0 to 10,000,000; default 1,000; 0 asks every time.
    /// </summary>
    public int ConfirmAudienceAbove { get; set; } = 1_000;

    /// <summary>Background sending.</summary>
    public DispatcherOptions Dispatcher { get; set; } = new();

    /// <summary>
    /// The push provider each kind of device is sent through, by the provider's name (ADR 0015), for example
    /// <c>{ "Browser": "WebPush" }</c> when Firebase is the default provider and Web Push sends to browsers. Kinds not
    /// listed go to the default provider. Default none: every device goes to the default (or only) provider.
    /// </summary>
    public IDictionary<PushDeviceKind, string> Providers { get; set; } = new Dictionary<PushDeviceKind, string>();

    /// <summary>The languages in effect: <see cref="Languages"/>, or English alone when none are configured.</summary>
    public IReadOnlyList<LanguageOptions> EffectiveLanguages =>
        Languages.Count > 0 ? [.. Languages] : [new LanguageOptions { Code = "en", Name = "English" }];
}

/// <summary>
/// A window when campaign pushes wait, on each recipient's own clock (see <see cref="CampaignOptions.TimeZone"/>).
/// It may cross midnight.
/// </summary>
public sealed class QuietHoursOptions
{
    /// <summary>Start of the window, "HH:mm". Default "21:00". Both empty means no quiet hours.</summary>
    public string? From { get; set; } = "21:00";

    /// <summary>End of the window, "HH:mm". Default "09:00".</summary>
    public string? To { get; set; } = "09:00";
}

/// <summary>Which way a language's text runs.</summary>
public enum TextDirection
{
    /// <summary>Left to right (English, Tamil, Hindi, Chinese…).</summary>
    Ltr = 0,

    /// <summary>Right to left (Arabic, Persian, Hebrew, Urdu…).</summary>
    Rtl = 1,
}

/// <summary>A language a campaign can be written in.</summary>
public sealed class LanguageOptions
{
    private static readonly HashSet<string> RtlLanguages = new(["ar", "fa", "he", "iw", "ur", "ps", "sd", "ug", "yi", "dv", "ckb"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> RtlScripts = new(["Arab", "Hebr", "Thaa", "Syrc", "Nkoo", "Adlm", "Rohg"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The language as a BCP 47 tag, for example "en", "ta", "ar", "zh-Hans", "pt-BR" or "es-419". A person's or
    /// device's language matches the exact tag first, then shorter forms of it ("pt-BR" → "pt"), ignoring case.
    /// </summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>The name shown in the editor, in the language itself, for example "हिन्दी" or "العربية".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Which way its text runs, for the editor. Null (the default) works it out from <see cref="Code"/>: right to left
    /// for Arabic, Persian, Hebrew, Urdu, Pashto, Sindhi, Uyghur, Yiddish, Dhivehi, Central Kurdish and any tag with a
    /// right-to-left script such as "ku-Arab"; left to right otherwise.
    /// </summary>
    public TextDirection? Direction { get; set; }

    /// <summary>The direction in effect: <see cref="Direction"/> or the one worked out from the code.</summary>
    /// <returns>Left to right or right to left.</returns>
    public TextDirection GetDirection()
    {
        if (Direction is { } direction)
        {
            return direction;
        }

        var parts = (Code ?? string.Empty).Split('-', '_');
        if (parts.Skip(1).FirstOrDefault(x => x.Length == 4) is { } script)
        {
            return RtlScripts.Contains(script) ? TextDirection.Rtl : TextDirection.Ltr;
        }

        return RtlLanguages.Contains(parts[0]) ? TextDirection.Rtl : TextDirection.Ltr;
    }
}

/// <summary>Picture limits, checked when a picture is uploaded through the endpoints.</summary>
public sealed class ImageOptions
{
    /// <summary>The largest picture in bytes. 1 KiB to 5 MiB; default 1 MiB (what the phone apps download).</summary>
    public long MaxBytes { get; set; } = 1024 * 1024;

    /// <summary>The width-to-height ratio the editor asks for, "W:H". Default "2:1".</summary>
    public string AspectRatio { get; set; } = "2:1";

    /// <summary>
    /// True refuses pictures whose shape is not <see cref="AspectRatio"/> (within 5%). False (the default) accepts
    /// them with a warning, since phones crop the picture anyway.
    /// </summary>
    public bool EnforceAspectRatio { get; set; }

    /// <summary>The narrowest picture in pixels. 1 to 4,096; default 300.</summary>
    public int MinWidth { get; set; } = 300;

    /// <summary>The widest picture in pixels. 100 to 8,192; default 2,048.</summary>
    public int MaxWidth { get; set; } = 2048;

    /// <summary>The tallest picture in pixels. 100 to 8,192; default 2,048.</summary>
    public int MaxHeight { get; set; } = 2048;

    /// <summary>
    /// The exact size an image processor (such as Hexta.PushCampaigns.Images.SkiaSharp) makes every upload: width.
    /// Default 1,024 (Android's big picture is 2:1).
    /// </summary>
    public int TargetWidth { get; set; } = 1024;

    /// <summary>The exact height an image processor makes every upload. Default 512.</summary>
    public int TargetHeight { get; set; } = 512;

    /// <summary>The JPEG quality an image processor starts at, stepping down by 5 until the file fits <see cref="MaxBytes"/>. Default 82.</summary>
    public int JpegQuality { get; set; } = 82;

    /// <summary>The lowest JPEG quality an image processor goes to. Default 60.</summary>
    public int MinJpegQuality { get; set; } = 60;

    /// <summary>
    /// The largest file accepted for upload when an image processor is registered (it shrinks it to
    /// <see cref="MaxBytes"/>). 1 KiB to 25 MiB; default 10 MiB. Without a processor, <see cref="MaxBytes"/> applies.
    /// </summary>
    public long MaxUploadBytes { get; set; } = 10 * 1024 * 1024;
}

/// <summary>
/// Text limits, counted in characters as people see them (text elements), so a Tamil, Hindi or Arabic letter
/// with its vowel signs, or an emoji, counts once whatever its size in UTF-16 or UTF-8.
/// </summary>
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
    /// <summary>
    /// Days the per-recipient results and the open and delivery events of a sent campaign are kept, counted from when
    /// it was sent. 7 to 3,650; default 90. After that the campaign keeps only its totals
    /// (<see cref="PushCampaign.ArchivedTotals"/>), for ever. The endpoints package's background service removes them.
    /// </summary>
    public int ResultsDays { get; set; } = 90;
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
    /// never logged. Changing it makes tokens already sent unusable. Required in every environment except Development,
    /// where the endpoints package (AddCampaignEndpoints or AddCampaignDispatcherService) uses a temporary key for the
    /// process with a warning when it is missing.
    /// </summary>
    public string? OpenTokenKey { get; set; }

    /// <summary>How long an open token is accepted after the push is sent, in days. 1 to 365; default 30.</summary>
    public int OpenTokenDays { get; set; } = 30;

    /// <summary>
    /// Open and delivery reports accepted per minute (they need no sign-in). 10 to 100,000; default 300. Counted per
    /// open token (each person's push), and refused reports (forged or expired tokens) also per network address, so
    /// phones behind one proxy or carrier address don't share one count. More get HTTP 429. Behind a reverse proxy,
    /// let the application see the client's address (<c>app.UseForwardedHeaders()</c>).
    /// </summary>
    public int ReceiptsPerMinute { get; set; } = 300;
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

    /// <summary>
    /// Minutes to keep trying people whose push failed for a passing reason (rate limit, provider outage, network
    /// failure), counted from when the campaign could first go to them. They are tried again about every 5 minutes, or
    /// later when the provider asks for it, and recorded as failed when this time is over. People who already got the
    /// push don't get it again, and timeouts are not retried (the push may have arrived). 0 to 1,440; default 60;
    /// 0 records the failure at once.
    /// </summary>
    public int RetryMinutes { get; set; } = 60;
}

/// <summary>A word replaced per recipient in a campaign's title and text, such as <c>{FirstName}</c>.</summary>
public sealed class PersonalisationOptions
{
    /// <summary>The word between braces, letters and digits. Default "FirstName".</summary>
    public string Token { get; set; } = "FirstName";

    /// <summary>The fact in <see cref="PushRecipient.Facts"/> it is replaced with. Default "firstName".</summary>
    public string Fact { get; set; } = "firstName";

    /// <summary>
    /// What it becomes when the person has no such fact and <see cref="Fallbacks"/> has nothing for their language.
    /// Default "there" ("Hi {FirstName}" → "Hi there").
    /// </summary>
    public string Fallback { get; set; } = "there";

    /// <summary>The fallback per language code, for example "ta" → "நண்பரே". Matched like recipients' languages.</summary>
    public IDictionary<string, string> Fallbacks { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}
