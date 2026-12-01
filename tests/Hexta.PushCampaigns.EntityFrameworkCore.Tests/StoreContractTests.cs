using Hexta.PushCampaigns.Campaigns;

namespace Hexta.PushCampaigns.EntityFrameworkCore.Tests;

/// <summary>
/// What every <see cref="IPushCampaignStore"/> must do, run against the in-memory store and the Entity Framework Core
/// store on SQLite, so both behave the same.
/// </summary>
public abstract class StoreContractTests : IDisposable
{
    protected static readonly DateTimeOffset Noon = new(2026, 12, 2, 6, 30, 0, TimeSpan.Zero);

    private static readonly AudienceScope ShopA = AudienceScope.CustomersOf("shop-a");
    private static readonly AudienceScope ShopB = AudienceScope.CustomersOf("shop-b");

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A store; every call gives one over the same data (like a new request scope).</summary>
    protected abstract IPushCampaignStore Store();

    public virtual void Dispose() => GC.SuppressFinalize(this);

    private static PushCampaign Campaign(PushSender? sender = null, CampaignStatus status = CampaignStatus.Draft, DateTimeOffset? created = null) => new()
    {
        Id = Guid.NewGuid(),
        Sender = sender ?? PushSender.Platform(),
        Name = "Pongal",
        Contents =
        [
            new CampaignContent("en", "Happy Pongal {FirstName}", "Gold 30% off", new Uri("https://cdn.example.com/a.png"), "plan", "k1", "k2", new Uri("https://cdn.example.com/d.png")),
            new CampaignContent("ta", "பொங்கல் நல்வாழ்த்துகள்", "தங்கம் 30% தள்ளுபடி"),
        ],
        Audience =
        [
            new AudienceCondition("state", ["33", "34"], Exclude: true),
            new AudienceCondition("lastActive", [], DaysComparison.WithinLast, 30),
        ],
        Devices = [PushDeviceKind.Android, PushDeviceKind.Ios],
        Festival = "pongal",
        Status = status,
        CreatedAt = created ?? Noon,
        CreatedBy = "admin-1",
    };

    private async Task<PushCampaign> SavedAsync(PushCampaign campaign)
    {
        await Store().SaveCampaignAsync(campaign, Ct);
        return campaign;
    }

    [Fact]
    public async Task Campaign_round_trips_every_field()
    {
        var campaign = Campaign(PushSender.Tenant("shop-a"), CampaignStatus.Scheduled) with
        {
            ScheduledFor = Noon.AddHours(2),
            NotBefore = Noon.AddHours(3),
            SentAt = Noon.AddHours(4),
            LockedUntil = Noon.AddHours(5),
            LeaseId = Guid.NewGuid(),
            ScheduledBy = "owner-a",
            Targeted = 12,
            ArchivedTotals = new CampaignTotals(1, 2, 3, 4, 5),
        };
        await Store().SaveCampaignAsync(campaign, Ct);

        var read = await Store().GetCampaignAsync(campaign.Id, Ct);

        Assert.NotNull(read);
        Assert.Equal(campaign.Contents, read.Contents);
        Assert.Equal(campaign.Devices, read.Devices);
        Assert.Equal(campaign.Audience.Count, read.Audience.Count);
        Assert.Equal(["33", "34"], read.Audience[0].Values);
        Assert.True(read.Audience[0].Exclude);
        Assert.Equal((DaysComparison.WithinLast, 30), (read.Audience[1].Comparison!.Value, read.Audience[1].Days!.Value));
        Assert.Equal(campaign with { Contents = read.Contents, Audience = read.Audience, Devices = read.Devices }, read);
    }

    [Fact]
    public async Task Saving_again_replaces_and_missing_is_null()
    {
        var campaign = await SavedAsync(Campaign());
        await Store().SaveCampaignAsync(campaign with { Name = "Renamed", Contents = [new CampaignContent("en", "T", "B")] }, Ct);

        var read = await Store().GetCampaignAsync(campaign.Id, Ct);
        Assert.Equal("Renamed", read!.Name);
        Assert.Single(read.Contents);
        Assert.Null(await Store().GetCampaignAsync(Guid.NewGuid(), Ct));
    }

