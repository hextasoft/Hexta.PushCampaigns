namespace Hexta.PushCampaigns.Campaigns;

/// <summary>Who sends a campaign.</summary>
public enum PushSenderKind
{
    /// <summary>The application's owner, to the application's users.</summary>
    Platform = 0,

    /// <summary>One tenant (a business), to its own customers.</summary>
    Tenant = 1,
}

/// <summary>A kind of device.</summary>
public enum PushDeviceKind
{
    /// <summary>An Android phone or tablet.</summary>
    Android = 0,

    /// <summary>An iPhone or iPad.</summary>
    Ios = 1,

    /// <summary>A web browser (Web Push).</summary>
    Browser = 2,
}

/// <summary>The sender of a campaign and the person using the editor.</summary>
/// <param name="Kind">Platform or tenant.</param>
/// <param name="TenantId">The tenant, for <see cref="PushSenderKind.Tenant"/>; null for the platform.</param>
/// <param name="UserId">The person using the editor: their own devices get test sends. Null when unknown.</param>
public sealed record PushSender(PushSenderKind Kind, string? TenantId, string? UserId)
{
    /// <summary>The platform, with the person using the editor.</summary>
    /// <param name="userId">The person using the editor, or null.</param>
    /// <returns>The sender.</returns>
    public static PushSender Platform(string? userId = null) => new(PushSenderKind.Platform, null, userId);

    /// <summary>A tenant, with the person using the editor.</summary>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="userId">The person using the editor, or null.</param>
    /// <returns>The sender.</returns>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is null or empty.</exception>
    public static PushSender Tenant(string tenantId, string? userId = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(tenantId);
        return new(PushSenderKind.Tenant, tenantId, userId);
    }
}

/// <summary>
/// Whose devices and preferences: the application's users (<see cref="PushSenderKind.Platform"/>, no tenant), or one
/// tenant's customers (<see cref="PushSenderKind.Tenant"/> with its id).
/// </summary>
/// <param name="Kind">Users or a tenant's customers.</param>
/// <param name="TenantId">The tenant, for customers; null for users.</param>
public sealed record AudienceScope(PushSenderKind Kind, string? TenantId)
{
    /// <summary>The application's users.</summary>
    public static AudienceScope Users { get; } = new(PushSenderKind.Platform, null);

    /// <summary>One tenant's customers.</summary>
    /// <param name="tenantId">The tenant.</param>
    /// <returns>The scope.</returns>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is null or empty.</exception>
    public static AudienceScope CustomersOf(string tenantId)
    {
        ArgumentException.ThrowIfNullOrEmpty(tenantId);
        return new(PushSenderKind.Tenant, tenantId);
    }

    /// <summary>The people a sender reaches.</summary>
    /// <param name="sender">The sender.</param>
    /// <returns><see cref="Users"/> for the platform, the tenant's customers for a tenant.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sender"/> is null.</exception>
    public static AudienceScope For(PushSender sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        return sender.Kind == PushSenderKind.Tenant ? CustomersOf(sender.TenantId!) : Users;
    }
}

/// <summary>One person a sender may reach, as the application knows them.</summary>
/// <param name="RecipientId">The application's id for the person (a user or a customer). Unique within its scope.</param>
/// <param name="TenantId">The tenant the person belongs to, or null.</param>
/// <param name="Language">The person's language as the application knows it, or null.</param>
/// <param name="Facts">Dimension key → value, for example state=33 or plan=gold. Dates in ISO 8601.</param>
/// <param name="TimeZone">
/// The person's time zone as the application knows it (an IANA id such as "Asia/Dubai"), or null. Quiet hours follow
/// the person's own clock: their preference, then this, then their device's, then <see cref="CampaignOptions.TimeZone"/>.
/// </param>
public sealed record PushRecipient(
    string RecipientId,
    string? TenantId,
    string? Language,
    IReadOnlyDictionary<string, string?> Facts,
    string? TimeZone = null);

/// <summary>A value to pick in the editor.</summary>
/// <param name="Value">The value stored in conditions and compared with facts.</param>
/// <param name="Label">What the editor shows.</param>
public sealed record PushOption(string Value, string Label);

