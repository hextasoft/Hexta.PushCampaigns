using static Hexta.PushCampaigns.Campaigns.Tests.Harness;

namespace Hexta.PushCampaigns.Campaigns.Tests;

/// <summary>People whose push failed for a passing reason are tried again by later runs (ADR 0019).</summary>
public sealed class CampaignRetryTests
{
    private static readonly TimeSpan India = TimeSpan.FromHours(5.5);

    private static PushDelivery Fail(string token, PushErrorCategory category, TimeSpan? retryAfter = null) =>
        PushDelivery.Failure(token, new PushError(category, "Passing") { RetryAfter = retryAfter });

    private static int SendsTo(Harness harness, string token) => harness.Push.Tokens.Count(x => x == token);

    /// <summary>Runs the dispatcher every minute, like the hosted service.</summary>
    private static async Task RunForAsync(Harness harness, TimeSpan time)
    {
        for (var end = harness.Time.Now + time; harness.Time.Now < end;)
        {
            harness.Time.Advance(TimeSpan.FromMinutes(1));
            await harness.Dispatcher.DispatchDueAsync(Ct);
        }
    }

    [Theory]
    [InlineData(PushErrorCategory.RateLimited)]
    [InlineData(PushErrorCategory.ProviderUnavailable)]
    [InlineData(PushErrorCategory.NetworkFailure)]
    public async Task Passing_failure_is_tried_again_and_nobody_gets_it_twice(PushErrorCategory category)
    {
        var harness = new Harness();
        await harness.AddAsync("ok");
        await harness.AddAsync("busy");
        harness.Push.Handler = token => token == "busy-Android-0" ? Fail(token, category) : null;
        var campaign = await harness.ScheduleNowAsync(Platform);

        var first = await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Empty(first.Sent);
        Assert.Equal(Noon.AddMinutes(5), Assert.Single(first.Deferred).NotBefore);
        Assert.Equal("ok", Assert.Single(await harness.Store.GetResultsAsync(campaign.Id, Ct)).RecipientId);
        var waiting = await harness.Store.GetCampaignAsync(campaign.Id, Ct);
        Assert.Equal((CampaignStatus.Scheduled, (int?)2), (waiting!.Status, waiting.Targeted));

        harness.Push.Handler = null;
        harness.Time.Advance(TimeSpan.FromMinutes(5));
        var second = await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal((2, 0), (Assert.Single(second.Sent).Summary.Sent, second.Sent[0].Summary.Failed));
        Assert.Equal((1, 2), (SendsTo(harness, "ok-Android-0"), SendsTo(harness, "busy-Android-0")));
    }

    [Fact]
    public async Task Failure_is_recorded_when_the_time_is_over()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        harness.Push.RejectAll = new PushError(PushErrorCategory.ProviderUnavailable, "Down");
        var campaign = await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        await RunForAsync(harness, TimeSpan.FromMinutes(59));
        Assert.Empty(await harness.Store.GetResultsAsync(campaign.Id, Ct));

