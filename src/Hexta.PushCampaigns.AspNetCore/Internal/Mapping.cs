using System.Globalization;
using Hexta.PushCampaigns.Campaigns;

namespace Hexta.PushCampaigns.AspNetCore.Internal;

/// <summary>Converts between the HTTP shapes and the engine's records.</summary>
internal static class Mapping
{
    public static string Name(CampaignStatus status) => status.ToString().ToLowerInvariant();

    public static string Name(PushDeviceKind kind) => kind.ToString().ToLowerInvariant();

    public static string CamelCase(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    public static bool TryParseStatus(string? text, out CampaignStatus? status)
    {
        status = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (Enum.TryParse<CampaignStatus>(text, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) && !int.TryParse(text, out _))
        {
            status = parsed;
            return true;
        }

        return false;
    }

    public static bool TryParseDevice(string? text, out PushDeviceKind kind) =>
        Enum.TryParse(text, ignoreCase: true, out kind) && Enum.IsDefined(kind) && !int.TryParse(text, out _);

    /// <summary>Device names; problems for unknown ones.</summary>
    public static List<PushDeviceKind> Devices(IReadOnlyList<string>? devices, List<string> problems)
    {
        var kinds = new List<PushDeviceKind>();
        foreach (var device in devices ?? [])
        {
            if (TryParseDevice(device, out var kind))
            {
                kinds.Add(kind);
            }
            else
            {
                problems.Add($"\"{device}\" is not a device (use android, ios or browser).");
            }
        }

        return kinds;
    }

    /// <summary>The contract's conditions as the engine's; problems for operators that don't fit the dimension.</summary>
    public static List<AudienceCondition> Conditions(IReadOnlyList<ConditionDto>? conditions, CampaignOptions options, List<string> problems)
    {
        var result = new List<AudienceCondition>();
        foreach (var condition in conditions ?? [])
        {
            if (condition is null || string.IsNullOrWhiteSpace(condition.Key))
            {
                problems.Add("A condition has no key.");
                continue;
            }

            var dimension = options.Dimensions.FirstOrDefault(x => string.Equals(x.Key, condition.Key, StringComparison.OrdinalIgnoreCase));
            var values = condition.Values ?? [];
            var op = condition.Op?.Trim();
            switch (op?.ToLowerInvariant())
            {
                case "in" or "eq":
                    result.Add(new AudienceCondition(condition.Key, values));
                    break;
                case "notin":
                    result.Add(new AudienceCondition(condition.Key, values, Exclude: true));
                    break;
                case "withindays":
                    result.Add(new AudienceCondition(condition.Key, [], DaysComparison.WithinLast, condition.Days));
                    break;
                case "olderthandays":
                    result.Add(new AudienceCondition(condition.Key, [], DaysComparison.NotWithinLast, condition.Days));
                    break;
                default:
                    problems.Add($"\"{op}\" is not an operator (use in, notIn, eq, withinDays or olderThanDays).");
                    continue;
            }

            var expected = dimension?.Type switch
            {
                DimensionType.MultiSelect => ["in", "notin"],
                DimensionType.Choice => ["eq", "in"],
                DimensionType.DaysAgo => ["withindays", "olderthandays"],
                DimensionType.Language or DimensionType.Device => new[] { "in" },
                _ => null,
            };
            if (expected is not null && !expected.Contains(op!.ToLowerInvariant()))
            {
                problems.Add($"\"{dimension!.Label}\" can't use \"{op}\".");
                result.RemoveAt(result.Count - 1);
            }
        }

        return result;
    }

    public static ConditionDto ToDto(AudienceCondition condition, CampaignOptions options)
    {
        var type = options.Dimensions.FirstOrDefault(x => string.Equals(x.Key, condition.DimensionKey, StringComparison.OrdinalIgnoreCase))?.Type;
        return type switch
        {
            DimensionType.DaysAgo => new ConditionDto(
                condition.DimensionKey,
                condition.Comparison == DaysComparison.NotWithinLast ? "olderThanDays" : "withinDays",
                [],
                condition.Days),
            DimensionType.Choice => new ConditionDto(condition.DimensionKey, "eq", condition.Values, null),
            _ => new ConditionDto(condition.DimensionKey, condition.Exclude ? "notIn" : "in", condition.Values, null),
        };
    }

    public static List<CampaignContent> Contents(IReadOnlyList<ContentDto>? contents, List<string> problems)
    {
        var result = new List<CampaignContent>();
        foreach (var content in contents ?? [])
        {
            if (content is null)
            {
                problems.Add("A text is missing.");
                continue;
            }

            result.Add(new CampaignContent(
                content.Language ?? string.Empty,
                content.Title ?? string.Empty,
                content.Body ?? string.Empty,
                Address(content.ImageUrl, problems),
                string.IsNullOrWhiteSpace(content.Link) ? null : content.Link.Trim(),
                string.IsNullOrWhiteSpace(content.ImageKey) ? null : content.ImageKey.Trim(),
                string.IsNullOrWhiteSpace(content.ImageKeyDark) ? null : content.ImageKeyDark.Trim(),
                Address(content.ImageUrlDark, problems)));
        }

        return result;
    }

    public static CampaignDto ToDto(PushCampaign campaign, CampaignOptions options, IReadOnlyDictionary<string, Uri> imageUrls) => new(
        campaign.Id,
        campaign.Name,
        Name(campaign.Status),
        [
            .. campaign.Contents.Select(x => new ContentDto(
                x.Language,
                x.Title,
                x.Body,
                (x.ImageKey is not null && imageUrls.TryGetValue(x.ImageKey, out var light) ? light : x.ImageUrl)?.AbsoluteUri,
                x.ImageKey,
                (x.DarkImageKey is not null && imageUrls.TryGetValue(x.DarkImageKey, out var dark) ? dark : x.DarkImageUrl)?.AbsoluteUri,
                x.DarkImageKey,
                x.Link)),
        ],
        new AudienceDto([.. campaign.Devices.Select(Name)], [.. campaign.Audience.Select(x => ToDto(x, options))]),
        campaign.ScheduledFor,
        campaign.NotBefore,
        campaign.SentAt,
        campaign.CreatedAt,
        campaign.CreatedBy,
        campaign.ScheduledBy,
        campaign.Festival,
        campaign.Targeted);

    public static double? Rate(int part, int of) => of == 0 ? null : Math.Round(100.0 * part / of, 1);

    public static LanguageCountsDto Language(CampaignBreakdown x) =>
        new(x.Key, x.Sent, x.Delivered, x.Opened, x.Failed, Rate(x.Delivered, x.Sent), Rate(x.Opened, x.Sent));

    public static DeviceCountsDto Device(CampaignBreakdown x) =>
        new(x.Key, x.Sent, x.Delivered, x.Opened, x.Failed, Rate(x.Delivered, x.Sent), Rate(x.Opened, x.Sent));

    public static DayCountsDto Day(CampaignBreakdown x) =>
        new(x.Key, x.Sent, x.Delivered, x.Opened, x.Failed, Rate(x.Delivered, x.Sent), Rate(x.Opened, x.Sent));

    public static HourCountsDto Hour(CampaignBreakdown x) =>
        new(x.Key, x.Sent, x.Delivered, x.Opened, x.Failed, Rate(x.Delivered, x.Sent), Rate(x.Opened, x.Sent));

    /// <summary>
    /// A person's row: the furthest they got (opened, delivered, sent) or failed or skipped, with the skip reason or
    /// the provider's error category. Names and references only, never device tokens.
    /// </summary>
    public static PersonRowDto Person(CampaignRecipientResult result, string? name, bool opened, bool delivered) => new(
        name,
        result.RecipientId,
        result.Outcome switch
        {
            RecipientOutcome.Sent when opened => "opened",
            RecipientOutcome.Sent when delivered => "delivered",
            _ => result.Outcome.ToString().ToLowerInvariant(),
        },
        result.SkipReason is { } reason
            ? CamelCase(reason.ToString())
            : result.Outcome == RecipientOutcome.Failed ? CamelCase((result.FailureCategory ?? PushErrorCategory.Unknown).ToString()) : null,
        result.DeviceKinds is { Count: > 0 } kinds ? Name(kinds[0]) : null,
        [.. (result.DeviceKinds ?? []).Select(Name)],
        result.Language,
        result.At);

    public static string Iso(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static Uri? Address(string? text, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri))
        {
            return uri;
        }

        problems.Add($"\"{text}\" is not an address.");
        return null;
    }
}
