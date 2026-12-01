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
public sealed record PushRecipient(
    string RecipientId,
    string? TenantId,
    string? Language,
    IReadOnlyDictionary<string, string?> Facts);

/// <summary>A value to pick in the editor.</summary>
/// <param name="Value">The value stored in conditions and compared with facts.</param>
/// <param name="Label">What the editor shows.</param>
public sealed record PushOption(string Value, string Label);

/// <summary>A device that can receive pushes.</summary>
/// <param name="Scope">Users, or a tenant's customers.</param>
/// <param name="RecipientId">Whose device it is.</param>
/// <param name="Token">The provider's token (a Web Push subscription for browsers, serialised by the provider).</param>
/// <param name="Kind">Android, iPhone or browser.</param>
/// <param name="Language">The device's or browser's language when it registered, or null.</param>
/// <param name="RegisteredAt">When it registered or was last refreshed.</param>
public sealed record PushDevice(
    AudienceScope Scope,
    string RecipientId,
    string Token,
    PushDeviceKind Kind,
    string? Language,
    DateTimeOffset RegisteredAt);

/// <summary>A person's choices about campaign pushes.</summary>
/// <param name="Scope">Users, or a tenant's customers.</param>
/// <param name="RecipientId">The person.</param>
/// <param name="OffersEnabled">
/// True: yes to offers. False: no. Null: not chosen — allowed for senders that don't require opt-in.
/// </param>
/// <param name="Language">The language the person picked, or null to follow the device.</param>
public sealed record PushPreference(AudienceScope Scope, string RecipientId, bool? OffersEnabled, string? Language);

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
public sealed record AudienceCondition(
    string DimensionKey,
    IReadOnlyList<string> Values,
    DaysComparison? Comparison = null,
    int? Days = null);

/// <summary>What a campaign says in one language.</summary>
/// <param name="Language">The language code.</param>
/// <param name="Title">The title.</param>
/// <param name="Body">The text.</param>
/// <param name="ImageUrl">A picture, https, or null.</param>
/// <param name="Link">Where a tap goes: an https address or a path in the application ("/plan"), or null.</param>
public sealed record CampaignContent(string Language, string Title, string Body, Uri? ImageUrl = null, string? Link = null);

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

    /// <summary>Where it is in its life.</summary>
    public CampaignStatus Status { get; init; } = CampaignStatus.Draft;

    /// <summary>When it should go out.</summary>
    public DateTimeOffset? ScheduledFor { get; init; }

    /// <summary>Set when quiet hours held it back: it goes out at or after this time.</summary>
    public DateTimeOffset? NotBefore { get; init; }

    /// <summary>When it was created.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>When it finished going out.</summary>
    public DateTimeOffset? SentAt { get; init; }
}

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
}

/// <summary>The result of a campaign for one recipient.</summary>
/// <param name="CampaignId">The campaign.</param>
/// <param name="RecipientId">The recipient.</param>
/// <param name="Outcome">Sent, failed or skipped.</param>
/// <param name="SkipReason">Why it was skipped, for <see cref="RecipientOutcome.Skipped"/>.</param>
/// <param name="Error">The provider's error, for <see cref="RecipientOutcome.Failed"/>.</param>
/// <param name="At">When.</param>
public sealed record CampaignRecipientResult(
    Guid CampaignId,
    string RecipientId,
    RecipientOutcome Outcome,
    SkipReason? SkipReason,
    string? Error,
    DateTimeOffset At);

/// <summary>Something a recipient did with a campaign.</summary>
public enum CampaignEventKind
{
    /// <summary>They tapped the notification.</summary>
    Opened = 0,

    /// <summary>They did what it asked (the application reports it, with a name).</summary>
    Action = 1,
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
public sealed record CampaignSummary(
    int Sent,
    int Failed,
    IReadOnlyDictionary<SkipReason, int> Skipped,
    int Opened,
    IReadOnlyDictionary<string, int> Actions);

/// <summary>How many a campaign would reach now.</summary>
/// <param name="People">Recipients it would be sent to.</param>
/// <param name="Devices">Their devices it would be sent to.</param>
public sealed record AudienceEstimate(int People, int Devices);

/// <summary>What one dispatch run did.</summary>
/// <param name="Sent">Campaigns that went out, with their summaries.</param>
/// <param name="Deferred">Campaigns held back by quiet hours, with the time they will go.</param>
public sealed record DispatchReport(
    IReadOnlyList<(Guid CampaignId, CampaignSummary Summary)> Sent,
    IReadOnlyList<(Guid CampaignId, DateTimeOffset NotBefore)> Deferred);

/// <summary>A campaign's text, audience or schedule doesn't fit the configuration.</summary>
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

    /// <summary>Every problem found.</summary>
    public IReadOnlyList<string> Problems { get; }
}

/// <summary>Keys in <see cref="PushNotification.Data"/> of every campaign push, for apps and service workers.</summary>
public static class CampaignDataKeys
{
    /// <summary>The campaign's id ("D" format), to report opens and actions.</summary>
    public const string CampaignId = "campaignId";

    /// <summary>A path inside the application ("/plan") when the campaign links there; https links use <see cref="PushNotification.Link"/>.</summary>
    public const string Path = "path";

    /// <summary>"1" on test sends: apps should not report opens or actions for them.</summary>
    public const string Test = "test";
}