/// <summary>A device that can receive pushes.</summary>
/// <param name="Scope">Users, or a tenant's customers.</param>
/// <param name="RecipientId">Whose device it is.</param>
/// <param name="Token">The provider's token (a Web Push subscription for browsers, serialised by the provider).</param>
/// <param name="Kind">Android, iPhone or browser.</param>
/// <param name="Language">
/// The device's or browser's language, or null. When saved with <see cref="IPushCampaignStore.UpsertDeviceAsync"/>:
/// null keeps the stored language, an empty string clears it.
/// </param>
/// <param name="RegisteredAt">When it registered or was last refreshed (last seen).</param>
/// <param name="Failures">Campaign sends to this device that failed in a row; a successful send resets it. Kept by the store.</param>
/// <param name="TimeZone">
/// The device's or browser's time zone (IANA id), or null. When saved: null keeps the stored zone, an empty string
/// clears it.
/// </param>
/// <param name="InactiveSince">
/// When the provider said the token is no longer registered, or null while it is active. Kept by the store; inactive
/// devices are never sent to and only <see cref="IPushCampaignStore.FindDevicesAsync"/> returns them.
/// </param>
public sealed record PushDevice(
    AudienceScope Scope,
    string RecipientId,
    string Token,
    PushDeviceKind Kind,
    string? Language,
    DateTimeOffset RegisteredAt,
    int Failures = 0,
    string? TimeZone = null,
    DateTimeOffset? InactiveSince = null)
{
    /// <summary>True while the device can be sent to: the provider has not said it is gone.</summary>
    public bool IsActive => InactiveSince is null;
}

/// <summary>A person's choices about campaign pushes.</summary>
/// <param name="Scope">Users, or a tenant's customers.</param>
/// <param name="RecipientId">The person.</param>
/// <param name="OffersEnabled">
/// True: yes to offers. False: no. Null: not chosen — allowed for senders that don't require opt-in.
/// </param>
/// <param name="Language">The language the person picked, or null to follow the device.</param>
/// <param name="TimeZone">The time zone the person picked (IANA id, for quiet hours), or null to follow the device.</param>
public sealed record PushPreference(AudienceScope Scope, string RecipientId, bool? OffersEnabled, string? Language, string? TimeZone = null);

/// <summary>How a <see cref="DimensionType.DaysAgo"/> condition compares.</summary>
public enum DaysComparison
{
    /// <summary>The date is within the last N days.</summary>
    WithinLast = 0,

    /// <summary>The date is not within the last N days (or there is no date).</summary>
    NotWithinLast = 1,
}

/// <summary>
/// One audience rule. All of a campaign's conditions must match; values within one condition are alternatives.
/// </summary>
/// <param name="DimensionKey">The dimension's key.</param>
/// <param name="Values">The values to match (MultiSelect, Choice, Language, Device).</param>
/// <param name="Comparison">For DaysAgo dimensions.</param>
/// <param name="Days">For DaysAgo dimensions: N.</param>
/// <param name="Exclude">
/// MultiSelect dimensions only: true matches people whose value is <b>not</b> one of the values, including people
/// with no value (the HTTP API's <c>notIn</c>).
/// </param>
public sealed record AudienceCondition(
    string DimensionKey,
    IReadOnlyList<string> Values,
    DaysComparison? Comparison = null,
    int? Days = null,
    bool Exclude = false);

/// <summary>
/// A campaign's audience, passed to <see cref="IPushAudienceSource"/> so the application can narrow the people it
/// reads from its own database. Only a hint: the engine applies every condition itself, so an adapter may ignore it,
/// and an adapter that uses it must never leave out someone who matches.
/// </summary>
/// <param name="Conditions">The campaign's conditions; empty for everyone.</param>
/// <param name="Devices">The device kinds the campaign reaches, already narrowed to the sender's.</param>
public sealed record PushAudienceHint(IReadOnlyList<AudienceCondition> Conditions, IReadOnlyList<PushDeviceKind> Devices);

