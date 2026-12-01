namespace Hexta.PushCampaigns.Campaigns;

/// <summary>A festival a campaign can be planned for.</summary>
/// <param name="Key">A stable key, for example "pongal".</param>
/// <param name="Name">The name, for example "Pongal".</param>
/// <param name="StateCodes">GST state codes where it is mainly celebrated; empty means all of India.</param>
/// <param name="FixedMonth">For a festival on the same date every year: the month.</param>
/// <param name="FixedDay">For a festival on the same date every year: the day.</param>
/// <param name="Dates">For a festival that moves (lunar or solar calendars): its date per year.</param>
public sealed record Festival(
    string Key,
    string Name,
    IReadOnlyList<string> StateCodes,
    int? FixedMonth,
    int? FixedDay,
    IReadOnlyDictionary<int, DateOnly> Dates)
{
    /// <summary>
    /// True for a festival that moves: its dates come from a table that must be checked against a published
    /// calendar before a campaign depends on them.
    /// </summary>
    public bool DatesNeedChecking => FixedMonth is null;

    /// <summary>The festival's date in a year, or null when it isn't known for that year.</summary>
    /// <param name="year">The year.</param>
    /// <returns>The date, or null.</returns>
    public DateOnly? DateIn(int year) =>
        FixedMonth is { } month && FixedDay is { } day
            ? new DateOnly(year, month, day)
            : Dates.TryGetValue(year, out var date) ? date : null;
}

/// <summary>The festivals coming up, to suggest campaigns ahead of time.</summary>
public interface IFestivalCalendar
{
    /// <summary>Festivals from a day for a number of days, soonest first.</summary>
    /// <param name="from">The first day.</param>
    /// <param name="days">How many days ahead, 1 to 400.</param>
    /// <returns>Each festival with its date.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="days"/> is outside 1 to 400.</exception>
    IReadOnlyList<(Festival Festival, DateOnly Date)> Upcoming(DateOnly from, int days);
}

/// <summary>
/// The built-in India festival calendar ("BuiltInIndia"). Fixed-date festivals are exact. Movable festivals have dates
/// for 2026–2028 only, taken from common published calendars; <b>check them</b> (<see cref="Festival.DatesNeedChecking"/>)
/// before relying on them, since regional calendars can differ by a day.
/// </summary>
public static class IndiaFestivals
{
    private static readonly IReadOnlyDictionary<int, DateOnly> NoDates = new Dictionary<int, DateOnly>();

    /// <summary>Every festival in the calendar.</summary>
    public static IReadOnlyList<Festival> All { get; } =
    [
        Fixed("new-year", "New Year", [], 1, 1),
        Fixed("lohri", "Lohri", ["03", "06", "02", "07"], 1, 13),
        Moving("makar-sankranti", "Makar Sankranti", ["27", "24", "08", "29", "37", "36"], (2026, 1, 14), (2027, 1, 15), (2028, 1, 15)),
        Moving("pongal", "Pongal", ["33", "34"], (2026, 1, 14), (2027, 1, 15), (2028, 1, 15)),
        Fixed("republic-day", "Republic Day", [], 1, 26),
        Moving("holi", "Holi", ["09", "10", "08", "07", "23", "06", "20"], (2026, 3, 4), (2027, 3, 22), (2028, 3, 11)),
        Moving("ugadi", "Ugadi / Gudi Padwa", ["29", "37", "36", "27"], (2026, 3, 19), (2027, 4, 7), (2028, 3, 27)),
        Moving("eid-al-fitr", "Eid al-Fitr", [], (2026, 3, 20), (2027, 3, 10), (2028, 2, 27)),
        Moving("tamil-new-year", "Tamil New Year", ["33", "34"], (2026, 4, 14), (2027, 4, 14), (2028, 4, 13)),
        Moving("vishu", "Vishu", ["32"], (2026, 4, 15), (2027, 4, 15), (2028, 4, 14)),
        Moving("baisakhi", "Baisakhi", ["03", "06"], (2026, 4, 14), (2027, 4, 14), (2028, 4, 13)),
        Moving("bihu", "Rongali Bihu", ["18"], (2026, 4, 14), (2027, 4, 14), (2028, 4, 14)),
        Moving("eid-al-adha", "Eid al-Adha", [], (2026, 5, 27), (2027, 5, 17), (2028, 5, 5)),
        Fixed("independence-day", "Independence Day", [], 8, 15),
        Moving("raksha-bandhan", "Raksha Bandhan", ["09", "08", "07", "06", "03", "23", "24", "10"], (2026, 8, 28), (2027, 8, 17), (2028, 8, 5)),
        Moving("onam", "Onam", ["32"], (2026, 8, 26), (2027, 9, 14), (2028, 9, 2)),
        Moving("ganesh-chaturthi", "Ganesh Chaturthi", ["27", "29", "30", "36", "37", "24"], (2026, 9, 14), (2027, 9, 4), (2028, 8, 23)),
        Fixed("gandhi-jayanti", "Gandhi Jayanti", [], 10, 2),
        Moving("durga-puja", "Durga Puja / Dussehra", ["19", "21", "18", "16", "20", "10"], (2026, 10, 20), (2027, 10, 9), (2028, 9, 27)),
        Moving("diwali", "Diwali", [], (2026, 11, 8), (2027, 10, 29), (2028, 10, 17)),
        Moving("chhath", "Chhath Puja", ["10", "20", "09"], (2026, 11, 15), (2027, 11, 4), (2028, 10, 23)),
        Fixed("christmas", "Christmas", [], 12, 25),
    ];

    /// <summary>The calendar as a service.</summary>
    public static IFestivalCalendar Calendar { get; } = new FestivalCalendar(All);

    private static Festival Fixed(string key, string name, string[] states, int month, int day) =>
        new(key, name, states, month, day, NoDates);

    private static Festival Moving(string key, string name, string[] states, params (int Year, int Month, int Day)[] dates) =>
        new(key, name, states, null, null, dates.ToDictionary(x => x.Year, x => new DateOnly(x.Year, x.Month, x.Day)));
}

/// <summary>A festival calendar over a fixed list.</summary>
/// <param name="festivals">The festivals.</param>
public sealed class FestivalCalendar(IReadOnlyList<Festival> festivals) : IFestivalCalendar
{
    /// <inheritdoc />
    public IReadOnlyList<(Festival Festival, DateOnly Date)> Upcoming(DateOnly from, int days)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(days, 400);
        var to = from.AddDays(days - 1);
        var found = new List<(Festival, DateOnly)>();
        foreach (var festival in festivals)
        {
            for (var year = from.Year; year <= to.Year; year++)
            {
                if (festival.DateIn(year) is { } date && date >= from && date <= to)
                {
                    found.Add((festival, date));
                }
            }
        }

        return [.. found.OrderBy(x => x.Item2).ThenBy(x => x.Item1.Name, StringComparer.Ordinal)];
    }
}
