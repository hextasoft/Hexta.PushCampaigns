using System.Globalization;

namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>The configured quiet window in the configured time zone. It may cross midnight.</summary>
internal sealed class QuietHours
{
    private readonly TimeOnly? _from;
    private readonly TimeOnly? _to;
    private readonly TimeZoneInfo _zone;

    public QuietHours(CampaignOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _zone = TimeZones.TryFind(options.TimeZone, out var zone) ? zone : TimeZoneInfo.Utc;
        if (TryParse(options.QuietHours?.From, out var from) && TryParse(options.QuietHours?.To, out var to) && from != to)
        {
            _from = from;
            _to = to;
        }
    }

    public static bool TryParse(string? text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    /// <summary>True when <paramref name="now"/> falls inside the window (start included, end not).</summary>
    public bool IsQuiet(DateTimeOffset now)
    {
        if (_from is not { } from || _to is not { } to)
        {
            return false;
        }

        var time = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, _zone).DateTime);
        return from < to ? time >= from && time < to : time >= from || time < to;
    }

    /// <summary>The first moment at or after <paramref name="now"/> outside the window.</summary>
    public DateTimeOffset NextAllowed(DateTimeOffset now)
    {
        if (!IsQuiet(now))
        {
            return now;
        }

        var local = TimeZoneInfo.ConvertTime(now, _zone);
        var time = TimeOnly.FromDateTime(local.DateTime);
        var endDate = DateOnly.FromDateTime(local.DateTime);
        if (_from > _to && time >= _from)
        {
            endDate = endDate.AddDays(1);
        }

        var endLocal = endDate.ToDateTime(_to!.Value, DateTimeKind.Unspecified);
        return new DateTimeOffset(endLocal, _zone.GetUtcOffset(endLocal));
    }
}
