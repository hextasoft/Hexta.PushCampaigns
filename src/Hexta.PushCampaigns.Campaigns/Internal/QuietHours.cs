using System.Collections.Concurrent;
using System.Globalization;

namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>
/// The configured quiet window on a recipient's own clock: in their time zone, or the configured default one. The
/// window may cross midnight.
/// </summary>
internal sealed class QuietHours
{
    private readonly TimeOnly? _from;
    private readonly TimeOnly? _to;
    private readonly ConcurrentDictionary<string, TimeZoneInfo?> _zones = new(StringComparer.OrdinalIgnoreCase);

    public QuietHours(CampaignOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        DefaultZone = TimeZones.TryFind(options.TimeZone, out var zone) ? zone : TimeZoneInfo.Utc;
        if (TryParse(options.QuietHours?.From, out var from) && TryParse(options.QuietHours?.To, out var to) && from != to)
        {
            _from = from;
            _to = to;
        }
    }

    /// <summary>The configured default time zone.</summary>
    public TimeZoneInfo DefaultZone { get; }

    public static bool TryParse(string? text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    /// <summary>The first of the ids that this machine knows as a time zone, else the default zone.</summary>
    public TimeZoneInfo Resolve(params string?[] ids)
    {
        foreach (var id in ids)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var zone = _zones.GetOrAdd(id.Trim(), key => TimeZones.TryFind(key, out var found) ? found : null);
            if (zone is not null)
            {
                return zone;
            }
        }

        return DefaultZone;
    }

    /// <summary>True when <paramref name="now"/> falls inside the window in the default zone (start included, end not).</summary>
    public bool IsQuiet(DateTimeOffset now) => IsQuiet(now, DefaultZone);

    /// <summary>True when <paramref name="now"/> falls inside the window in a zone (start included, end not).</summary>
    public bool IsQuiet(DateTimeOffset now, TimeZoneInfo zone)
    {
        if (_from is not { } from || _to is not { } to)
        {
            return false;
        }

        var time = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        return from < to ? time >= from && time < to : time >= from || time < to;
    }

    /// <summary>The first moment at or after <paramref name="now"/> outside the window, in the default zone.</summary>
    public DateTimeOffset NextAllowed(DateTimeOffset now) => NextAllowed(now, DefaultZone);

    /// <summary>The first moment at or after <paramref name="now"/> outside the window, in a zone.</summary>
    public DateTimeOffset NextAllowed(DateTimeOffset now, TimeZoneInfo zone)
    {
        if (!IsQuiet(now, zone))
        {
            return now;
        }

        var local = TimeZoneInfo.ConvertTime(now, zone);
        var time = TimeOnly.FromDateTime(local.DateTime);
        var endDate = DateOnly.FromDateTime(local.DateTime);
        if (_from > _to && time >= _from)
        {
            endDate = endDate.AddDays(1);
        }

        var endLocal = endDate.ToDateTime(_to!.Value, DateTimeKind.Unspecified);

        // A window end that falls in a daylight-saving gap doesn't exist on that day: move past the gap.
        while (zone.IsInvalidTime(endLocal))
        {
            endLocal = endLocal.AddMinutes(15);
        }

        return new DateTimeOffset(endLocal, zone.GetUtcOffset(endLocal));
    }
}
