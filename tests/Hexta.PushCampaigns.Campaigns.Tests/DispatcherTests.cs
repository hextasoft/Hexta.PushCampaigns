using static Hexta.PushCampaigns.Campaigns.Tests.Harness;

namespace Hexta.PushCampaigns.Campaigns.Tests;

public sealed class DispatcherTests
{
    private static readonly TimeSpan India = TimeSpan.FromHours(5.5);

    [Fact]
    public async Task Scheduling_into_quiet_hours_holds_until_morning()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        var draft = await harness.Service.CreateDraftAsync(Platform, "Night", Text(), [], Ct);

        var scheduled = await harness.Service.ScheduleAsync(Platform, draft.Id, new DateTimeOffset(2026, 12, 2, 22, 0, 0, India), Ct);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 9, 0, 0, India), scheduled.NotBefore);

        harness.Time.Now = new DateTimeOffset(2026, 12, 2, 23, 0, 0, India);
        Assert.Empty((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent);

        harness.Time.Now = new DateTimeOffset(2026, 12, 3, 9, 0, 0, India);
        Assert.Single((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent);
        Assert.Single(harness.Push.Sent);
    }

    [Fact]
    public async Task Due_campaign_found_in_quiet_hours_is_deferred_not_dropped()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        var campaign = await harness.ScheduleNowAsync(Platform);

        harness.Time.Now = new DateTimeOffset(2026, 12, 2, 21, 5, 0, India);
        var report = await harness.Dispatcher.DispatchDueAsync(Ct);

        var deferred = Assert.Single(report.Deferred);
        Assert.Equal(campaign.Id, deferred.CampaignId);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 9, 0, 0, India), deferred.NotBefore);
        Assert.Empty(harness.Push.Sent);
        Assert.Equal(CampaignStatus.Scheduled, (await harness.Store.GetCampaignAsync(campaign.Id, Ct))!.Status);

        harness.Time.Now = new DateTimeOffset(2026, 12, 3, 2, 0, 0, India);
        Assert.Empty((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent);

        harness.Time.Now = new DateTimeOffset(2026, 12, 3, 9, 1, 0, India);
        Assert.Single((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent);
    }

    [Fact]
    public async Task Sent_campaign_is_marked_and_never_sent_twice()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        var campaign = await harness.ScheduleNowAsync(Platform);

        await harness.Dispatcher.DispatchDueAsync(Ct);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        var stored = await harness.Store.GetCampaignAsync(campaign.Id, Ct);
        Assert.Equal(CampaignStatus.Sent, stored!.Status);
        Assert.Equal(Noon, stored.SentAt);
        Assert.Single(harness.Push.Sent);
    }

    [Fact]
    public async Task Future_campaign_waits_for_its_time()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        var draft = await harness.Service.CreateDraftAsync(Platform, "Later", Text(), [], Ct);
        await harness.Service.ScheduleAsync(Platform, draft.Id, Noon.AddHours(2), Ct);

        Assert.Empty((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent);
        harness.Time.Advance(TimeSpan.FromHours(2));
        Assert.Single((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent);
    }

    [Fact]
    public async Task Devices_go_in_chunks()
    {
        var harness = new Harness(x => x.SendChunkSize = 2);
        for (var index = 0; index < 5; index++)
        {
            await harness.AddAsync($"u{index}");
        }

        await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal([2, 2, 1], harness.Push.Sent.Select(x => FakePushService.Tokens0(x).Count));
    }

    [Fact]
    public async Task Notification_carries_campaign_id_channel_picture_and_link()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        var picture = new Uri("https://cdn.example.com/diwali.png");
        var campaign = await harness.ScheduleNowAsync(Platform, contents: [new CampaignContent("en", "Diwali", "Offer", picture, "/business/plan")]);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        var sent = Assert.Single(harness.Push.Sent);
        Assert.Equal(campaign.Id.ToString("D"), sent.Data[CampaignDataKeys.CampaignId]);
        Assert.Equal("/business/plan", sent.Data[CampaignDataKeys.Path]);
        Assert.False(sent.Data.ContainsKey(CampaignDataKeys.Test));
        Assert.Null(sent.Link);
        Assert.Equal(picture, sent.ImageUrl);
        Assert.Equal("offers", sent.Android!.ChannelId);
        Assert.True(sent.Apple!.MutableContent);
    }

    [Fact]
    public async Task Https_link_goes_in_link_and_no_picture_needs_no_apple_options()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        await harness.ScheduleNowAsync(Platform, contents: [new CampaignContent("en", "Read", "Our blog", null, "https://example.com/blog")]);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        var sent = Assert.Single(harness.Push.Sent);
        Assert.Equal(new Uri("https://example.com/blog"), sent.Link);
        Assert.False(sent.Data.ContainsKey(CampaignDataKeys.Path));
        Assert.Null(sent.Apple);
    }

    [Fact]
    public async Task Dead_tokens_are_removed_and_failures_recorded()
    {
        var harness = new Harness();
        await harness.AddAsync("gone");
        await harness.AddAsync("flaky");
        await harness.AddAsync("two", devices: [PushDeviceKind.Android, PushDeviceKind.Ios]);
        harness.Push.Handler = token => token switch
        {
            "gone-Android-0" => PushDelivery.Failure(token, new PushError(PushErrorCategory.TokenNotRegistered, "Unregistered")),
            "flaky-Android-0" => PushDelivery.Failure(token, new PushError(PushErrorCategory.ProviderUnavailable, "Busy")),
            "two-Android-0" => PushDelivery.Failure(token, new PushError(PushErrorCategory.TokenNotRegistered, "Unregistered")),
            _ => null,
        };
        var campaign = await harness.ScheduleNowAsync(Platform);

        var report = await harness.Dispatcher.DispatchDueAsync(Ct);

        var results = (await harness.Store.GetResultsAsync(campaign.Id, Ct)).ToDictionary(x => x.RecipientId);
        Assert.Equal(RecipientOutcome.Failed, results["gone"].Outcome);
        Assert.Equal(RecipientOutcome.Failed, results["flaky"].Outcome);
        Assert.Contains("ProviderUnavailable", results["flaky"].Error, StringComparison.Ordinal);
        Assert.Equal(RecipientOutcome.Sent, results["two"].Outcome);
        Assert.Equal((1, 2), (Assert.Single(report.Sent).Summary.Sent, report.Sent[0].Summary.Failed));

        var devices = await harness.Store.GetDevicesAsync(AudienceScope.Users, ["gone", "flaky", "two"], Ct);
        Assert.Equal(["flaky-Android-0", "two-Ios-1"], devices.Select(x => x.Token).Order());
    }

    [Fact]
    public async Task Rejected_send_marks_everyone_in_it_failed()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        harness.Push.RejectAll = new PushError(PushErrorCategory.AuthenticationFailed, "Bad key");
        var campaign = await harness.ScheduleNowAsync(Platform);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        var result = Assert.Single(await harness.Store.GetResultsAsync(campaign.Id, Ct));
        Assert.Equal(RecipientOutcome.Failed, result.Outcome);
        Assert.Contains("AuthenticationFailed", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Failed_sends_do_not_count_towards_the_cap()
    {
        var harness = new Harness(x => x.WeeklyCap = 1);
        await harness.AddAsync("u1");
        harness.Push.RejectAll = new PushError(PushErrorCategory.ProviderUnavailable, "Down");
        await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        harness.Push.RejectAll = null;
        var second = await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(RecipientOutcome.Sent, Assert.Single(await harness.Store.GetResultsAsync(second.Id, Ct)).Outcome);
    }

    [Fact]
    public async Task Campaign_of_a_sender_turned_off_after_scheduling_is_cancelled()
    {
        var harness = new Harness();
        await harness.AddAsync("c1", ShopA, offers: true);
        var campaign = await harness.ScheduleNowAsync(TenantA);

        harness.Options.Senders.Tenant.Enabled = false;
        var report = await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Empty(report.Sent);
        Assert.Empty(harness.Push.Sent);
        Assert.Equal(CampaignStatus.Cancelled, (await harness.Store.GetCampaignAsync(campaign.Id, Ct))!.Status);
    }

    [Fact]
    public async Task Campaign_taken_by_another_dispatcher_is_skipped()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        var campaign = await harness.ScheduleNowAsync(Platform);
        Assert.True(await harness.Store.TryChangeStatusAsync(campaign.Id, CampaignStatus.Scheduled, CampaignStatus.Sending, Ct));

        Assert.Empty((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent);
        Assert.Empty(harness.Push.Sent);
    }
}