    [Fact]
    public async Task List_pages_newest_first_by_sender_and_status()
    {
        var shop = PushSender.Tenant("shop-a");
        var older = await SavedAsync(Campaign(shop, created: Noon.AddDays(-1)));
        var newer = await SavedAsync(Campaign(shop, CampaignStatus.Sent, Noon));
        await SavedAsync(Campaign(PushSender.Tenant("shop-b")));
        await SavedAsync(Campaign());

        var page = await Store().ListCampaignsAsync(PushSenderKind.Tenant, "shop-a", null, 0, 1, Ct);
        Assert.Equal(2, page.Total);
        Assert.Equal(newer.Id, Assert.Single(page.Items).Id);
        Assert.Equal(older.Id, Assert.Single((await Store().ListCampaignsAsync(PushSenderKind.Tenant, "shop-a", null, 1, 5, Ct)).Items).Id);
        Assert.Equal(newer.Id, Assert.Single((await Store().ListCampaignsAsync(PushSenderKind.Tenant, "shop-a", CampaignStatus.Sent, 0, 5, Ct)).Items).Id);
        Assert.Equal(1, (await Store().ListCampaignsAsync(PushSenderKind.Platform, null, null, 0, 5, Ct)).Total);
    }

    [Fact]
    public async Task Due_campaigns_are_scheduled_ones_whose_time_came_and_abandoned_sends()
    {
        var due = await SavedAsync(Campaign(status: CampaignStatus.Scheduled) with { ScheduledFor = Noon.AddMinutes(-1) });
        await SavedAsync(Campaign(status: CampaignStatus.Scheduled) with { ScheduledFor = Noon.AddMinutes(1) });
        await SavedAsync(Campaign(status: CampaignStatus.Scheduled) with { ScheduledFor = Noon.AddMinutes(-1), NotBefore = Noon.AddHours(1) });
        var abandoned = await SavedAsync(Campaign(status: CampaignStatus.Sending) with { LockedUntil = Noon.AddSeconds(-1) });
        await SavedAsync(Campaign(status: CampaignStatus.Sending) with { LockedUntil = Noon.AddMinutes(5) });
        await SavedAsync(Campaign(status: CampaignStatus.Sending));
        await SavedAsync(Campaign());

        var found = await Store().GetDueCampaignsAsync(Noon, Ct);

        Assert.Equal(new[] { due.Id, abandoned.Id }.Order(), found.Select(x => x.Id).Order());
    }

    [Fact]
    public async Task Status_changes_only_from_the_expected_status_and_clears_the_lease()
    {
        var campaign = await SavedAsync(Campaign(status: CampaignStatus.Sending) with { LockedUntil = Noon, LeaseId = Guid.NewGuid() });

        Assert.False(await Store().TryChangeStatusAsync(campaign.Id, CampaignStatus.Scheduled, CampaignStatus.Cancelled, Ct));
        Assert.True(await Store().TryChangeStatusAsync(campaign.Id, CampaignStatus.Sending, CampaignStatus.Cancelled, Ct));

        var read = await Store().GetCampaignAsync(campaign.Id, Ct);
        Assert.Equal((CampaignStatus.Cancelled, (DateTimeOffset?)null, (Guid?)null), (read!.Status, read.LockedUntil, read.LeaseId));
    }

    [Fact]
    public async Task Lease_is_taken_once_renewed_by_its_holder_and_taken_over_after_it_expires()
    {
        var campaign = await SavedAsync(Campaign(status: CampaignStatus.Scheduled) with { ScheduledFor = Noon });
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        Assert.True(await Store().TryLeaseAsync(campaign.Id, first, Noon, Noon.AddMinutes(10), Ct));
        Assert.False(await Store().TryLeaseAsync(campaign.Id, second, Noon.AddMinutes(1), Noon.AddMinutes(11), Ct));
        Assert.True(await Store().RenewLeaseAsync(campaign.Id, first, Noon.AddMinutes(20), Ct));
        Assert.False(await Store().RenewLeaseAsync(campaign.Id, second, Noon.AddMinutes(20), Ct));
        Assert.False(await Store().TryLeaseAsync(campaign.Id, second, Noon.AddMinutes(15), Noon.AddMinutes(25), Ct));

        Assert.True(await Store().TryLeaseAsync(campaign.Id, second, Noon.AddMinutes(21), Noon.AddMinutes(31), Ct));
        Assert.False(await Store().RenewLeaseAsync(campaign.Id, first, Noon.AddMinutes(40), Ct));
        Assert.False(await Store().CompleteSendAsync(campaign.Id, first, Noon.AddMinutes(22), Ct));
        Assert.True(await Store().CompleteSendAsync(campaign.Id, second, Noon.AddMinutes(22), Ct));

        var read = await Store().GetCampaignAsync(campaign.Id, Ct);
        Assert.Equal((CampaignStatus.Sent, Noon.AddMinutes(22), (Guid?)null), (read!.Status, read.SentAt!.Value, read.LeaseId));
    }