/// <summary>What a campaign says in one language.</summary>
/// <param name="Language">The language code.</param>
/// <param name="Title">The title.</param>
/// <param name="Body">The text.</param>
/// <param name="ImageUrl">A picture as an https address, or null. <paramref name="ImageKey"/> is preferred.</param>
/// <param name="Link">
/// Where a tap goes: the key of a configured link (<see cref="CampaignOptions.Links"/>, for example "plan"), an https
/// address, or null.
/// </param>
/// <param name="ImageKey">
/// A picture uploaded to the application's <see cref="IPushImageStore"/>, by its key; the address is asked of the
/// store when the campaign goes out (so signed addresses are fresh). Wins over <paramref name="ImageUrl"/>.
/// </param>
/// <param name="DarkImageKey">The picture for phones in dark mode, by key, or null to use the light one.</param>
/// <param name="DarkImageUrl">The picture for dark mode as an https address, or null.</param>
public sealed record CampaignContent(
    string Language,
    string Title,
    string Body,
    Uri? ImageUrl = null,
    string? Link = null,
    string? ImageKey = null,
    string? DarkImageKey = null,
    Uri? DarkImageUrl = null);

/// <summary>Where a campaign is in its life.</summary>
public enum CampaignStatus
{
    /// <summary>Being written; can change.</summary>
    Draft = 0,

    /// <summary>Waiting for its time.</summary>
    Scheduled = 1,

    /// <summary>Going out now.</summary>
    Sending = 2,

    /// <summary>Done.</summary>
    Sent = 3,

    /// <summary>Stopped before it went out.</summary>
    Cancelled = 4,
}

/// <summary>A push campaign.</summary>
public sealed record PushCampaign
{
    /// <summary>The campaign's id.</summary>
    public required Guid Id { get; init; }

    /// <summary>Who sends it.</summary>
    public required PushSender Sender { get; init; }

    /// <summary>A name for the sender's list, not shown to recipients.</summary>
    public required string Name { get; init; }

    /// <summary>The text per language; one is in the default language.</summary>
    public required IReadOnlyList<CampaignContent> Contents { get; init; }

    /// <summary>Who gets it. Empty means everyone the sender reaches.</summary>
    public IReadOnlyList<AudienceCondition> Audience { get; init; } = [];

    /// <summary>The kinds of device it goes to. Empty means every kind the sender reaches.</summary>
    public IReadOnlyList<PushDeviceKind> Devices { get; init; } = [];

    /// <summary>The festival it was written for (a key such as "pongal"), or null.</summary>
    public string? Festival { get; init; }

    /// <summary>Where it is in its life.</summary>
    public CampaignStatus Status { get; init; } = CampaignStatus.Draft;

    /// <summary>When it should go out.</summary>
    public DateTimeOffset? ScheduledFor { get; init; }

    /// <summary>Set when some people wait (quiet hours, or another try after a passing failure): it continues at or after this time.</summary>
    public DateTimeOffset? NotBefore { get; init; }

    /// <summary>When it was created.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>The person who created it (<see cref="PushSender.UserId"/> at the time), or null.</summary>
    public string? CreatedBy { get; init; }

    /// <summary>The person who last scheduled it, or null.</summary>
    public string? ScheduledBy { get; init; }

    /// <summary>When it finished going out.</summary>
    public DateTimeOffset? SentAt { get; init; }

    /// <summary>
    /// While <see cref="CampaignStatus.Sending"/>: the dispatcher run sending it holds it until this time and renews
    /// the hold after every chunk. A campaign still sending after this time was left by a stopped run; the next run
    /// resumes it, sending only to recipients with no recorded result.
    /// </summary>
    public DateTimeOffset? LockedUntil { get; init; }

    /// <summary>The dispatcher run holding <see cref="LockedUntil"/>. Set by the store.</summary>
    public Guid? LeaseId { get; init; }

    /// <summary>Recipients who matched the audience when it went out (set by the dispatcher), for "n of N" progress.</summary>
    public int? Targeted { get; init; }

    /// <summary>
    /// The counts kept after the per-recipient rows were removed (<see cref="RetentionOptions.ResultsDays"/>); null
    /// while the rows are kept.
    /// </summary>
    public CampaignTotals? ArchivedTotals { get; init; }
}

