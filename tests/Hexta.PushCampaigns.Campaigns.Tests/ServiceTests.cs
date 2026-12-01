using static Hexta.PushCampaigns.Campaigns.Tests.Harness;

namespace Hexta.PushCampaigns.Campaigns.Tests;

public sealed class ServiceTests
{
    private static async Task<IReadOnlyList<string>> ProblemsAsync(IReadOnlyList<CampaignContent> contents, string name = "Diwali")
    {
        var harness = new Harness();
        var error = await Assert.ThrowsAsync<CampaignValidationException>(() =>
            harness.Service.CreateDraftAsync(Platform, name, contents, [], Ct));
        return error.Problems;
    }

    [Fact]
    public async Task Draft_is_saved_for_the_sender_without_the_person()
    {
        var harness = new Harness();
        var draft = await harness.Service.CreateDraftAsync(TenantA, " Pongal ", Text("en", "ta"), [new("state", ["33"])], Ct);

        Assert.Equal(CampaignStatus.Draft, draft.Status);
        Assert.Equal("Pongal", draft.Name);
        Assert.Equal(PushSender.Tenant(ShopA), draft.Sender);
        Assert.Equal(Noon, draft.CreatedAt);
        Assert.Equal(draft, await harness.Service.GetAsync(TenantA, draft.Id, Ct));
        Assert.Single(await harness.Service.ListAsync(PushSender.Tenant(ShopA, "someone-else"), Ct));
    }

    [Fact]
    public async Task Text_in_the_default_language_is_required() =>
        Assert.Contains(await ProblemsAsync(Text("ta")), x => x.Contains("default language \"en\"", StringComparison.Ordinal));