    [Fact]
    public async Task Future_or_cancelled_campaigns_cannot_be_leased()
    {
        var future = await SavedAsync(Campaign(status: CampaignStatus.Scheduled) with { ScheduledFor = Noon.AddHours(1) });
        var cancelled = await SavedAsync(Campaign(status: CampaignStatus.Cancelled));

        Assert.False(await Store().TryLeaseAsync(future.Id, Guid.NewGuid(), Noon, Noon.AddMinutes(10), Ct));
        Assert.False(await Store().TryLeaseAsync(cancelled.Id, Guid.NewGuid(), Noon, Noon.AddMinutes(10), Ct));
    }

    [Fact]
    public async Task Releasing_a_lease_puts_the_campaign_back_on_the_schedule()
    {
        var campaign = await SavedAsync(Campaign(status: CampaignStatus.Scheduled) with { ScheduledFor = Noon });
        var lease = Guid.NewGuid();
        await Store().TryLeaseAsync(campaign.Id, lease, Noon, Noon.AddMinutes(10), Ct);

        Assert.False(await Store().ReleaseLeaseAsync(campaign.Id, Guid.NewGuid(), Noon.AddHours(2), Ct));
        Assert.True(await Store().ReleaseLeaseAsync(campaign.Id, lease, Noon.AddHours(2), Ct));

        var read = await Store().GetCampaignAsync(campaign.Id, Ct);
        Assert.Equal((CampaignStatus.Scheduled, Noon.AddHours(2), (Guid?)null), (read!.Status, read.NotBefore!.Value, read.LeaseId));
        Assert.Empty(await Store().GetDueCampaignsAsync(Noon.AddHours(1), Ct));
    }

    [Fact]
    public async Task Defer_only_holds_scheduled_campaigns_and_targeted_is_kept()
    {
        var scheduled = await SavedAsync(Campaign(status: CampaignStatus.Scheduled));
        var draft = await SavedAsync(Campaign());

        Assert.True(await Store().TryDeferAsync(scheduled.Id, Noon.AddHours(3), Ct));
        Assert.False(await Store().TryDeferAsync(draft.Id, Noon.AddHours(3), Ct));
        await Store().SetTargetedAsync(scheduled.Id, 42, Ct);

        var read = await Store().GetCampaignAsync(scheduled.Id, Ct);
        Assert.Equal((Noon.AddHours(3), 42), (read!.NotBefore!.Value, read.Targeted!.Value));
    }

    [Fact]
    public async Task Devices_are_kept_per_scope_and_move_between_people()
    {
        await Store().UpsertDeviceAsync(new PushDevice(ShopA, "c1", "token-1", PushDeviceKind.Browser, "ta-IN", Noon, 0, "Asia/Kolkata"), Ct);
        await Store().UpsertDeviceAsync(new PushDevice(ShopB, "c1", "token-1", PushDeviceKind.Browser, null, Noon), Ct);
        await Store().UpsertDeviceAsync(new PushDevice(ShopA, "c2", "token-1", PushDeviceKind.Browser, "en", Noon.AddHours(1)), Ct);

        Assert.Empty(await Store().GetDevicesAsync(ShopA, ["c1"], Ct));
        var moved = Assert.Single(await Store().GetDevicesAsync(ShopA, ["c2"], Ct));
        Assert.Equal(("en", Noon.AddHours(1), "Asia/Kolkata"), (moved.Language, moved.RegisteredAt, moved.TimeZone));
        Assert.Single(await Store().GetDevicesAsync(ShopB, ["c1"], Ct));
        Assert.Empty(await Store().GetDevicesAsync(AudienceScope.Users, ["c1", "c2"], Ct));

        await Store().RemoveDeviceAsync(ShopA, "token-1", Ct);
        Assert.Empty(await Store().GetDevicesAsync(ShopA, ["c2"], Ct));
        Assert.Single(await Store().GetDevicesAsync(ShopB, ["c1"], Ct));
    }

