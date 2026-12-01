using static Hexta.PushCampaigns.Campaigns.Tests.Harness;

namespace Hexta.PushCampaigns.Campaigns.Tests;

public sealed class CapTests
{
    private static async Task<CampaignRecipientResult> SendOneAsync(Harness harness, PushSender sender, string recipientId)
    {
        var campaign = await harness.ScheduleNowAsync(sender);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        return (await harness.Store.GetResultsAsync(campaign.Id, Ct)).Single(x => x.RecipientId == recipientId);
    }

    [Fact]
    public async Task One_below_the_cap_is_sent()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        await harness.SeedSentAsync(Platform, Noon.AddDays(-1), "u1");

        Assert.Equal(RecipientOutcome.Sent, (await SendOneAsync(harness, Platform, "u1")).Outcome);
    }

    [Fact]
    public async Task At_the_cap_is_skipped()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        await harness.SeedSentAsync(Platform, Noon.AddDays(-1), "u1");
        await harness.SeedSentAsync(Platform, Noon.AddDays(-2), "u1");

        Assert.Equal(SkipReason.WeeklyCap, (await SendOneAsync(harness, Platform, "u1")).SkipReason);
    }

    [Fact]
    public async Task Sends_older_than_seven_days_do_not_count()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        await harness.SeedSentAsync(Platform, Noon.AddDays(-7).AddSeconds(-1), "u1");
        await harness.SeedSentAsync(Platform, Noon.AddDays(-8), "u1");

        Assert.Equal(RecipientOutcome.Sent, (await SendOneAsync(harness, Platform, "u1")).Outcome);
    }

    [Fact]
    public async Task Exactly_seven_days_ago_still_counts()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        await harness.SeedSentAsync(Platform, Noon.AddDays(-7), "u1");
        await harness.SeedSentAsync(Platform, Noon.AddDays(-1), "u1");

        Assert.Equal(SkipReason.WeeklyCap, (await SendOneAsync(harness, Platform, "u1")).SkipReason);
    }

    [Fact]
    public async Task Cap_counts_across_tenants_for_tenant_customers()
    {
        var harness = new Harness();
        await harness.AddAsync("c1", ShopA, offers: true);
        await harness.SeedSentAsync(PushSender.Tenant(ShopB), Noon.AddDays(-1), "c1");
        await harness.SeedSentAsync(TenantA, Noon.AddDays(-2), "c1");

        Assert.Equal(SkipReason.WeeklyCap, (await SendOneAsync(harness, TenantA, "c1")).SkipReason);
    }

    [Fact]
    public async Task Platform_sends_never_count_for_tenant_customers_with_the_same_id()
    {
        var harness = new Harness();
        await harness.AddAsync("same", ShopA, offers: true);
        await harness.SeedSentAsync(Platform, Noon.AddDays(-1), "same");
        await harness.SeedSentAsync(Platform, Noon.AddDays(-2), "same");

        Assert.Equal(RecipientOutcome.Sent, (await SendOneAsync(harness, TenantA, "same")).Outcome);
    }

    [Fact]
    public async Task Tenant_sends_never_count_for_platform_users_with_the_same_id()
    {
        var harness = new Harness();
        await harness.AddAsync("same");
        await harness.SeedSentAsync(TenantA, Noon.AddDays(-1), "same");
        await harness.SeedSentAsync(PushSender.Tenant(ShopB), Noon.AddDays(-2), "same");

        Assert.Equal(RecipientOutcome.Sent, (await SendOneAsync(harness, Platform, "same")).Outcome);
        Assert.Equal(1, (await harness.Store.CountSentSinceAsync(PushSenderKind.Platform, ["same"], Noon.AddDays(-7), null, Ct))["same"]);
        Assert.Equal(2, (await harness.Store.CountSentSinceAsync(PushSenderKind.Tenant, ["same"], Noon.AddDays(-7), null, Ct))["same"]);
    }

    [Fact]
    public async Task Skipped_and_failed_sends_do_not_count()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        await harness.Store.AddResultsAsync(
        [
            new(Guid.NewGuid(), "u1", RecipientOutcome.Failed, null, "x", Noon.AddHours(-1)),
            new(Guid.NewGuid(), "u1", RecipientOutcome.Skipped, SkipReason.NoDevice, null, Noon.AddHours(-1)),
            new(Guid.NewGuid(), "u1", RecipientOutcome.Skipped, SkipReason.WeeklyCap, null, Noon.AddHours(-1)),
        ],
        Ct);

        Assert.Equal(RecipientOutcome.Sent, (await SendOneAsync(harness, Platform, "u1")).Outcome);
    }

    [Fact]
    public async Task Tenant_cap_counts_only_that_tenant()
    {
        var harness = new Harness(x =>
        {
            x.WeeklyCap = 10;
            x.Senders.Tenant.WeeklyCapPerTenant = 2;
        });
        await harness.AddAsync("c1", ShopA, offers: true);
        await harness.AddAsync("c2", ShopA, offers: true);
        await harness.SeedSentAsync(TenantA, Noon.AddDays(-1), "c1", "c1");
        await harness.SeedSentAsync(PushSender.Tenant(ShopB), Noon.AddDays(-1), "c2", "c2", "c2");

        var campaign = await harness.ScheduleNowAsync(TenantA);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        var results = await harness.Store.GetResultsAsync(campaign.Id, Ct);

        Assert.Equal(SkipReason.TenantCap, results.Single(x => x.RecipientId == "c1").SkipReason);
        Assert.Equal(RecipientOutcome.Sent, results.Single(x => x.RecipientId == "c2").Outcome);
    }

    [Fact]
    public async Task Without_a_tenant_cap_only_the_weekly_cap_applies()
    {
        var harness = new Harness(x =>
        {
            x.WeeklyCap = 10;
            x.Senders.Tenant.WeeklyCapPerTenant = null;
        });
        await harness.AddAsync("c1", ShopA, offers: true);
        await harness.SeedSentAsync(TenantA, Noon.AddDays(-1), "c1", "c1", "c1", "c1");

        Assert.Equal(RecipientOutcome.Sent, (await SendOneAsync(harness, TenantA, "c1")).Outcome);
    }

    [Fact]
    public async Task Campaigns_in_one_run_see_each_other()
    {
        var harness = new Harness(x => x.WeeklyCap = 1);
        await harness.AddAsync("u1");
        var first = await harness.ScheduleNowAsync(Platform);
        var second = await harness.ScheduleNowAsync(Platform);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(RecipientOutcome.Sent, Assert.Single(await harness.Store.GetResultsAsync(first.Id, Ct)).Outcome);
        Assert.Equal(SkipReason.WeeklyCap, Assert.Single(await harness.Store.GetResultsAsync(second.Id, Ct)).SkipReason);
        Assert.Single(harness.Push.Sent);
    }

    [Fact]
    public async Task Estimate_leaves_out_people_at_the_cap()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        await harness.AddAsync("u2");
        await harness.SeedSentAsync(Platform, Noon.AddDays(-1), "u1", "u1");

        Assert.Equal(new AudienceEstimate(1, 1, 0, 1), await harness.Service.EstimateAsync(Platform, [], Ct));
    }
}