    [Fact]
    public async Task Text_must_be_in_configured_languages_once_each()
    {
        var problems = await ProblemsAsync([.. Text("en"), .. Text("fr"), .. Text("ta"), .. Text("ta")]);
        Assert.Contains(problems, x => x.Contains("\"fr\" is not one of the configured languages", StringComparison.Ordinal));
        Assert.Contains(problems, x => x.Contains("more than one text in \"ta\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Text_limits_follow_configuration()
    {
        var problems = await ProblemsAsync([new CampaignContent("en", new string('a', 66), new string('b', 241))]);
        Assert.Contains(problems, x => x.Contains("title in \"en\" is longer than 65", StringComparison.Ordinal));
        Assert.Contains(problems, x => x.Contains("text in \"en\" is longer than 240", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("/business/plan")]
    [InlineData("orders")]
    [InlineData("http://example.com")]
    [InlineData("javascript:alert(1)")]
    [InlineData("//evil.example.com")]
    public async Task Links_must_be_configured_keys_or_https(string link) =>
        Assert.Contains(
            await ProblemsAsync([new CampaignContent("en", "Title", "Body", null, link)]),
            x => x.Contains("must be one of the configured links (plan) or an https address", StringComparison.Ordinal));

    [Theory]
    [InlineData("PLAN", "plan")]
    [InlineData("https://example.com/blog", "https://example.com/blog")]
    public async Task Link_keys_are_stored_as_configured(string link, string stored)
    {
        var harness = new Harness();
        var draft = await harness.Service.CreateDraftAsync(Platform, "x", [new CampaignContent("en", "Title", "Body", null, link)], [], Ct);
        Assert.Equal(stored, Assert.Single(draft.Contents).Link);
    }

    [Fact]
    public async Task Picture_must_be_https() =>
        Assert.Contains(
            await ProblemsAsync([new CampaignContent("en", "Title", "Body", new Uri("http://example.com/a.png"))]),
            x => x.Contains("https", StringComparison.Ordinal));

    [Fact]
    public async Task Name_and_empty_text_are_checked()
    {
        var problems = await ProblemsAsync([new CampaignContent("en", " ", "")], name: "");
        Assert.Contains(problems, x => x.Contains("needs a name", StringComparison.Ordinal));
        Assert.Contains(problems, x => x.Contains("title in \"en\" is empty", StringComparison.Ordinal));
        Assert.Contains(problems, x => x.Contains("text in \"en\" is empty", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Another_tenant_cannot_see_or_change_a_campaign()
    {
        var harness = new Harness();
        var draft = await harness.Service.CreateDraftAsync(TenantA, "Mine", Text(), [], Ct);
        var other = PushSender.Tenant(ShopB, "owner-b");

        Assert.Null(await harness.Service.GetAsync(other, draft.Id, Ct));
        Assert.Null(await harness.Service.GetAsync(Platform, draft.Id, Ct));
        Assert.Null(await harness.Service.GetSummaryAsync(other, draft.Id, Ct));
        Assert.Empty(await harness.Service.ListAsync(other, Ct));
        await Assert.ThrowsAsync<CampaignValidationException>(() => harness.Service.UpdateDraftAsync(other, draft.Id, "x", Text(), [], Ct));
        await Assert.ThrowsAsync<CampaignValidationException>(() => harness.Service.ScheduleAsync(other, draft.Id, null, Ct));
        await Assert.ThrowsAsync<CampaignValidationException>(() => harness.Service.CancelAsync(other, draft.Id, Ct));
        await Assert.ThrowsAsync<CampaignValidationException>(() => harness.Service.TestSendAsync(other, draft.Id, Ct));
    }

    [Fact]
    public async Task Drafts_and_scheduled_campaigns_can_change_but_not_once_sending()
    {
        var harness = new Harness();
        var campaign = await harness.ScheduleNowAsync(Platform);
        var changed0 = await harness.Service.UpdateDraftAsync(Platform, campaign.Id, "Renamed", Text(), [], Ct);
        Assert.Equal((CampaignStatus.Scheduled, campaign.ScheduledFor, "Renamed"), (changed0.Status, changed0.ScheduledFor, changed0.Name));
        Assert.Equal(CampaignStatus.Scheduled, (await harness.Store.GetCampaignAsync(campaign.Id, Ct))!.Status);

        Assert.True(await harness.Store.TryChangeStatusAsync(campaign.Id, CampaignStatus.Scheduled, CampaignStatus.Sending, Ct));
        var error = await Assert.ThrowsAsync<CampaignValidationException>(() => harness.Service.UpdateDraftAsync(Platform, campaign.Id, "x", Text(), [], Ct));
        Assert.Equal(CampaignProblemKind.Conflict, error.Kind);

        var draft = await harness.Service.CreateDraftAsync(Platform, "Draft", Text(), [], Ct);
        var changed = await harness.Service.UpdateDraftAsync(Platform, draft.Id, "Renamed", Text("en", "hi"), [new("plan", ["gold"])], Ct);
        Assert.Equal("Renamed", changed.Name);
        Assert.Equal(2, changed.Contents.Count);
        Assert.Single(changed.Audience);
    }

    [Fact]
    public async Task Schedule_in_the_past_means_now()
    {
        var harness = new Harness();
        var draft = await harness.Service.CreateDraftAsync(Platform, "Now", Text(), [], Ct);
        var scheduled = await harness.Service.ScheduleAsync(Platform, draft.Id, Noon.AddDays(-1), Ct);
        Assert.Equal(Noon, scheduled.ScheduledFor);
        Assert.Null(scheduled.NotBefore);
    }

    [Fact]
    public async Task Scheduled_campaign_can_be_rescheduled_and_cancelled_but_sent_cannot()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        var draft = await harness.Service.CreateDraftAsync(Platform, "Later", Text(), [], Ct);
        await harness.Service.ScheduleAsync(Platform, draft.Id, Noon.AddHours(1), Ct);
        var moved = await harness.Service.ScheduleAsync(Platform, draft.Id, Noon.AddHours(3), Ct);
        Assert.Equal(Noon.AddHours(3), moved.ScheduledFor);

        var cancelled = await harness.Service.CancelAsync(Platform, draft.Id, Ct);
        Assert.Equal(CampaignStatus.Cancelled, cancelled.Status);
        await Assert.ThrowsAsync<CampaignValidationException>(() => harness.Service.ScheduleAsync(Platform, draft.Id, null, Ct));

        var sent = await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        var error = await Assert.ThrowsAsync<CampaignValidationException>(() => harness.Service.CancelAsync(Platform, sent.Id, Ct));
        Assert.Equal(CampaignProblemKind.Conflict, error.Kind);
    }

    [Fact]
    public async Task Missing_campaign_is_not_found()
    {
        var harness = new Harness();
        var error = await Assert.ThrowsAsync<CampaignValidationException>(() => harness.Service.ScheduleAsync(Platform, Guid.NewGuid(), null, Ct));
        Assert.Equal(CampaignProblemKind.NotFound, error.Kind);
    }

    [Fact]
    public async Task Duplicate_makes_a_new_draft_with_the_same_text_audience_devices_and_festival()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        var original = await harness.Service.CreateDraftAsync(
            Platform,
            new CampaignDraft("Pongal", Text("en", "ta"), [new("state", ["33"])], [PushDeviceKind.Android], "pongal"),
            Ct);
        await harness.Service.ScheduleAsync(Platform, original.Id, null, Ct);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        var copy = await harness.Service.DuplicateAsync(Platform, original.Id, Ct);

        Assert.NotEqual(original.Id, copy.Id);
        Assert.Equal(("Pongal (copy)", CampaignStatus.Draft, "pongal"), (copy.Name, copy.Status, copy.Festival));
        Assert.Equal(original.Contents, copy.Contents);
        Assert.Equal([PushDeviceKind.Android], copy.Devices);
        Assert.Null(copy.ScheduledFor);
        Assert.Equal("Pongal (copy)", (await harness.Service.DuplicateAsync(Platform, copy.Id, Ct)).Name);
    }

    [Fact]
    public async Task Only_drafts_and_cancelled_campaigns_without_results_can_be_deleted()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        var draft = await harness.Service.CreateDraftAsync(Platform, "x", Text(), [], Ct);
        await harness.Service.DeleteAsync(Platform, draft.Id, Ct);
        Assert.Null(await harness.Store.GetCampaignAsync(draft.Id, Ct));

        var scheduled = await harness.ScheduleNowAsync(Platform);
        Assert.Equal(
            CampaignProblemKind.Conflict,
            (await Assert.ThrowsAsync<CampaignValidationException>(() => harness.Service.DeleteAsync(Platform, scheduled.Id, Ct))).Kind);

        // Cancelled part-way: its results stay for the weekly counts.
        await harness.Store.AddResultsAsync([new(scheduled.Id, "u1", RecipientOutcome.Sent, null, null, Noon)], Ct);
        await harness.Service.CancelAsync(Platform, scheduled.Id, Ct);
        Assert.Equal(
            CampaignProblemKind.Conflict,
            (await Assert.ThrowsAsync<CampaignValidationException>(() => harness.Service.DeleteAsync(Platform, scheduled.Id, Ct))).Kind);
    }

    [Fact]
    public async Task Devices_and_festival_are_checked()
    {
        var harness = new Harness();
        var error = await Assert.ThrowsAsync<CampaignValidationException>(() => harness.Service.CreateDraftAsync(
            TenantA,
            new CampaignDraft("x", Text(), [], [PushDeviceKind.Android], "Pongal 2027!"),
            Ct));
        Assert.Contains(error.Problems, x => x.Contains("don't reach Android", StringComparison.Ordinal));
        Assert.Contains(error.Problems, x => x.Contains("festival key", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Page_of_campaigns_with_their_counts()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        await harness.AddAsync("u2", offers: false);
        var sent = await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        await harness.Events.ReportOpenedAsync(sent.Id, "u1", Ct);
        harness.Time.Advance(TimeSpan.FromMinutes(1));
        var draft = await harness.Service.CreateDraftAsync(Platform, "Later", Text(), [], Ct);

        var (page, totals) = await harness.Service.ListPageAsync(Platform, null, 1, 1, Ct);
        Assert.Equal(2, page.Total);
        Assert.Equal(draft.Id, Assert.Single(page.Items).Id);
        Assert.Empty(totals);

        (page, totals) = await harness.Service.ListPageAsync(Platform, CampaignStatus.Sent, 1, 10, Ct);
        Assert.Equal(sent.Id, Assert.Single(page.Items).Id);
        Assert.Equal(new CampaignTotals(1, 0, 1, 1, 1), totals[sent.Id]);
    }

    [Fact]
    public async Task Report_by_language_device_and_day_and_paged_details()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", preferredLanguage: "ta");
        await harness.AddAsync("u2", devices: [PushDeviceKind.Ios]);
        await harness.AddAsync("u3", offers: false);
        var campaign = await harness.ScheduleNowAsync(Platform, contents: Text("en", "ta"));
        await harness.Dispatcher.DispatchDueAsync(Ct);
        harness.Time.Advance(TimeSpan.FromDays(1));
        await harness.Events.ReportOpenedAsync(campaign.Id, "u1", Ct);

        var report = await harness.Service.GetReportAsync(Platform, campaign.Id, Ct);

        Assert.NotNull(report);
        Assert.Equal(2, report.Totals.Sent);
        Assert.Equal([new CampaignBreakdown("en", 1, 0, 0), new CampaignBreakdown("ta", 1, 0, 1, 1)], report.ByLanguage);
        Assert.Equal([new CampaignBreakdown("android", 1, 0, 1, 1), new CampaignBreakdown("ios", 1, 0, 0)], report.ByDevice);
        Assert.Equal([new CampaignBreakdown("2026-12-02", 2, 0, 0), new CampaignBreakdown("2026-12-03", 0, 0, 1, 1)], report.ByDay);
        Assert.Null(await harness.Service.GetReportAsync(TenantA, campaign.Id, Ct));

        var details = await harness.Service.GetResultPageAsync(Platform, campaign.Id, null, 2, 2, Ct);
        Assert.Equal(3, details!.Total);
        Assert.Equal("u3", Assert.Single(details.Items).RecipientId);
        var skipped = await harness.Service.GetResultPageAsync(Platform, campaign.Id, RecipientOutcome.Skipped, 1, 10, Ct);
        Assert.Equal(SkipReason.OptedOut, Assert.Single(skipped!.Items).SkipReason);
    }

    [Fact]
    public async Task Options_for_each_kind_of_dimension()
    {
        var harness = new Harness();
        harness.Source.Options["plan"] = [new PushOption("x", "X")];

        Assert.Equal(new PushOption("33", "Tamil Nadu"), (await harness.Service.GetOptionsAsync(Platform, "state", Ct))!.Single(x => x.Value == "33"));
        Assert.Equal(["free", "gold"], (await harness.Service.GetOptionsAsync(Platform, "plan", Ct))!.Select(x => x.Value));
        Assert.Null(await harness.Service.GetOptionsAsync(TenantA, "plan", Ct));
        Assert.Equal(["en", "hi", "ta"], (await harness.Service.GetOptionsAsync(Platform, "language", Ct))!.Select(x => x.Value));
        Assert.Equal(["browser"], (await harness.Service.GetOptionsAsync(TenantA, "device", Ct))!.Select(x => x.Value));
        Assert.Empty((await harness.Service.GetOptionsAsync(Platform, "lastSale", Ct))!);
        Assert.Null(await harness.Service.GetOptionsAsync(Platform, "nothing", Ct));
    }

    [Fact]
    public async Task Test_send_goes_to_the_editors_own_devices_only_and_is_not_counted()
    {
        var harness = new Harness(x => x.WeeklyCap = 1);
        await harness.AddAsync("c1", ShopA, offers: true);
        await harness.Registry.RegisterDeviceAsync(AudienceScope.Users, "owner-a", "owner-phone", PushDeviceKind.Android, "ta-IN", Ct);
        var draft = await harness.Service.CreateDraftAsync(TenantA, "Pongal", Text("en", "ta"), [], Ct);

        harness.Time.Now = new DateTimeOffset(2026, 12, 2, 23, 0, 0, TimeSpan.FromHours(5.5));
        var result = await harness.Service.TestSendAsync(TenantA, draft.Id, Ct);

        Assert.True(result.Succeeded);
        var sent = Assert.Single(harness.Push.Sent);
        Assert.Equal(["owner-phone"], FakePushService.Tokens0(sent));
        Assert.Equal("Title ta", sent.Data[CampaignDataKeys.Title]);
        Assert.Equal("1", sent.Data[CampaignDataKeys.Test]);
        Assert.Empty(await harness.Store.GetResultsAsync(draft.Id, Ct));
        Assert.Equal(CampaignStatus.Draft, (await harness.Store.GetCampaignAsync(draft.Id, Ct))!.Status);
        Assert.Empty(await harness.Store.CountSentSinceAsync(PushSenderKind.Platform, ["owner-a"], Noon.AddDays(-7), null, Ct));
        Assert.Equal(harness.Push.Sent.Single().Data[CampaignDataKeys.CampaignId], draft.Id.ToString("D"));
        Assert.False(harness.Push.Sent.Single().Data.ContainsKey(CampaignDataKeys.OpenToken));
    }

    [Fact]
    public async Task Test_send_without_a_device_or_a_person()
    {
        var harness = new Harness();
        var draft = await harness.Service.CreateDraftAsync(Platform, "x", Text(), [], Ct);

        var result = await harness.Service.TestSendAsync(Platform, draft.Id, Ct);
        Assert.False(result.Succeeded);
        Assert.Equal(PushErrorCategory.InvalidRequest, result.Error!.Category);

        await Assert.ThrowsAsync<CampaignValidationException>(() => harness.Service.TestSendAsync(PushSender.Platform(), draft.Id, Ct));
    }

    [Fact]
    public async Task Summary_counts_results_opens_and_actions_once_per_person()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        await harness.AddAsync("u2");
        await harness.AddAsync("u3", offers: false);
        var campaign = await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.True(await harness.Events.ReportOpenedAsync(campaign.Id, "u1", Ct));
        Assert.True(await harness.Events.ReportOpenedAsync(campaign.Id, "u1", Ct));
        Assert.True(await harness.Events.ReportOpenedAsync(campaign.Id, "u2", Ct));
        Assert.True(await harness.Events.ReportActionAsync(campaign.Id, "u1", "plan-paid", Ct));
        Assert.True(await harness.Events.ReportActionAsync(campaign.Id, "u1", "plan-paid", Ct));
        Assert.False(await harness.Events.ReportOpenedAsync(Guid.NewGuid(), "u1", Ct));

        var summary = await harness.Service.GetSummaryAsync(Platform, campaign.Id, Ct);
        Assert.NotNull(summary);
        Assert.Equal(2, summary.Sent);
        Assert.Equal(0, summary.Failed);
        Assert.Equal(1, summary.Skipped[SkipReason.OptedOut]);
        Assert.Equal(2, summary.Opened);
        Assert.Equal(1, summary.Actions["plan-paid"]);
    }

    [Fact]
    public async Task Turned_off_sender_cannot_create()
    {
        var harness = new Harness(x => x.Senders.Platform.Enabled = false);
        var error = await Assert.ThrowsAsync<CampaignValidationException>(() => harness.Service.CreateDraftAsync(Platform, "x", Text(), [], Ct));
        Assert.Contains("turned off", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Registering_a_known_token_moves_it_to_the_new_person()
    {
        var harness = new Harness();
        await harness.Registry.RegisterDeviceAsync(AudienceScope.Users, "u1", "shared", PushDeviceKind.Android, null, Ct);
        await harness.Registry.RegisterDeviceAsync(AudienceScope.Users, "u2", "shared", PushDeviceKind.Android, null, Ct);

        Assert.Empty(await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
        Assert.Single(await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u2"], Ct));

        await harness.Registry.RemoveDeviceAsync(AudienceScope.Users, "shared", Ct);
        Assert.Empty(await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u2"], Ct));
    }
}