        await RunForAsync(harness, TimeSpan.FromHours(3));
        var result = Assert.Single(await harness.Store.GetResultsAsync(campaign.Id, Ct));
        Assert.Equal((RecipientOutcome.Failed, PushErrorCategory.ProviderUnavailable), (result.Outcome, result.FailureCategory!.Value));
        Assert.Equal(Noon.AddMinutes(60), result.At);
        Assert.Equal(CampaignStatus.Sent, (await harness.Store.GetCampaignAsync(campaign.Id, Ct))!.Status);
        Assert.Equal(13, harness.Push.Sent.Count);
    }

    [Theory]
    [InlineData(PushErrorCategory.Timeout)]
    [InlineData(PushErrorCategory.InvalidToken)]
    [InlineData(PushErrorCategory.AuthenticationFailed)]
    public async Task Timeouts_and_lasting_failures_are_not_tried_again(PushErrorCategory category)
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        harness.Push.Handler = token => Fail(token, category);
        await harness.ScheduleNowAsync(Platform);

        Assert.Equal(1, Assert.Single((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent).Summary.Failed);
        await RunForAsync(harness, TimeSpan.FromMinutes(30));
        Assert.Single(harness.Push.Sent);
    }

    [Fact]
    public async Task Person_with_a_timed_out_device_is_not_tried_again()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", devices: [PushDeviceKind.Android, PushDeviceKind.Ios]);
        harness.Push.Handler = token => Fail(token, token.Contains("Ios", StringComparison.Ordinal) ? PushErrorCategory.Timeout : PushErrorCategory.RateLimited);
        await harness.ScheduleNowAsync(Platform);

        Assert.Single((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent);
    }

    [Fact]
    public async Task Person_reached_on_one_device_is_done()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", devices: [PushDeviceKind.Android, PushDeviceKind.Ios]);
        harness.Push.Handler = token => token.Contains("Ios", StringComparison.Ordinal) ? Fail(token, PushErrorCategory.RateLimited) : null;
        await harness.ScheduleNowAsync(Platform);

        Assert.Equal(1, Assert.Single((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent).Summary.Sent);
    }

    [Fact]
    public async Task Lasting_failure_of_another_device_counts_once()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", devices: [PushDeviceKind.Android, PushDeviceKind.Ios]);
        harness.Push.Handler = token => Fail(token, token.Contains("Ios", StringComparison.Ordinal) ? PushErrorCategory.ProviderRejected : PushErrorCategory.RateLimited);
        await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        await RunForAsync(harness, TimeSpan.FromMinutes(90));

        var devices = await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct);
        Assert.Equal(1, devices.Single(x => x.Kind == PushDeviceKind.Ios).Failures);
        Assert.Equal(0, devices.Single(x => x.Kind == PushDeviceKind.Android).Failures);
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(20, 20)]
    public async Task Longer_pause_asked_by_the_provider_is_kept(int asked, int waits)
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        harness.Push.Handler = token => Fail(token, PushErrorCategory.RateLimited, TimeSpan.FromMinutes(asked));
        await harness.ScheduleNowAsync(Platform);

        Assert.Equal(Noon.AddMinutes(waits), Assert.Single((await harness.Dispatcher.DispatchDueAsync(Ct)).Deferred).NotBefore);
    }

    [Fact]
    public async Task Pause_longer_than_the_limit_is_a_failure()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        harness.Push.Handler = token => Fail(token, PushErrorCategory.RateLimited, TimeSpan.FromHours(2));
        await harness.ScheduleNowAsync(Platform);

        Assert.Equal(1, Assert.Single((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent).Summary.Failed);
    }

    [Fact]
    public async Task Zero_minutes_records_the_failure_at_once()
    {
        var harness = new Harness(x => x.Dispatcher.RetryMinutes = 0);
        await harness.AddAsync("u1");
        harness.Push.Handler = token => Fail(token, PushErrorCategory.RateLimited);
        await harness.ScheduleNowAsync(Platform);

        Assert.Equal(1, Assert.Single((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent).Summary.Failed);
    }

    [Fact]
    public async Task Late_first_run_still_tries_once_more()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        harness.Push.Handler = token => Fail(token, PushErrorCategory.RateLimited);
        await harness.ScheduleNowAsync(Platform);
        harness.Time.Advance(TimeSpan.FromHours(3));

        Assert.Single((await harness.Dispatcher.DispatchDueAsync(Ct)).Deferred);
        harness.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.Single((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent);
        Assert.Equal(2, harness.Push.Sent.Count);
    }

    [Fact]
    public async Task Time_counts_from_the_end_of_each_persons_quiet_hours()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        harness.Push.Handler = token => Fail(token, PushErrorCategory.RateLimited);
        var draft = await harness.Service.CreateDraftAsync(Platform, "Night", Text(), [], Ct);
        await harness.Service.ScheduleAsync(Platform, draft.Id, new DateTimeOffset(2026, 12, 2, 22, 0, 0, India), Ct);
        harness.Time.Now = new DateTimeOffset(2026, 12, 2, 22, 0, 0, India);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        Assert.Empty(harness.Push.Sent);

        var morning = new DateTimeOffset(2026, 12, 3, 9, 0, 0, India);
        harness.Time.Now = morning;
        Assert.Equal(morning.AddMinutes(5), Assert.Single((await harness.Dispatcher.DispatchDueAsync(Ct)).Deferred).NotBefore);
        await RunForAsync(harness, TimeSpan.FromHours(2));
        Assert.Equal(morning.AddMinutes(60), Assert.Single(await harness.Store.GetResultsAsync(draft.Id, Ct)).At);
    }

    [Fact]
    public async Task Retry_that_falls_into_quiet_hours_waits_for_the_morning()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        harness.Push.Handler = token => Fail(token, PushErrorCategory.RateLimited);
        harness.Time.Now = new DateTimeOffset(2026, 12, 2, 20, 58, 0, India);
        await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        harness.Push.Handler = null;
        await RunForAsync(harness, TimeSpan.FromHours(1));
        Assert.Single(harness.Push.Sent);

        harness.Time.Now = new DateTimeOffset(2026, 12, 3, 9, 0, 0, India);
        Assert.Equal(1, Assert.Single((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent).Summary.Sent);
    }

    [Fact]
    public async Task Waiting_campaign_can_be_cancelled_and_an_opt_out_counts()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        harness.Push.Handler = token => Fail(token, PushErrorCategory.RateLimited);
        var cancelled = await harness.ScheduleNowAsync(Platform);
        var kept = await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        await harness.Service.CancelAsync(Platform, cancelled.Id, Ct);
        await harness.Registry.SetPreferenceAsync(new PushPreference(AudienceScope.Users, "u1", false, null), Ct);
        harness.Time.Advance(TimeSpan.FromMinutes(5));
        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(2, harness.Push.Sent.Count);
        Assert.Empty(await harness.Store.GetResultsAsync(cancelled.Id, Ct));
        Assert.Equal(SkipReason.OptedOut, Assert.Single(await harness.Store.GetResultsAsync(kept.Id, Ct)).SkipReason);
    }
}
