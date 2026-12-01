using System.Globalization;
using Hexta.PushCampaigns.Campaigns.Internal;

namespace Hexta.PushCampaigns.Campaigns.Tests;

public sealed class QuietHoursTests
{
    private static readonly TimeSpan India = TimeSpan.FromHours(5.5);

    private static DateTimeOffset At(string localIndia, int day = 2) =>
        new(DateTime.ParseExact($"2026-12-{day:00} {localIndia}", "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), India);

    private static QuietHours Window(string? from = "21:00", string? to = "09:00") =>
        new(new CampaignOptions { QuietHours = new QuietHoursOptions { From = from, To = to } });

    [Theory]
    [InlineData("20:59", false)]
    [InlineData("21:00", true)]
    [InlineData("23:59", true)]
    [InlineData("00:00", true)]
    [InlineData("02:30", true)]
    [InlineData("08:59", true)]
    [InlineData("09:00", false)]
    [InlineData("12:00", false)]
    public void Window_across_midnight_includes_start_and_excludes_end(string time, bool quiet)
    {
        Assert.Equal(quiet, Window().IsQuiet(At(time)));
    }

    [Fact]
    public void Late_evening_waits_until_next_morning()
    {
        Assert.Equal(At("09:00", day: 3), Window().NextAllowed(At("22:15")));
    }

    [Fact]
    public void Early_morning_waits_until_the_same_morning()
    {
        Assert.Equal(At("09:00"), Window().NextAllowed(At("02:00")));
    }

    [Fact]
    public void Outside_the_window_goes_now()
    {
        Assert.Equal(At("12:00"), Window().NextAllowed(At("12:00")));
    }

    [Fact]
    public void Same_day_window_works()
    {
        var lunch = Window("13:00", "14:00");
        Assert.False(lunch.IsQuiet(At("12:59")));
        Assert.True(lunch.IsQuiet(At("13:30")));
        Assert.False(lunch.IsQuiet(At("14:00")));
        Assert.Equal(At("14:00"), lunch.NextAllowed(At("13:30")));
    }

    [Fact]
    public void Empty_window_is_never_quiet()
    {
        var none = Window(null, null);
        Assert.False(none.IsQuiet(At("23:00")));
        Assert.Equal(At("23:00"), none.NextAllowed(At("23:00")));
    }

    [Fact]
    public void Uses_the_configured_time_zone_not_utc()
    {
        // 16:00 UTC is 21:30 in India: quiet there, though 16:00 is outside the window in UTC.
        var utcAfternoon = new DateTimeOffset(2026, 12, 2, 16, 0, 0, TimeSpan.Zero);
        Assert.True(Window().IsQuiet(utcAfternoon));
        Assert.False(new QuietHours(new CampaignOptions { TimeZone = "UTC" }).IsQuiet(utcAfternoon));
    }

    [Fact]
    public void Next_allowed_lands_on_the_end_in_the_zone_with_daylight_saving()
    {
        // London in summer is UTC+1: 23:00 local on 1 July waits to 09:00 local, 08:00 UTC.
        var london = new QuietHours(new CampaignOptions { TimeZone = "Europe/London" });
        var lateEvening = new DateTimeOffset(2026, 7, 1, 22, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2026, 7, 2, 8, 0, 0, TimeSpan.Zero), london.NextAllowed(lateEvening).ToUniversalTime());
    }
}
