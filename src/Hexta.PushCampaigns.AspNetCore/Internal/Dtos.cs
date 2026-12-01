using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hexta.PushCampaigns.AspNetCore.Internal;

// The HTTP contract's shapes (docs/http-api.md). JSON is camelCase; times are ISO 8601 UTC; enums are lower-case
// strings. Requests are read with the package's own options, so the application's JSON settings never change them.

internal static class PushJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };
}

internal sealed record ContentDto(
    string? Language,
    string? Title,
    string? Body,
    string? ImageUrl,
    string? ImageKey,
    string? ImageUrlDark,
    string? ImageKeyDark,
    string? Link);

internal sealed record ConditionDto(string? Key, string? Op, IReadOnlyList<string>? Values, int? Days);

internal sealed record AudienceDto(IReadOnlyList<string>? Devices, IReadOnlyList<ConditionDto>? Conditions);

internal sealed record CampaignWriteDto(string? Name, IReadOnlyList<ContentDto>? Content, AudienceDto? Audience, string? Festival);

internal sealed record CampaignDto(
    Guid Id,
    string Name,
    string Status,
    IReadOnlyList<ContentDto> Content,
    AudienceDto Audience,
    DateTimeOffset? ScheduledAtUtc,
    DateTimeOffset? NotBeforeUtc,
    DateTimeOffset? SentAtUtc,
    DateTimeOffset CreatedAtUtc,
    string? CreatedBy,
    string? ScheduledBy,
    string? Festival,
    int? Targeted);

internal sealed record CampaignListItemDto(
    Guid Id,
    string Name,
    string Status,
    DateTimeOffset? ScheduledAtUtc,
    DateTimeOffset? SentAtUtc,
    int? AudienceCount,
    int Sent,
    int Delivered,
    int Opened);

internal sealed record PageDto<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

internal sealed record ScheduleDto(DateTimeOffset? SendAtUtc, bool? Confirm);

internal sealed record TestDto(IReadOnlyList<string>? RecipientIds);

internal sealed record TestResultDto(int Devices, int Sent, int Failed, string? Error);

internal sealed record CountDto(IReadOnlyList<ConditionDto>? Conditions, IReadOnlyList<string>? Devices);

internal sealed record CountResultDto(int People, int Devices, int SkippedOptedOut, int SkippedCap);

internal sealed record DeviceDto(string? Token, string? Platform, string? Language, string? TimeZone, SubscriptionDto? Subscription);

internal sealed record SubscriptionDto(string? Endpoint, string? P256dh, string? Auth);

internal sealed record RemoveDeviceDto(string? Token, SubscriptionDto? Subscription);

internal sealed record PreferencesDto(bool? Offers, string? Language, string? TimeZone);

internal sealed record ReceiptDto(Guid? CampaignId, string? OpenToken);

internal sealed record ActionDto(Guid? CampaignId, string? Action);

internal sealed record FestivalDto(string Key, string Name, DateOnly Date, IReadOnlyList<string> States, bool DateConfirmed);

internal sealed record ImageResultDto(string Key, string Url, int Width, int Height, long Bytes, string ContentType, string Theme, IReadOnlyList<string> Warnings);

internal sealed record CountsDto(int Sent, int Delivered, int Opened, int Failed, double? DeliveredRate, double? OpenedRate);

internal sealed record LanguageCountsDto(string Language, int Sent, int Delivered, int Opened, int Failed, double? DeliveredRate, double? OpenedRate);

internal sealed record DeviceCountsDto(string Device, int Sent, int Delivered, int Opened, int Failed, double? DeliveredRate, double? OpenedRate);

internal sealed record DayCountsDto(string Date, int Sent, int Delivered, int Opened, int Failed, double? DeliveredRate, double? OpenedRate);

internal sealed record HourCountsDto(string HourUtc, int Sent, int Delivered, int Opened, int Failed, double? DeliveredRate, double? OpenedRate);

internal sealed record ReasonCountDto(string Reason, int Count);

internal sealed record TotalsDto(
    int Targeted,
    int Sent,
    int Delivered,
    int Opened,
    int Failed,
    int Skipped,
    int Actions,
    double? DeliveredRate,
    double? OpenedRate,
    IReadOnlyDictionary<string, int> ActionsByName);

internal sealed record ProgressDto(int Done, int Total);

internal sealed record ReportDto(
    string Status,
    ProgressDto? Progress,
    string State,
    DateTimeOffset? NextAtUtc,
    bool Archived,
    TotalsDto Totals,
    IReadOnlyList<ReasonCountDto> SkippedByReason,
    IReadOnlyList<ReasonCountDto> FailedByReason,
    IReadOnlyList<LanguageCountsDto> ByLanguage,
    IReadOnlyList<DeviceCountsDto> ByDevice,
    IReadOnlyList<DayCountsDto> ByDay,
    IReadOnlyList<HourCountsDto> ByHour);

internal sealed record PersonRowDto(
    string? Name,
    string Reference,
    string Status,
    string? Reason,
    string? Device,
    IReadOnlyList<string> Devices,
    string? Language,
    DateTimeOffset? AtUtc);