    [Fact]
    public async Task Saving_a_device_again_keeps_language_and_time_zone_unless_cleared()
    {
        await Store().UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u1", "phone", PushDeviceKind.Android, "ta-IN", Noon, 0, "Asia/Kolkata"), Ct);

        // Null: the registration doesn't say, so what is stored stays.
        await Store().UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u1", "phone", PushDeviceKind.Android, null, Noon.AddHours(1)), Ct);
        var kept = Assert.Single(await Store().GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
        Assert.Equal(("ta-IN", "Asia/Kolkata", Noon.AddHours(1)), (kept.Language, kept.TimeZone, kept.RegisteredAt));

        // A new value replaces; an empty string clears.
        await Store().UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u1", "phone", PushDeviceKind.Android, "hi-IN", Noon, 0, string.Empty), Ct);
        var changed = Assert.Single(await Store().GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
        Assert.Equal(("hi-IN", (string?)null), (changed.Language, changed.TimeZone));

        await Store().UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u1", "phone", PushDeviceKind.Android, string.Empty, Noon), Ct);
        Assert.Null(Assert.Single(await Store().GetDevicesAsync(AudienceScope.Users, ["u1"], Ct)).Language);

        // A brand-new device given "" stores none.
        await Store().UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u2", "tablet", PushDeviceKind.Android, string.Empty, Noon, 0, string.Empty), Ct);
        var fresh = Assert.Single(await Store().GetDevicesAsync(AudienceScope.Users, ["u2"], Ct));
        Assert.Equal(((string?)null, (string?)null), (fresh.Language, fresh.TimeZone));
    }

    [Fact]
    public async Task Find_devices_sees_inactive_ones_in_the_scope_only()
    {
        await Store().UpsertDeviceAsync(new PushDevice(ShopA, "c1", "live", PushDeviceKind.Android, "ta", Noon), Ct);
        await Store().UpsertDeviceAsync(new PushDevice(ShopA, "c2", "dead", PushDeviceKind.Android, null, Noon), Ct);
        await Store().UpsertDeviceAsync(new PushDevice(ShopB, "c9", "other-shop", PushDeviceKind.Android, null, Noon), Ct);
        await Store().RecordDeviceOutcomesAsync(ShopA, [], [], ["dead"], Ct);

        Assert.Empty(await Store().GetDevicesAsync(ShopA, ["c2"], Ct));
        var found = (await Store().FindDevicesAsync(ShopA, ["live", "dead", "other-shop", "unknown"], Ct)).ToDictionary(x => x.Token);
        Assert.Equal(["dead", "live"], found.Keys.Order());
        Assert.True(found["live"].IsActive);
        Assert.False(found["dead"].IsActive);
        Assert.NotNull(found["dead"].InactiveSince);
        Assert.Equal("c2", found["dead"].RecipientId);
        Assert.Empty(await Store().FindDevicesAsync(ShopA, [], Ct));
    }

    [Fact]
    public async Task Add_if_new_never_brings_back_moves_or_changes_a_known_device()
    {
        await Store().UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u1", "known", PushDeviceKind.Android, "ta-IN", Noon, 0, "Asia/Kolkata"), Ct);
        await Store().UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u1", "gone", PushDeviceKind.Android, null, Noon), Ct);
        await Store().RecordDeviceOutcomesAsync(AudienceScope.Users, [], [], ["gone"], Ct);

        Assert.False(await Store().AddDeviceIfNewAsync(new PushDevice(AudienceScope.Users, "u2", "known", PushDeviceKind.Ios, "en", Noon.AddHours(1)), Ct));
        Assert.False(await Store().AddDeviceIfNewAsync(new PushDevice(AudienceScope.Users, "u1", "gone", PushDeviceKind.Android, null, Noon.AddHours(1)), Ct));
        Assert.True(await Store().AddDeviceIfNewAsync(new PushDevice(AudienceScope.Users, "u3", "new", PushDeviceKind.Ios, "hi", Noon, 0, string.Empty), Ct));
        Assert.True(await Store().AddDeviceIfNewAsync(new PushDevice(ShopA, "c1", "known", PushDeviceKind.Browser, null, Noon), Ct));

        var known = Assert.Single(await Store().GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
        Assert.Equal(("known", PushDeviceKind.Android, "ta-IN", "Asia/Kolkata", Noon), (known.Token, known.Kind, known.Language, known.TimeZone, known.RegisteredAt));
        Assert.Empty(await Store().GetDevicesAsync(AudienceScope.Users, ["u2"], Ct));
        var added = Assert.Single(await Store().GetDevicesAsync(AudienceScope.Users, ["u3"], Ct));
        Assert.Equal(("hi", (string?)null, 0), (added.Language, added.TimeZone, added.Failures));
        Assert.False(Assert.Single(await Store().FindDevicesAsync(AudienceScope.Users, ["gone"], Ct)).IsActive);

        // A fresh registration from the device itself does bring it back.
        await Store().UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u1", "gone", PushDeviceKind.Android, null, Noon.AddHours(2)), Ct);
        Assert.True(Assert.Single(await Store().FindDevicesAsync(AudienceScope.Users, ["gone"], Ct)).IsActive);
    }

    [Fact]
    public async Task One_browser_stored_under_two_spellings_is_read_once()
    {
        const string Keys = "\"keys\":{\"p256dh\":\"BPk\",\"auth\":\"a1\"}";
        var older = "{\"endpoint\":\"https://Push.Example.com:443/send/abc\"," + Keys + "}";
        var newer = PushDeviceTokens.Normalize(older);
        Assert.NotEqual(older, newer);

        await Store().UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u1", older, PushDeviceKind.Browser, null, Noon), Ct);
        await Store().UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u1", newer, PushDeviceKind.Browser, "ta", Noon.AddHours(1)), Ct);
        await Store().UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u1", "phone", PushDeviceKind.Android, null, Noon), Ct);

        var devices = await Store().GetDevicesAsync(AudienceScope.Users, ["u1"], Ct);
        Assert.Equal(2, devices.Count);
        Assert.Equal(newer, Assert.Single(devices, x => x.Kind == PushDeviceKind.Browser).Token);
    }

    [Fact]
    public async Task Long_browser_subscriptions_are_stored()
    {
        var subscription = "{\"endpoint\":\"https://fcm.googleapis.com/fcm/send/" + new string('x', 600) + "\",\"keys\":{\"p256dh\":\"" + new string('p', 87) + "\",\"auth\":\"" + new string('a', 22) + "\"}}";
        await Store().UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u1", subscription, PushDeviceKind.Browser, null, Noon), Ct);
        Assert.Equal(subscription, Assert.Single(await Store().GetDevicesAsync(AudienceScope.Users, ["u1"], Ct)).Token);
    }

    [Fact]
    public async Task Device_health_counts_failures_and_deactivates_unregistered_tokens()
    {
        foreach (var token in new[] { "ok", "bad", "gone" })
        {
            await Store().UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u1", token, PushDeviceKind.Android, null, Noon), Ct);
        }

        await Store().RecordDeviceOutcomesAsync(AudienceScope.Users, ["ok"], ["bad"], ["gone"], Ct);
        await Store().RecordDeviceOutcomesAsync(AudienceScope.Users, [], ["bad"], [], Ct);

        var devices = (await Store().GetDevicesAsync(AudienceScope.Users, ["u1"], Ct)).ToDictionary(x => x.Token);
        Assert.Equal(["bad", "ok"], devices.Keys.Order());
        Assert.Equal((0, 2), (devices["ok"].Failures, devices["bad"].Failures));

        await Store().RecordDeviceOutcomesAsync(AudienceScope.Users, ["bad"], [], [], Ct);
        Assert.All(await Store().GetDevicesAsync(AudienceScope.Users, ["u1"], Ct), x => Assert.Equal(0, x.Failures));

        await Store().UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u1", "gone", PushDeviceKind.Android, null, Noon), Ct);
        Assert.Equal(3, (await Store().GetDevicesAsync(AudienceScope.Users, ["u1"], Ct)).Count);
    }

    [Fact]
    public async Task Preferences_are_kept_per_scope()
    {
        await Store().SetPreferenceAsync(new PushPreference(ShopA, "c1", true, "ta", "Asia/Kolkata"), Ct);
        await Store().SetPreferenceAsync(new PushPreference(ShopB, "c1", false, null), Ct);
        await Store().SetPreferenceAsync(new PushPreference(ShopA, "c1", true, "hi", null), Ct);

        Assert.Equal(new PushPreference(ShopA, "c1", true, "hi", null), Assert.Single(await Store().GetPreferencesAsync(ShopA, ["c1", "c2"], Ct)));
        Assert.False(Assert.Single(await Store().GetPreferencesAsync(ShopB, ["c1"], Ct)).OffersEnabled);
        Assert.Empty(await Store().GetPreferencesAsync(AudienceScope.Users, ["c1"], Ct));
    }

    [Fact]
    public async Task Sent_counts_are_per_audience_kind_and_tenant()
    {
        var platform = await SavedAsync(Campaign());
        var shopA = await SavedAsync(Campaign(PushSender.Tenant("shop-a")));
        var shopB = await SavedAsync(Campaign(PushSender.Tenant("shop-b")));
        var older = await SavedAsync(Campaign(PushSender.Tenant("shop-a")));
        await Store().AddResultsAsync(
        [
            new(platform.Id, "same", RecipientOutcome.Sent, null, null, Noon),
            new(shopA.Id, "same", RecipientOutcome.Sent, null, null, Noon),
            new(shopB.Id, "same", RecipientOutcome.Sent, null, null, Noon),
            new(shopA.Id, "failed", RecipientOutcome.Failed, null, "x", Noon, null, null, PushErrorCategory.ProviderRejected),
            new(older.Id, "same", RecipientOutcome.Sent, null, null, Noon.AddDays(-8)),
        ],
        Ct);

        var since = Noon.AddDays(-7);
        Assert.Equal(1, (await Store().CountSentSinceAsync(PushSenderKind.Platform, ["same"], since, null, Ct))["same"]);
        Assert.Equal(2, (await Store().CountSentSinceAsync(PushSenderKind.Tenant, ["same", "failed"], since, null, Ct))["same"]);
        Assert.Equal(1, (await Store().CountSentSinceAsync(PushSenderKind.Tenant, ["same"], since, "shop-a", Ct))["same"]);
        Assert.Empty(await Store().CountSentSinceAsync(PushSenderKind.Tenant, ["failed"], since, null, Ct));
    }

    [Fact]
    public async Task Results_round_trip_page_and_refuse_a_second_result_for_the_same_person()
    {
        var campaign = await SavedAsync(Campaign());
        CampaignRecipientResult failed = new(campaign.Id, "b", RecipientOutcome.Failed, null, "RateLimited: x", Noon, "ta", [PushDeviceKind.Android, PushDeviceKind.Browser], PushErrorCategory.RateLimited);
        await Store().AddResultsAsync(
        [
            new(campaign.Id, "c", RecipientOutcome.Skipped, SkipReason.NoLanguage, null, Noon),
            failed,
            new(campaign.Id, "a", RecipientOutcome.Sent, null, null, Noon, "en", [PushDeviceKind.Ios]),
        ],
        Ct);

        var all = await Store().GetResultsAsync(campaign.Id, Ct);
        Assert.Equal(3, all.Count);
        var read = all.Single(x => x.RecipientId == "b");
        Assert.Equal(failed with { DeviceKinds = read.DeviceKinds }, read);
        Assert.Equal(failed.DeviceKinds, read.DeviceKinds);

        var page = await Store().GetResultPageAsync(campaign.Id, null, 1, 1, Ct);
        Assert.Equal((3, "b"), (page.Total, Assert.Single(page.Items).RecipientId));
        Assert.Equal("c", Assert.Single((await Store().GetResultPageAsync(campaign.Id, RecipientOutcome.Skipped, 0, 10, Ct)).Items).RecipientId);

        await Assert.ThrowsAnyAsync<Exception>(() => Store().AddResultsAsync([new(campaign.Id, "a", RecipientOutcome.Sent, null, null, Noon)], Ct));
    }

    [Fact]
    public async Task Totals_count_outcomes_opens_and_deliveries_once_per_person()
    {
        var campaign = await SavedAsync(Campaign());
        var empty = await SavedAsync(Campaign());
        await Store().AddResultsAsync(
        [
            new(campaign.Id, "a", RecipientOutcome.Sent, null, null, Noon),
            new(campaign.Id, "b", RecipientOutcome.Sent, null, null, Noon),
            new(campaign.Id, "c", RecipientOutcome.Failed, null, "x", Noon),
            new(campaign.Id, "d", RecipientOutcome.Skipped, SkipReason.OptedOut, null, Noon),
        ],
        Ct);
        await Store().AddEventAsync(new(campaign.Id, "a", CampaignEventKind.Opened, null, Noon), Ct);
        await Store().AddEventAsync(new(campaign.Id, "a", CampaignEventKind.Opened, null, Noon), Ct);
        await Store().AddEventAsync(new(campaign.Id, "b", CampaignEventKind.Delivered, null, Noon), Ct);
        await Store().AddEventAsync(new(campaign.Id, "b", CampaignEventKind.Delivered, null, Noon), Ct);
        await Store().AddEventAsync(new(campaign.Id, "a", CampaignEventKind.Action, "plan-paid", Noon), Ct);

        var totals = await Store().GetTotalsAsync([campaign.Id, empty.Id], Ct);

        Assert.Equal(new CampaignTotals(2, 1, 1, 1, 2), totals[campaign.Id]);
        Assert.False(totals.ContainsKey(empty.Id));
        Assert.Equal(4, (await Store().GetEventsAsync(campaign.Id, Ct)).Count);
    }

    [Fact]
    public async Task Archiving_keeps_totals_and_removes_rows_of_old_campaigns_only()
    {
        var old = await SavedAsync(Campaign(status: CampaignStatus.Sent) with { SentAt = Noon.AddDays(-100) });
        var recent = await SavedAsync(Campaign(status: CampaignStatus.Sent) with { SentAt = Noon.AddDays(-10) });
        foreach (var campaign in new[] { old, recent })
        {
            await Store().AddResultsAsync([new(campaign.Id, "a", RecipientOutcome.Sent, null, null, campaign.SentAt!.Value)], Ct);
            await Store().AddEventAsync(new(campaign.Id, "a", CampaignEventKind.Opened, null, campaign.SentAt!.Value), Ct);
        }

        Assert.Equal(1, await Store().ArchiveResultsAsync(Noon.AddDays(-90), Ct));
        Assert.Equal(0, await Store().ArchiveResultsAsync(Noon.AddDays(-90), Ct));

        Assert.Empty(await Store().GetResultsAsync(old.Id, Ct));
        Assert.Empty(await Store().GetEventsAsync(old.Id, Ct));
        Assert.Single(await Store().GetResultsAsync(recent.Id, Ct));
        Assert.Equal(new CampaignTotals(1, 0, 0, 1, 1), (await Store().GetCampaignAsync(old.Id, Ct))!.ArchivedTotals);
        Assert.Equal(new CampaignTotals(1, 0, 0, 1, 1), (await Store().GetTotalsAsync([old.Id], Ct))[old.Id]);
    }

    [Fact]
    public async Task Only_campaigns_without_results_can_be_deleted()
    {
        var empty = await SavedAsync(Campaign());
        var withResults = await SavedAsync(Campaign(status: CampaignStatus.Cancelled));
        await Store().AddResultsAsync([new(withResults.Id, "a", RecipientOutcome.Sent, null, null, Noon)], Ct);

        Assert.True(await Store().DeleteCampaignAsync(empty.Id, Ct));
        Assert.Null(await Store().GetCampaignAsync(empty.Id, Ct));
        Assert.False(await Store().DeleteCampaignAsync(withResults.Id, Ct));
        Assert.NotNull(await Store().GetCampaignAsync(withResults.Id, Ct));
    }
}

public sealed class InMemoryStoreContractTests : StoreContractTests
{
    private readonly InMemoryPushCampaignStore _store = new();

    protected override IPushCampaignStore Store() => _store;
}

public sealed class SqliteStoreContractTests : StoreContractTests
{
    private readonly SqliteDatabase _database = new();
    private readonly List<ShopDb> _contexts = [];

    protected override IPushCampaignStore Store()
    {
        var context = _database.NewContext();
        _contexts.Add(context);
        return SqliteDatabase.NewStore(context);
    }

    public override void Dispose()
    {
        foreach (var context in _contexts)
        {
            context.Dispose();
        }

        _database.Dispose();
        base.Dispose();
    }
}
