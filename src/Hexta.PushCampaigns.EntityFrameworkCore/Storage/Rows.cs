namespace Hexta.PushCampaigns.EntityFrameworkCore.Storage;

// Database rows. Internal: the application never touches them, and their shape can change with a migration noted in
// the release notes. Times are UTC DateTime (portable across PostgreSQL, SQL Server and SQLite, where DateTimeOffset
// is not comparable in SQL); enums are stored as numbers.

/// <summary>A campaign. Its texts and conditions are JSON, saved and read with the campaign as one row.</summary>
internal sealed class CampaignRow
{
    public Guid Id { get; set; }

    public int SenderKind { get; set; }

    public string? TenantId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Status { get; set; }

    public string ContentsJson { get; set; } = "[]";

    public string AudienceJson { get; set; } = "[]";

    /// <summary>Device kinds as numbers separated by commas; empty for all.</summary>
    public string Devices { get; set; } = string.Empty;

    public string? Festival { get; set; }

    public DateTime? ScheduledFor { get; set; }

    public DateTime? NotBefore { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? SentAt { get; set; }

    public DateTime? LockedUntil { get; set; }

    public Guid? LeaseId { get; set; }

    public string? CreatedBy { get; set; }

    public string? ScheduledBy { get; set; }

    public int? Targeted { get; set; }

    /// <summary>The counts kept once the per-recipient rows are archived, as JSON; null before.</summary>
    public string? ArchivedTotalsJson { get; set; }
}

/// <summary>
/// What happened for one recipient of one campaign; also the send history the weekly cap counts (sender kind and
/// tenant are copied from the campaign so the count is one indexed query).
/// </summary>
internal sealed class ResultRow
{
    public Guid CampaignId { get; set; }

    public string RecipientId { get; set; } = string.Empty;

    public int SenderKind { get; set; }

    public string? TenantId { get; set; }

    public int Outcome { get; set; }

    public int? SkipReason { get; set; }

    public string? Error { get; set; }

    public string? Language { get; set; }

    /// <summary>Device kinds as numbers separated by commas.</summary>
    public string? DeviceKinds { get; set; }

    public int? FailureCategory { get; set; }

    public DateTime At { get; set; }
}

/// <summary>An open or an action.</summary>
internal sealed class EventRow
{
    public long Id { get; set; }

    public Guid CampaignId { get; set; }

    public string RecipientId { get; set; } = string.Empty;

    public int Kind { get; set; }

    public string? Action { get; set; }

    public DateTime At { get; set; }
}

/// <summary>A device token or browser subscription.</summary>
internal sealed class DeviceRow
{
    public long Id { get; set; }

    public int ScopeKind { get; set; }

    /// <summary>The tenant for customers; empty for the application's users (so the unique index works everywhere).</summary>
    public string TenantKey { get; set; } = string.Empty;

    public string RecipientId { get; set; } = string.Empty;

    public string Token { get; set; } = string.Empty;

    /// <summary>SHA-256 of the token in hex: tokens and subscriptions can be longer than an index allows.</summary>
    public string TokenHash { get; set; } = string.Empty;

    public int Platform { get; set; }

    public string? Language { get; set; }

    public DateTime FirstSeenAt { get; set; }

    public DateTime LastSeenAt { get; set; }

    public int Failures { get; set; }

    public string? TimeZone { get; set; }

    /// <summary>When the provider said the token is no longer registered; null while active.</summary>
    public DateTime? InactiveSince { get; set; }
}

/// <summary>A person's choices.</summary>
internal sealed class PreferenceRow
{
    public int ScopeKind { get; set; }

    public string TenantKey { get; set; } = string.Empty;

    public string RecipientId { get; set; } = string.Empty;

    public bool? OffersEnabled { get; set; }

    public string? Language { get; set; }

    public string? TimeZone { get; set; }

    public DateTime UpdatedAt { get; set; }
}