/// <summary>What the person writing a campaign gives: everything except its schedule.</summary>
/// <param name="Name">A name for the sender's list.</param>
/// <param name="Contents">The text per language.</param>
/// <param name="Audience">The conditions.</param>
/// <param name="Devices">The device kinds; null or empty for every kind the sender reaches.</param>
/// <param name="Festival">The festival key it is written for, or null.</param>
public sealed record CampaignDraft(
    string Name,
    IReadOnlyList<CampaignContent> Contents,
    IReadOnlyList<AudienceCondition> Audience,
    IReadOnlyList<PushDeviceKind>? Devices = null,
    string? Festival = null);

/// <summary>What happened for one recipient.</summary>
public enum RecipientOutcome
{
    /// <summary>At least one of their devices accepted it.</summary>
    Sent = 0,

    /// <summary>Every device failed.</summary>
    Failed = 1,

    /// <summary>Not sent, for <see cref="SkipReason"/>.</summary>
    Skipped = 2,
}

/// <summary>Why a recipient was not sent a campaign.</summary>
public enum SkipReason
{
    /// <summary>They said no to offers.</summary>
    OptedOut = 0,

    /// <summary>The sender needs a yes and they never gave one.</summary>
    NotOptedIn = 1,

    /// <summary>They already had <see cref="CampaignOptions.WeeklyCap"/> campaign pushes in 7 days.</summary>
    WeeklyCap = 2,

    /// <summary>They already had the tenant's weekly allowance.</summary>
    TenantCap = 3,

    /// <summary>No device of a kind the campaign reaches.</summary>
    NoDevice = 4,

    /// <summary>Devices of a reached kind, but none in a language the campaign's Language condition allows.</summary>
    NoLanguage = 5,
}

/// <summary>The result of a campaign for one recipient.</summary>
/// <param name="CampaignId">The campaign.</param>
/// <param name="RecipientId">The recipient.</param>
/// <param name="Outcome">Sent, failed or skipped.</param>
/// <param name="SkipReason">Why it was skipped, for <see cref="RecipientOutcome.Skipped"/>.</param>
/// <param name="Error">The provider's error, for <see cref="RecipientOutcome.Failed"/>.</param>
/// <param name="At">When.</param>
/// <param name="Language">The language it went in (sent and failed results), or null.</param>
/// <param name="DeviceKinds">The kinds of device it went to (sent and failed results), or null.</param>
/// <param name="FailureCategory">Why it failed (the provider's error category), for failed results.</param>
public sealed record CampaignRecipientResult(
    Guid CampaignId,
    string RecipientId,
    RecipientOutcome Outcome,
    SkipReason? SkipReason,
    string? Error,
    DateTimeOffset At,
    string? Language = null,
    IReadOnlyList<PushDeviceKind>? DeviceKinds = null,
    PushErrorCategory? FailureCategory = null);

/// <summary>Counts for one campaign, for lists.</summary>
/// <param name="Sent">Recipients sent to.</param>
/// <param name="Failed">Recipients every device failed for.</param>
/// <param name="Skipped">Recipients skipped.</param>
/// <param name="Opened">Recipients who opened it.</param>
/// <param name="Delivered">Recipients whose device confirmed it arrived (opening counts as arrived).</param>
public sealed record CampaignTotals(int Sent, int Failed, int Skipped, int Opened, int Delivered = 0);

/// <summary>One page of a sender's campaigns.</summary>
/// <param name="Items">The campaigns on the page, newest first.</param>
/// <param name="Total">How many there are in all.</param>
public sealed record CampaignPage(IReadOnlyList<PushCampaign> Items, int Total);

/// <summary>One page of a campaign's per-recipient results.</summary>
/// <param name="Items">The results on the page, by recipient id.</param>
/// <param name="Total">How many there are in all.</param>
public sealed record CampaignResultPage(IReadOnlyList<CampaignRecipientResult> Items, int Total);

/// <summary>Something a recipient did with a campaign.</summary>
public enum CampaignEventKind
{
    /// <summary>They tapped the notification.</summary>
    Opened = 0,

    /// <summary>They did what it asked (the application reports it, with a name).</summary>
    Action = 1,

    /// <summary>Their device confirmed it arrived (best effort: see the delivery receipt in the HTTP API).</summary>
    Delivered = 2,
}

