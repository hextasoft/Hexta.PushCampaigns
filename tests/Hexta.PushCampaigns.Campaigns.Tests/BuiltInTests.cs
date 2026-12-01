namespace Hexta.PushCampaigns.Campaigns.Tests;

public sealed class BuiltInTests
{
    [Fact]
    public void Indian_states_cover_every_gst_code_once()
    {
        Assert.Equal(Enumerable.Range(1, 38).Select(x => x.ToString("00", System.Globalization.CultureInfo.InvariantCulture)), IndianStates.All.Select(x => x.Code));
        Assert.Equal("Tamil Nadu", IndianStates.Find("33")!.Name);
        Assert.Equal("Andhra Pradesh", IndianStates.Find("37")!.Name);
        Assert.Null(IndianStates.Find("39"));
    }

    [Fact]
    public void Retired_codes_are_kept_but_not_offered()
    {
        Assert.False(IndianStates.Find("25")!.IsCurrent);
        Assert.False(IndianStates.Find("28")!.IsCurrent);
        Assert.Equal(36, IndianStates.Options.Count);
        Assert.DoesNotContain(IndianStates.Options, x => x.Value is "25" or "28");
    }

    [Fact]
    public void Festival_keys_are_unique_and_states_are_real()
    {
        Assert.Equal(IndiaFestivals.All.Count, IndiaFestivals.All.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.All(IndiaFestivals.All.SelectMany(x => x.StateCodes), code => Assert.True(IndianStates.Find(code)?.IsCurrent));
    }

    [Fact]
    public void Movable_festivals_have_2026_to_2028_and_need_checking()
    {
        foreach (var festival in IndiaFestivals.All.Where(x => x.DatesNeedChecking))
        {
            Assert.Equal([2026, 2027, 2028], festival.Dates.Keys.Order());
            Assert.All(festival.Dates, x => Assert.Equal(x.Key, x.Value.Year));
        }

        Assert.False(IndiaFestivals.All.Single(x => x.Key == "christmas").DatesNeedChecking);
        Assert.True(IndiaFestivals.All.Single(x => x.Key == "diwali").DatesNeedChecking);
        Assert.Null(IndiaFestivals.All.Single(x => x.Key == "diwali").DateIn(2030));
        Assert.Equal(new DateOnly(2030, 8, 15), IndiaFestivals.All.Single(x => x.Key == "independence-day").DateIn(2030));
    }

    [Fact]
    public void Upcoming_lists_festivals_in_order_across_the_new_year()
    {
        var upcoming = IndiaFestivals.Calendar.Upcoming(new DateOnly(2026, 12, 20), 30);

        Assert.Equal(["christmas", "new-year", "lohri", "makar-sankranti", "pongal"], upcoming.Select(x => x.Festival.Key));
        Assert.Equal(new DateOnly(2027, 1, 15), upcoming[^1].Date);
    }

    [Fact]
    public void Upcoming_includes_both_ends()
    {
        var upcoming = IndiaFestivals.Calendar.Upcoming(new DateOnly(2026, 11, 8), 1);
        Assert.Equal("diwali", Assert.Single(upcoming).Festival.Key);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(401)]
    public void Upcoming_days_are_limited(int days) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => IndiaFestivals.Calendar.Upcoming(new DateOnly(2026, 1, 1), days));
}
