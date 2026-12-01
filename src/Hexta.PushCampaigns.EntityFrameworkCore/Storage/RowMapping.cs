using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hexta.PushCampaigns.Campaigns;

namespace Hexta.PushCampaigns.EntityFrameworkCore.Storage;

/// <summary>Converts between the engine's records and the database rows.</summary>
internal static class RowMapping
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static JsonSerializerOptions Json => JsonOptions;

    public static DateTime ToDb(DateTimeOffset value) => value.UtcDateTime;

    public static DateTime? ToDb(DateTimeOffset? value) => value?.UtcDateTime;

    public static DateTimeOffset FromDb(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    public static DateTimeOffset? FromDb(DateTime? value) => value is { } time ? FromDb(time) : null;

    public static string TenantKey(AudienceScope scope) => scope.TenantId ?? string.Empty;

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Null keeps the stored value, an empty string clears it.</summary>
    public static string? Merge(string? given, string? stored) => given is null ? stored : given.Length == 0 ? null : given;

    public static string Kinds(IEnumerable<PushDeviceKind>? kinds) =>
        kinds is null ? string.Empty : string.Join(',', kinds.Select(x => ((int)x).ToString(CultureInfo.InvariantCulture)));

    public static IReadOnlyList<PushDeviceKind> Kinds(string? text) =>
        string.IsNullOrEmpty(text)
            ? []
            : [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => (PushDeviceKind)int.Parse(x, CultureInfo.InvariantCulture))];

    public static void Fill(CampaignRow row, PushCampaign campaign)
    {
        row.Id = campaign.Id;
        row.SenderKind = (int)campaign.Sender.Kind;
        row.TenantId = campaign.Sender.TenantId;
        row.Name = campaign.Name;
        row.Status = (int)campaign.Status;
        row.ContentsJson = JsonSerializer.Serialize(campaign.Contents.Select(ContentJson.From).ToList(), Json);
        row.AudienceJson = JsonSerializer.Serialize(campaign.Audience.Select(ConditionJson.From).ToList(), Json);
        row.Devices = Kinds(campaign.Devices);
        row.Festival = campaign.Festival;
        row.ScheduledFor = ToDb(campaign.ScheduledFor);
        row.NotBefore = ToDb(campaign.NotBefore);
        row.CreatedAt = ToDb(campaign.CreatedAt);
        row.SentAt = ToDb(campaign.SentAt);
        row.LockedUntil = ToDb(campaign.LockedUntil);
        row.LeaseId = campaign.LeaseId;
        row.CreatedBy = campaign.CreatedBy;
        row.ScheduledBy = campaign.ScheduledBy;
        row.Targeted = campaign.Targeted;
        row.ArchivedTotalsJson = campaign.ArchivedTotals is null ? null : JsonSerializer.Serialize(campaign.ArchivedTotals, Json);
    }

    public static PushCampaign ToCampaign(CampaignRow row) => new()
    {
        Id = row.Id,
        Sender = new PushSender((PushSenderKind)row.SenderKind, row.TenantId, null),
        Name = row.Name,
        Status = (CampaignStatus)row.Status,
        Contents = [.. (JsonSerializer.Deserialize<List<ContentJson>>(row.ContentsJson, Json) ?? []).Select(x => x.ToContent())],
        Audience = [.. (JsonSerializer.Deserialize<List<ConditionJson>>(row.AudienceJson, Json) ?? []).Select(x => x.ToCondition())],
        Devices = Kinds(row.Devices),
        Festival = row.Festival,
        ScheduledFor = FromDb(row.ScheduledFor),
        NotBefore = FromDb(row.NotBefore),
        CreatedAt = FromDb(row.CreatedAt),
        SentAt = FromDb(row.SentAt),
        LockedUntil = FromDb(row.LockedUntil),
        LeaseId = row.LeaseId,
        CreatedBy = row.CreatedBy,
        ScheduledBy = row.ScheduledBy,
        Targeted = row.Targeted,
        ArchivedTotals = row.ArchivedTotalsJson is null ? null : JsonSerializer.Deserialize<CampaignTotals>(row.ArchivedTotalsJson, Json),
    };

    public static CampaignRecipientResult ToResult(ResultRow row) => new(
        row.CampaignId,
        row.RecipientId,
        (RecipientOutcome)row.Outcome,
        row.SkipReason is { } reason ? (SkipReason)reason : null,
        row.Error,
        FromDb(row.At),
        row.Language,
        row.DeviceKinds is null ? null : Kinds(row.DeviceKinds),
        row.FailureCategory is { } category ? (PushErrorCategory)category : null);

    public static PushDevice ToDevice(DeviceRow row) => new(
        row.ScopeKind == (int)PushSenderKind.Tenant
            ? new AudienceScope(PushSenderKind.Tenant, row.TenantKey)
            : AudienceScope.Users,
        row.RecipientId,
        row.Token,
        (PushDeviceKind)row.Platform,
        row.Language,
        FromDb(row.LastSeenAt),
        row.Failures,
        row.TimeZone,
        FromDb(row.InactiveSince));

    public static PushPreference ToPreference(PreferenceRow row) => new(
        row.ScopeKind == (int)PushSenderKind.Tenant
            ? new AudienceScope(PushSenderKind.Tenant, row.TenantKey)
            : AudienceScope.Users,
        row.RecipientId,
        row.OffersEnabled,
        row.Language,
        row.TimeZone);

    public static CampaignEvent ToEvent(EventRow row) =>
        new(row.CampaignId, row.RecipientId, (CampaignEventKind)row.Kind, row.Action, FromDb(row.At));

    /// <summary>The stored shape of a text: plain names so a rename in the engine never breaks stored rows.</summary>
    private sealed record ContentJson(
        string Language,
        string Title,
        string Body,
        string? ImageUrl,
        string? Link,
        string? ImageKey = null,
        string? DarkImageKey = null,
        string? DarkImageUrl = null)
    {
        public static ContentJson From(CampaignContent content) =>
            new(content.Language, content.Title, content.Body, content.ImageUrl?.AbsoluteUri, content.Link, content.ImageKey, content.DarkImageKey, content.DarkImageUrl?.AbsoluteUri);

        public CampaignContent ToContent() =>
            new(Language, Title, Body, Address(ImageUrl), Link, ImageKey, DarkImageKey, Address(DarkImageUrl));

        private static Uri? Address(string? text) => text is null ? null : new Uri(text, UriKind.Absolute);
    }

    /// <summary>The stored shape of a condition.</summary>
    private sealed record ConditionJson(string Key, IReadOnlyList<string>? Values, int? Comparison, int? Days, bool Exclude)
    {
        public static ConditionJson From(AudienceCondition condition) =>
            new(condition.DimensionKey, condition.Values, (int?)condition.Comparison, condition.Days, condition.Exclude);

        public AudienceCondition ToCondition() =>
            new(Key, Values ?? [], Comparison is { } comparison ? (DaysComparison)comparison : null, Days, Exclude);
    }
}