/// <summary>Something a recipient did with a campaign.</summary>
/// <param name="CampaignId">The campaign.</param>
/// <param name="RecipientId">The recipient.</param>
/// <param name="Kind">Opened, or an action.</param>
/// <param name="Action">The action's name, for <see cref="CampaignEventKind.Action"/>.</param>
/// <param name="At">When.</param>
public sealed record CampaignEvent(Guid CampaignId, string RecipientId, CampaignEventKind Kind, string? Action, DateTimeOffset At);

/// <summary>How a campaign did.</summary>
/// <param name="Sent">Recipients sent to.</param>
/// <param name="Failed">Recipients every device failed for.</param>
/// <param name="Skipped">Recipients skipped, by reason.</param>
/// <param name="Opened">Recipients who opened it (each counted once).</param>
/// <param name="Actions">Recipients who did each action (each counted once per action).</param>
/// <param name="Delivered">Recipients whose device confirmed it arrived; opening counts as arrived.</param>
/// <param name="FailedBy">Failed recipients by the provider's error category.</param>
/// <param name="Targeted">Recipients who matched the audience: sent, failed and skipped.</param>
public sealed record CampaignSummary(
    int Sent,
    int Failed,
    IReadOnlyDictionary<SkipReason, int> Skipped,
    int Opened,
    IReadOnlyDictionary<string, int> Actions,
    int Delivered = 0,
    IReadOnlyDictionary<PushErrorCategory, int>? FailedBy = null,
    int Targeted = 0);

/// <summary>Counts for one part of a campaign's results: a language, a device kind or a day.</summary>
/// <param name="Key">The language code, the device kind ("android", "ios", "browser") or the day ("yyyy-MM-dd").</param>
/// <param name="Sent">Recipients sent to.</param>
/// <param name="Failed">Recipients every device failed for.</param>
/// <param name="Opened">Recipients who opened it (by day: the day they opened it).</param>
/// <param name="Delivered">Recipients whose device confirmed it arrived (opening counts as arrived).</param>
public sealed record CampaignBreakdown(string Key, int Sent, int Failed, int Opened, int Delivered = 0);

/// <summary>How a campaign did, in all and in parts.</summary>
/// <param name="Totals">The whole campaign.</param>
/// <param name="ByLanguage">By the language people were sent.</param>
/// <param name="ByDevice">By kind of device (a person with two kinds counts in both).</param>
/// <param name="ByDay">By day in the default time zone ("yyyy-MM-dd"): sends by the time sent, opens and deliveries by the time reported.</param>
/// <param name="ByHour">The same by hour in UTC: the start of the hour, "yyyy-MM-ddTHH:00:00Z".</param>
public sealed record CampaignReport(
    CampaignSummary Totals,
    IReadOnlyList<CampaignBreakdown> ByLanguage,
    IReadOnlyList<CampaignBreakdown> ByDevice,
    IReadOnlyList<CampaignBreakdown> ByDay,
    IReadOnlyList<CampaignBreakdown> ByHour);

/// <summary>How many a campaign would reach now.</summary>
/// <param name="People">Recipients it would be sent to.</param>
/// <param name="Devices">Their devices it would be sent to.</param>
/// <param name="SkippedOptedOut">Matching people left out because they said no, or never said yes where a yes is needed.</param>
/// <param name="SkippedCap">Matching people left out by the weekly or per-tenant cap.</param>
public sealed record AudienceEstimate(int People, int Devices, int SkippedOptedOut = 0, int SkippedCap = 0);

/// <summary>What one dispatch run did.</summary>
/// <param name="Sent">Campaigns that went out, with their summaries.</param>
/// <param name="Deferred">Campaigns that still have people to send to, with the time they continue: people in their quiet hours, or people whose push failed for a passing reason.</param>
public sealed record DispatchReport(
    IReadOnlyList<(Guid CampaignId, CampaignSummary Summary)> Sent,
    IReadOnlyList<(Guid CampaignId, DateTimeOffset NotBefore)> Deferred);

/// <summary>What kind of problem a <see cref="CampaignValidationException"/> reports.</summary>
public enum CampaignProblemKind
{
    /// <summary>The input doesn't fit the configuration (HTTP 400).</summary>
    Invalid = 0,

    /// <summary>No such campaign for this sender (HTTP 404).</summary>
    NotFound = 1,

    /// <summary>The campaign's state doesn't allow it, for example it is already sending (HTTP 409).</summary>
    Conflict = 2,

