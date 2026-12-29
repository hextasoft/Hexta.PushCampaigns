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
        Assert.Null(scheduled.NotBefore);

        harness.Time.Now = new DateTimeOffset(2026, 12, 2, 23, 0, 0, India);
        var held = await harness.Dispatcher.DispatchDueAsync(Ct);
        Assert.Empty(held.Sent);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 9, 0, 0, India), Assert.Single(held.Deferred).NotBefore);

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
    public async Task A_campaign_that_throws_does_not_hold_up_the_others_and_is_tried_again()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        await harness.AddAsync("c1", ShopA);
        var broken = await harness.ScheduleNowAsync(Platform);
        harness.Time.Advance(TimeSpan.FromSeconds(1));
        var fine = await harness.ScheduleNowAsync(TenantA);
        var cause = new InvalidOperationException("No credentials.");
        harness.Push.Handler = token => token.StartsWith("u1", StringComparison.Ordinal) ? throw cause : null;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Dispatcher.DispatchDueAsync(Ct));

        Assert.Same(cause, error);
        Assert.Equal(CampaignStatus.Sent, (await harness.Store.GetCampaignAsync(fine.Id, Ct))!.Status);
        Assert.Equal(CampaignStatus.Sending, (await harness.Store.GetCampaignAsync(broken.Id, Ct))!.Status);
        Assert.DoesNotContain(await harness.Store.GetResultsAsync(broken.Id, Ct), x => x.RecipientId == "u1");

        // The setting is corrected: the campaign goes out once its lease ended, to the person it missed.
        harness.Push.Handler = null;
        harness.Time.Advance(TimeSpan.FromSeconds(harness.Options.Dispatcher.LeaseSeconds + 1));
        Assert.Equal(broken.Id, Assert.Single((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent).CampaignId);
    }

    [Fact]
    public async Task Several_campaigns_that_throw_are_reported_together()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        await harness.ScheduleNowAsync(Platform);
        await harness.ScheduleNowAsync(Platform);
        harness.Push.Handler = _ => throw new InvalidOperationException("No credentials.");

        var error = await Assert.ThrowsAsync<AggregateException>(() => harness.Dispatcher.DispatchDueAsync(Ct));

        Assert.Equal(2, error.InnerExceptions.Count);
    }

    [Fact]
    public async Task Cancelling_the_run_stops_it_before_the_next_campaign()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        await harness.ScheduleNowAsync(Platform);
        await harness.ScheduleNowAsync(Platform);
        using var stop = new CancellationTokenSource();
        harness.Push.Handler = _ =>
        {
            stop.Cancel();
            throw new OperationCanceledException(stop.Token);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.Dispatcher.DispatchDueAsync(stop.Token));

        Assert.Single(harness.Push.Sent);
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
    public async Task Recipients_go_in_chunks_and_each_gets_their_own_notification()
    {
        var harness = new Harness(x => x.SendChunkSize = 2);
        for (var index = 0; index < 5; index++)
        {
            await harness.AddAsync($"u{index}");
        }

        await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal([2, 2, 1], harness.Push.BatchSizes);
        Assert.All(harness.Push.Sent, x => Assert.Single(FakePushService.Tokens0(x)));
    }

    [Fact]
    public async Task Batches_stay_within_the_delivery_limit()
    {
        var harness = new Harness(x => x.SendChunkSize = 10, maxNotificationsPerBatch: 3);
        for (var index = 0; index < 7; index++)
        {
            await harness.AddAsync($"u{index}");
        }

        await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal([3, 3, 1], harness.Push.BatchSizes);
    }

    [Fact]
    public async Task Android_is_data_only_with_every_key_high_priority_and_the_campaign_as_collapse_key()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        var picture = new Uri("https://cdn.example.com/diwali.png");
        var campaign = await harness.ScheduleNowAsync(Platform, contents: [new CampaignContent("en", "Diwali", "Offer", picture, "Plan")]);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        var sent = Assert.Single(harness.Push.Sent);
        var id = campaign.Id.ToString("D");
        Assert.Null(sent.Title);
        Assert.Null(sent.Body);
        Assert.Null(sent.ImageUrl);
        Assert.Null(sent.Link);
        Assert.Equal(PushPriority.High, sent.Priority);
        Assert.Equal(id, sent.CollapseKey);
        Assert.Equal(
            ["body", "campaignId", "channel", "image", "link", "openToken", "title"],
            sent.Data.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(id, sent.Data[CampaignDataKeys.CampaignId]);
        Assert.Equal("Diwali", sent.Data[CampaignDataKeys.Title]);
        Assert.Equal("Offer", sent.Data[CampaignDataKeys.Body]);
        Assert.Equal(picture.AbsoluteUri, sent.Data[CampaignDataKeys.Image]);
        Assert.Equal("plan", sent.Data[CampaignDataKeys.Link]);
        Assert.Equal("offers", sent.Data[CampaignDataKeys.Channel]);
    }

    [Fact]
    public async Task Iphone_gets_an_alert_with_the_same_keys_and_mutable_content_for_a_picture()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", devices: [PushDeviceKind.Ios]);
        await harness.AddAsync("u2", devices: [PushDeviceKind.Ios]);
        var picture = new Uri("https://cdn.example.com/diwali.png");
        var withPicture = await harness.ScheduleNowAsync(Platform, contents: [new CampaignContent("en", "Diwali", "Offer", picture, "https://example.com/blog")]);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        var sent = harness.Push.To("u1-Ios-0");
        Assert.Equal(("Diwali", "Offer", picture), (sent.Title, sent.Body, sent.ImageUrl));
        Assert.True(sent.Apple!.MutableContent);
        Assert.Null(sent.Link);
        Assert.Equal("https://example.com/blog", sent.Data[CampaignDataKeys.Link]);
        Assert.Equal(withPicture.Id.ToString("D"), sent.Data[CampaignDataKeys.CampaignId]);
        Assert.Null(sent.Priority);
        Assert.Null(sent.CollapseKey);
        Assert.True(sent.Data.ContainsKey(CampaignDataKeys.OpenToken));
    }

    [Fact]
    public async Task Iphone_always_gets_mutable_content_without_background_wake_and_no_link_leaves_the_key_out()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", devices: [PushDeviceKind.Ios]);
        await harness.ScheduleNowAsync(Platform);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        var sent = Assert.Single(harness.Push.Sent);
        Assert.Equal((true, false), (sent.Apple!.MutableContent, sent.Apple.ContentAvailable));
        Assert.False(sent.Data.ContainsKey(CampaignDataKeys.Link));
        Assert.False(sent.Data.ContainsKey(CampaignDataKeys.Image));
    }

    [Fact]
    public async Task One_person_with_three_kinds_of_device_gets_one_notification_per_kind()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", devices: [PushDeviceKind.Android, PushDeviceKind.Android, PushDeviceKind.Ios, PushDeviceKind.Browser]);
        await harness.ScheduleNowAsync(Platform);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(3, harness.Push.Sent.Count);
        Assert.Equal(2, FakePushService.Tokens0(harness.Push.To("u1-Android-0")).Count);
        var browser = harness.Push.To("u1-Browser-3");
        Assert.Equal("Diwali offer", browser.Title);
        Assert.Null(browser.Apple);
        Assert.Equal(
            harness.Push.To("u1-Ios-2").Data[CampaignDataKeys.OpenToken],
            browser.Data[CampaignDataKeys.OpenToken]);
    }

    [Fact]
    public async Task Browsers_get_the_page_itself_and_phones_only_the_link_key()
    {
        var withoutBase = new Harness();
        await withoutBase.AddAsync("u1", devices: [PushDeviceKind.Android, PushDeviceKind.Ios, PushDeviceKind.Browser]);
        await withoutBase.ScheduleNowAsync(Platform, contents: [new CampaignContent("en", "Diwali", "Offer", null, "plan")]);
        await withoutBase.Dispatcher.DispatchDueAsync(Ct);

        var browser = withoutBase.Push.To("u1-Browser-2");
        Assert.Equal(("plan", "/business/plan"), (browser.Data[CampaignDataKeys.Link], browser.Data[CampaignDataKeys.Url]));
        Assert.Null(browser.Link);
        Assert.False(withoutBase.Push.To("u1-Android-0").Data.ContainsKey(CampaignDataKeys.Url));
        Assert.False(withoutBase.Push.To("u1-Ios-1").Data.ContainsKey(CampaignDataKeys.Url));

        var withBase = new Harness(x => x.LinkBaseUrl = "https://app.example.com/");
        await withBase.AddAsync("u1", devices: [PushDeviceKind.Browser]);
        await withBase.AddAsync("u2", devices: [PushDeviceKind.Browser]);
        await withBase.ScheduleNowAsync(Platform, contents: [new CampaignContent("en", "Diwali", "Offer", null, "plan")]);
        await withBase.Dispatcher.DispatchDueAsync(Ct);
        Assert.Equal("https://app.example.com/business/plan", withBase.Push.To("u1-Browser-0").Data[CampaignDataKeys.Url]);

        var address = new Harness(x => x.LinkBaseUrl = "https://app.example.com");
        await address.AddAsync("u1", devices: [PushDeviceKind.Browser]);
        await address.ScheduleNowAsync(Platform, contents: [new CampaignContent("en", "Diwali", "Offer", null, "https://example.com/blog")]);
        await address.Dispatcher.DispatchDueAsync(Ct);
        Assert.Equal("https://example.com/blog", address.Push.To("u1-Browser-0").Data[CampaignDataKeys.Url]);
    }

    [Fact]
    public async Task Each_kind_of_device_goes_through_the_provider_configured_for_it()
    {
        var harness = new Harness(options => options.Providers[PushDeviceKind.Browser] = "WebPush");
        await harness.AddAsync("u1", devices: [PushDeviceKind.Android, PushDeviceKind.Ios, PushDeviceKind.Browser]);
        await harness.ScheduleNowAsync(Platform);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        var browser = Assert.IsType<DeviceListTarget>(harness.Push.To("u1-Browser-2").Target);
        Assert.Equal(["WebPush"], browser.Providers);
        Assert.Null(Assert.IsType<DeviceListTarget>(harness.Push.To("u1-Android-0").Target).Providers);
        Assert.Null(Assert.IsType<DeviceListTarget>(harness.Push.To("u1-Ios-1").Target).Providers);
    }

    [Fact]
    public async Task Without_providers_configured_every_device_goes_to_the_default_provider()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", devices: [PushDeviceKind.Android, PushDeviceKind.Browser]);
        await harness.ScheduleNowAsync(Platform);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.All(harness.Push.Sent, sent => Assert.Null(Assert.IsType<DeviceListTarget>(sent.Target).Providers));
    }

    [Fact]
    public async Task Open_token_reports_the_open_once_and_only_for_its_campaign()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        var campaign = await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        var token = Assert.Single(harness.Push.Sent).Data[CampaignDataKeys.OpenToken];

        Assert.False(await harness.Events.ReportOpenedByTokenAsync(token, Guid.NewGuid(), Ct));
        Assert.False(await harness.Events.ReportOpenedByTokenAsync(token[..^2] + "AA", null, Ct));
        Assert.False(await harness.Events.ReportOpenedByTokenAsync("not-a-token", null, Ct));
        Assert.True(await harness.Events.ReportOpenedByTokenAsync(token, campaign.Id, Ct));

        var opened = Assert.Single(await harness.Store.GetEventsAsync(campaign.Id, Ct));
        Assert.Equal(("u1", CampaignEventKind.Opened), (opened.RecipientId, opened.Kind));
    }

    [Fact]
    public async Task Open_token_expires_and_needs_the_same_key()
    {
        var harness = new Harness(x => x.Endpoints.OpenTokenDays = 2);
        await harness.AddAsync("u1");
        await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        var token = Assert.Single(harness.Push.Sent).Data[CampaignDataKeys.OpenToken];

        var otherKey = new Harness(x => x.Endpoints.OpenTokenKey = new string('k', 40));
        Assert.False(otherKey.Engine.OpenTokens.TryRead(token, Noon, out _, out _));

        harness.Time.Advance(TimeSpan.FromDays(2) + TimeSpan.FromSeconds(1));
        Assert.False(await harness.Events.ReportOpenedByTokenAsync(token, null, Ct));
    }

    [Fact]
    public async Task Abandoned_send_is_resumed_without_duplicates()
    {
        var harness = new Harness(x => x.SendChunkSize = 2);
        for (var index = 0; index < 5; index++)
        {
            await harness.AddAsync($"u{index}");
        }

        await harness.AddAsync("no", offers: false);
        var campaign = await harness.ScheduleNowAsync(Platform);

        // A dispatcher took it, recorded two people and the skip, then stopped (no renewal, no completion).
        Assert.True(await harness.Store.TryLeaseAsync(campaign.Id, Guid.NewGuid(), Noon, Noon.AddMinutes(10), Ct));
        await harness.Store.AddResultsAsync(
        [
            new(campaign.Id, "u0", RecipientOutcome.Sent, null, null, Noon),
            new(campaign.Id, "u1", RecipientOutcome.Sent, null, null, Noon),
            new(campaign.Id, "no", RecipientOutcome.Skipped, SkipReason.OptedOut, null, Noon),
        ],
        Ct);

        // While the lease holds, nobody else sends it.
        harness.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.Empty((await harness.Dispatcher.DispatchDueAsync(Ct)).Sent);
        Assert.Empty(harness.Push.Sent);

        harness.Time.Advance(TimeSpan.FromMinutes(6));
        var report = await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(["u2-Android-0", "u3-Android-0", "u4-Android-0"], harness.Push.Tokens.Order());
        Assert.Equal(5, Assert.Single(report.Sent).Summary.Sent);
        Assert.Equal(6, (await harness.Store.GetResultsAsync(campaign.Id, Ct)).Count);
        var stored = await harness.Store.GetCampaignAsync(campaign.Id, Ct);
        Assert.Equal((CampaignStatus.Sent, (DateTimeOffset?)null), (stored!.Status, stored.LockedUntil));
    }

    [Fact]
    public async Task Lease_is_renewed_after_every_chunk()
    {
        var harness = new Harness(x => x.SendChunkSize = 1);
        await harness.AddAsync("u1");
        await harness.AddAsync("u2");
        var campaign = await harness.ScheduleNowAsync(Platform);
        var until = new List<DateTimeOffset?>();
        harness.Push.Handler = _ =>
        {
            until.Add(harness.Store.GetCampaignAsync(campaign.Id, Ct).Result!.LockedUntil);
            harness.Time.Advance(TimeSpan.FromMinutes(1));
            return null;
        };

        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal([Noon.AddMinutes(10), Noon.AddMinutes(11)], until);
    }

    [Fact]
    public async Task Cancelling_while_sending_stops_after_the_current_chunk()
    {
        var harness = new Harness(x => x.SendChunkSize = 2);
        for (var index = 0; index < 6; index++)
        {
            await harness.AddAsync($"u{index}");
        }

        var campaign = await harness.ScheduleNowAsync(Platform);
        var cancelled = false;
        harness.Push.Handler = _ =>
        {
            if (!cancelled)
            {
                cancelled = true;
                harness.Service.CancelAsync(Platform, campaign.Id, Ct).GetAwaiter().GetResult();
            }

            return null;
        };

        var report = await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Empty(report.Sent);
        Assert.Equal(2, harness.Push.Sent.Count);
        Assert.Equal(2, (await harness.Store.GetResultsAsync(campaign.Id, Ct)).Count);
        Assert.Equal(CampaignStatus.Cancelled, (await harness.Store.GetCampaignAsync(campaign.Id, Ct))!.Status);
    }

    [Fact]
    public async Task Results_record_language_and_device_kinds()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", devices: [PushDeviceKind.Ios, PushDeviceKind.Android], preferredLanguage: "ta");
        var campaign = await harness.ScheduleNowAsync(Platform, contents: Text("en", "ta"));

        await harness.Dispatcher.DispatchDueAsync(Ct);

        var result = Assert.Single(await harness.Store.GetResultsAsync(campaign.Id, Ct));
        Assert.Equal("ta", result.Language);
        Assert.Equal([PushDeviceKind.Android, PushDeviceKind.Ios], result.DeviceKinds);
    }

    [Fact]
    public async Task Failed_devices_are_counted_and_a_success_resets_the_count()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        harness.Push.Handler = token => PushDelivery.Failure(token, new PushError(PushErrorCategory.ProviderRejected, "Rejected"));
        await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        Assert.Equal(2, Assert.Single(await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct)).Failures);

        harness.Push.Handler = null;
        await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        Assert.Equal(0, Assert.Single(await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct)).Failures);
    }

    [Fact]
    public async Task Dead_tokens_are_removed_and_failures_recorded()
    {
        var harness = new Harness(x => x.Dispatcher.RetryMinutes = 0);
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