    /// <summary>This kind of sender is turned off (HTTP 403).</summary>
    Forbidden = 3,
}

/// <summary>
/// A campaign's text, audience or schedule doesn't fit the configuration, or its state doesn't allow the change
/// (see <see cref="Kind"/>).
/// </summary>
public sealed class CampaignValidationException : Exception
{
    /// <summary>Creates the exception.</summary>
    public CampaignValidationException()
        : this([])
    {
    }

    /// <summary>Creates the exception with one problem.</summary>
    /// <param name="message">The problem.</param>
    public CampaignValidationException(string message)
        : this([message])
    {
    }

    /// <summary>Creates the exception with one problem and its cause.</summary>
    /// <param name="message">The problem.</param>
    /// <param name="innerException">The cause.</param>
    public CampaignValidationException(string message, Exception innerException)
        : base(message, innerException) => Problems = [message];

    /// <summary>Creates the exception with every problem found.</summary>
    /// <param name="problems">The problems.</param>
    public CampaignValidationException(IReadOnlyList<string> problems)
        : base(problems.Count == 0 ? "The campaign is not valid." : string.Join(" ", problems)) => Problems = problems;

    /// <summary>Creates the exception with one problem of a given kind.</summary>
    /// <param name="kind">The kind of problem.</param>
    /// <param name="message">The problem.</param>
    public CampaignValidationException(CampaignProblemKind kind, string message)
        : this([message]) => Kind = kind;

    /// <summary>Every problem found.</summary>
    public IReadOnlyList<string> Problems { get; }

    /// <summary>The kind of problem; <see cref="CampaignProblemKind.Invalid"/> unless said otherwise.</summary>
    public CampaignProblemKind Kind { get; }
}

/// <summary>
/// Keys in <see cref="PushNotification.Data"/> of every campaign push, for apps and service workers. Android pushes
/// are data-only, so the app builds the notification from these keys; iPhone and browser pushes carry the title,
/// body and picture as the visible notification as well.
/// </summary>
public static class CampaignDataKeys
{
    /// <summary>The campaign's id ("D" format), to report opens and actions. Also on test sends.</summary>
    public const string CampaignId = "campaignId";

    /// <summary>The title in the recipient's language.</summary>
    public const string Title = "title";

    /// <summary>The text in the recipient's language.</summary>
    public const string Body = "body";

    /// <summary>The picture's https address (light mode; the dark one when only that exists); left out when there is none.</summary>
    public const string Image = "image";

    /// <summary>The picture for dark mode (https); left out when it is the same as <see cref="Image"/>, which apps show then.</summary>
    public const string ImageDark = "imageDark";

    /// <summary>
    /// Where a tap goes: a configured link key (for example "plan"; the app maps it to its own page) or an https
    /// address. Left out when the campaign has no link. On browser pushes whose page is a full https address (an
    /// https link, or a key with <see cref="CampaignOptions.LinkBaseUrl"/> set), the page is the notification's
    /// <see cref="PushNotification.Link"/> instead, which the providers write here as the full address (and which
    /// Angular's service worker and Firebase open on a tap). Phones always get the key or address as it is.
    /// </summary>
    public const string Link = "link";

    /// <summary>
    /// Browser pushes only: the page a tap opens, already resolved, so a service worker needs no list of link keys.
    /// An https address link as it is; a link key becomes <see cref="CampaignOptions.LinkBaseUrl"/> plus the key's
    /// path (an absolute https address), or the path alone ("/plan") when no base address is configured, which a
    /// service worker resolves against its own origin. Left out when the campaign has no link or the key is no longer
    /// configured. Service workers should open this address.
    /// </summary>
    public const string Url = "url";

    /// <summary>The Android notification channel (<see cref="ChannelOptions.AndroidChannelId"/>, "offers" by default).</summary>
    public const string Channel = "channel";

    /// <summary>
    /// A signed token for reporting the open without signing in: the campaign, the recipient and an expiry, signed
    /// with HMAC-SHA256 and <see cref="EndpointOptions.OpenTokenKey"/>. Left out on test sends.
    /// </summary>
    public const string OpenToken = "openToken";

    /// <summary>"1" on test sends: apps should not report opens or actions for them.</summary>
    public const string Test = "test";
}
