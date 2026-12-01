using static Hexta.PushCampaigns.Campaigns.Tests.Harness;

namespace Hexta.PushCampaigns.Campaigns.Tests;

public sealed class AudienceTests
{
    private static AudienceCondition States(params string[] codes) => new("state", codes);

    [Fact]
    public async Task Tenant_reaches_only_its_own_customers_whatever_the_source_returns()
    {
        var harness = new Harness();
        await harness.AddAsync("c1", ShopA, offers: true);
        await harness.AddAsync("c2", ShopA, offers: true);
        await harness.AddAsync("c3", ShopB, offers: true);
        await harness.AddAsync("u1");

        var estimate = await harness.Service.EstimateAsync(TenantA, [], Ct);
        Assert.Equal(new AudienceEstimate(2, 2), estimate);

        await harness.ScheduleNowAsync(TenantA);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        Assert.Equal(["c1-Browser-0", "c2-Browser-0"], harness.Push.Tokens.Order());
    }

    [Fact]
    public async Task Tenant_never_uses_a_device_registered_under_another_tenant()
    {
        var harness = new Harness();
        await harness.AddAsync("c1", ShopA, offers: true, devices: []);

        // Same person id, registered with shop B: not shop A's device.
        await harness.Registry.RegisterDeviceAsync(AudienceScope.CustomersOf(ShopB), "c1", "b-token", PushDeviceKind.Browser, null, Ct);

        Assert.Equal(new AudienceEstimate(0, 0), await harness.Service.EstimateAsync(TenantA, [], Ct));
    }

    [Fact]
    public async Task Opt_out_always_wins()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", offers: false, facts: Facts(("state", "33")));
        await harness.AddAsync("u2", offers: null, facts: Facts(("state", "33")));
        await harness.AddAsync("u3", offers: true, facts: Facts(("state", "33")));

        var campaign = await harness.ScheduleNowAsync(Platform, [States("33")]);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        var results = await harness.Store.GetResultsAsync(campaign.Id, Ct);
        Assert.Equal(SkipReason.OptedOut, results.Single(x => x.RecipientId == "u1").SkipReason);
        Assert.Equal(RecipientOutcome.Sent, results.Single(x => x.RecipientId == "u2").Outcome);
        Assert.Equal(RecipientOutcome.Sent, results.Single(x => x.RecipientId == "u3").Outcome);
    }

    [Fact]
    public async Task Opt_out_wins_over_a_test_of_caps_and_devices()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", offers: false, devices: []);
        await harness.SeedSentAsync(Platform, Noon.AddDays(-1), "u1", "u1");

        var campaign = await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(SkipReason.OptedOut, Assert.Single(await harness.Store.GetResultsAsync(campaign.Id, Ct)).SkipReason);
    }

    [Fact]
    public async Task Tenant_needs_a_yes_platform_does_not()
    {
        var harness = new Harness();
        await harness.AddAsync("c1", ShopA, offers: null);
        await harness.AddAsync("c2", ShopA, offers: true);

        var campaign = await harness.ScheduleNowAsync(TenantA);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        var results = await harness.Store.GetResultsAsync(campaign.Id, Ct);
        Assert.Equal(SkipReason.NotOptedIn, results.Single(x => x.RecipientId == "c1").SkipReason);
        Assert.Equal(RecipientOutcome.Sent, results.Single(x => x.RecipientId == "c2").Outcome);
    }

    [Fact]
    public async Task Opt_in_rule_follows_configuration()
    {
        var harness = new Harness(x => x.Senders.Tenant.RequireOptIn = false);
        await harness.AddAsync("c1", ShopA, offers: null);
        Assert.Equal(1, (await harness.Service.EstimateAsync(TenantA, [], Ct)).People);
    }

    [Fact]
    public async Task Fact_conditions_all_must_match()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", facts: Facts(("state", "33"), ("plan", "gold")));
        await harness.AddAsync("u2", facts: Facts(("state", "33"), ("plan", "free")));
        await harness.AddAsync("u3", facts: Facts(("state", "29"), ("plan", "gold")));
        await harness.AddAsync("u4", facts: Facts(("plan", "gold")));

        var estimate = await harness.Service.EstimateAsync(Platform, [States("33", "32"), new("plan", ["GOLD"])], Ct);
        Assert.Equal(1, estimate.People);
    }

    [Fact]
    public async Task Days_ago_within_and_not_within()
    {
        var harness = new Harness();
        await harness.AddAsync("recent", facts: Facts(("lastSale", Noon.AddDays(-3).ToString("O"))));
        await harness.AddAsync("old", facts: Facts(("lastSale", "2026-10-01")));
        await harness.AddAsync("never", facts: Facts());

        var within = await harness.Service.EstimateAsync(Platform, [new("lastSale", [], DaysComparison.WithinLast, 30)], Ct);
        var notWithin = await harness.Service.EstimateAsync(Platform, [new("lastSale", [], DaysComparison.NotWithinLast, 30)], Ct);

        Assert.Equal(1, within.People);
        Assert.Equal(2, notWithin.People);
    }

    [Fact]
    public async Task Device_condition_narrows_the_devices()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", devices: [PushDeviceKind.Android, PushDeviceKind.Ios, PushDeviceKind.Browser]);
        await harness.AddAsync("u2", devices: [PushDeviceKind.Browser]);

        Assert.Equal(new AudienceEstimate(2, 4), await harness.Service.EstimateAsync(Platform, [], Ct));
        Assert.Equal(new AudienceEstimate(1, 2), await harness.Service.EstimateAsync(Platform, [new("device", ["android", "Ios"])], Ct));
    }

    [Fact]
    public async Task Tenant_reaches_only_configured_device_kinds()
    {
        var harness = new Harness();
        await harness.AddAsync("c1", ShopA, offers: true, devices: [PushDeviceKind.Android]);

        var campaign = await harness.ScheduleNowAsync(TenantA);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(SkipReason.NoDevice, Assert.Single(await harness.Store.GetResultsAsync(campaign.Id, Ct)).SkipReason);
        Assert.Empty(harness.Push.Sent);
    }

    [Fact]
    public async Task Language_condition_uses_the_language_each_device_gets()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", preferredLanguage: "ta");
        await harness.AddAsync("u2", deviceLanguage: "ta-IN");
        await harness.AddAsync("u3", deviceLanguage: "hi");
        await harness.AddAsync("u4");

        Assert.Equal(2, (await harness.Service.EstimateAsync(Platform, [new("language", ["ta"])], Ct)).People);
        Assert.Equal(1, (await harness.Service.EstimateAsync(Platform, [new("language", ["en"])], Ct)).People);
    }

    [Fact]
    public async Task Duplicate_recipients_from_the_source_count_once()
    {
        var harness = new Harness();
        var person = await harness.AddAsync("u1");
        harness.Source.Recipients.Add(person);
        Assert.Equal(new AudienceEstimate(1, 1), await harness.Service.EstimateAsync(Platform, [], Ct));
    }

    [Fact]
    public async Task Estimate_equals_the_set_a_send_reaches()
    {
        var harness = new Harness();
        for (var index = 0; index < 1_200; index++)
        {
            var state = index % 3 == 0 ? "33" : "29";
            bool? offers = index % 7 == 0 ? false : null;
            PushDeviceKind[] devices = index % 11 == 0 ? [] : index % 2 == 0 ? [PushDeviceKind.Android, PushDeviceKind.Browser] : [PushDeviceKind.Ios];
            await harness.AddAsync($"u{index}", facts: Facts(("state", state)), offers: offers, devices: devices);
        }

        await harness.SeedSentAsync(Platform, Noon.AddDays(-2), [.. Enumerable.Range(0, 1_200).Where(x => x % 13 == 0).SelectMany(x => new[] { $"u{x}", $"u{x}" })]);

        AudienceCondition[] audience = [States("33")];
        var estimate = await harness.Service.EstimateAsync(Platform, audience, Ct);
        var campaign = await harness.ScheduleNowAsync(Platform, audience);
        var report = await harness.Dispatcher.DispatchDueAsync(Ct);

        var results = await harness.Store.GetResultsAsync(campaign.Id, Ct);
        Assert.True(estimate.People > 0);
        Assert.Equal(estimate.People, results.Count(x => x.Outcome == RecipientOutcome.Sent));
        Assert.Equal(estimate.People, Assert.Single(report.Sent).Summary.Sent);
        Assert.Equal(estimate.Devices, harness.Push.Tokens.Count());
        Assert.Equal(400, results.Count);
    }

    [Theory]
    [InlineData("city", "is not a configured audience choice")]
    [InlineData("plan", "is not available to Tenant campaigns")]
    public async Task Conditions_must_fit_the_configuration_for_the_sender(string key, string problem)
    {
        var harness = new Harness();
        var error = await Assert.ThrowsAsync<CampaignValidationException>(() =>
            harness.Service.EstimateAsync(TenantA, [new(key, ["x"])], Ct));
        Assert.Contains(error.Problems, x => x.Contains(problem, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Condition_values_are_checked()
    {
        var harness = new Harness();
        var error = await Assert.ThrowsAsync<CampaignValidationException>(() => harness.Service.EstimateAsync(
            Platform,
            [
                States("33", "99"),
                new("plan", ["free", "gold"]),
                new("lastSale", [], DaysComparison.WithinLast, 0),
                new("language", ["fr"]),
                new("device", ["Watch"]),
            ],
            Ct));

        Assert.Contains(error.Problems, x => x.Contains("\"99\" is not one of the values of \"States\"", StringComparison.Ordinal));
        Assert.Contains(error.Problems, x => x.Contains("takes exactly one value", StringComparison.Ordinal));
        Assert.Contains(error.Problems, x => x.Contains("number of days", StringComparison.Ordinal));
        Assert.Contains(error.Problems, x => x.Contains("\"fr\" is not one of the configured languages", StringComparison.Ordinal));
        Assert.Contains(error.Problems, x => x.Contains("\"Watch\" is not a device kind", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Tenant_cannot_target_devices_it_does_not_reach()
    {
        var harness = new Harness();
        var error = await Assert.ThrowsAsync<CampaignValidationException>(() =>
            harness.Service.EstimateAsync(TenantA, [new("device", ["Android"])], Ct));
        Assert.Contains("don't reach Android", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Turned_off_sender_cannot_estimate()
    {
        var harness = new Harness(x => x.Senders.Tenant.Enabled = false);
        var error = await Assert.ThrowsAsync<CampaignValidationException>(() => harness.Service.EstimateAsync(TenantA, [], Ct));
        Assert.Equal(CampaignProblemKind.Forbidden, error.Kind);
    }

    [Fact]
    public async Task Not_in_matches_other_values_and_people_without_one()
    {
        var harness = new Harness();
        await harness.AddAsync("tn", facts: Facts(("state", "33")));
        await harness.AddAsync("ka", facts: Facts(("state", "29")));
        await harness.AddAsync("none");

        var estimate = await harness.Service.EstimateAsync(Platform, [new("state", ["33"], Exclude: true)], Ct);

        Assert.Equal(2, estimate.People);
    }

    [Fact]
    public async Task Not_in_is_only_for_lists()
    {
        var harness = new Harness();
        var error = await Assert.ThrowsAsync<CampaignValidationException>(() =>
            harness.Service.EstimateAsync(Platform, [new("plan", ["gold"], Exclude: true)], Ct));
        Assert.Contains("\"not in\"", Assert.Single(error.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Adapter_gets_the_conditions_and_device_kinds_as_a_hint()
    {
        var harness = new Harness();
        AudienceCondition condition = new("state", ["33"]);

        await harness.Service.EstimateAsync(Platform, [condition], [PushDeviceKind.Ios, PushDeviceKind.Android], Ct);

        Assert.Equal([condition], harness.Source.LastHint!.Conditions);
        Assert.Equal([PushDeviceKind.Android, PushDeviceKind.Ios], harness.Source.LastHint.Devices);
    }

    [Fact]
    public async Task Campaign_device_list_narrows_the_devices_sent_to()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", devices: [PushDeviceKind.Android, PushDeviceKind.Browser]);
        await harness.AddAsync("u2", devices: [PushDeviceKind.Browser]);

        var estimate = await harness.Service.EstimateAsync(Platform, [], [PushDeviceKind.Android], Ct);

        Assert.Equal(new AudienceEstimate(1, 1), estimate);
        var draft = await harness.Service.CreateDraftAsync(Platform, new CampaignDraft("x", Text(), [], [PushDeviceKind.Android]), Ct);
        await harness.Service.ScheduleAsync(Platform, draft.Id, null, Ct);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        Assert.Equal(["u1-Android-0"], harness.Push.Tokens);
    }

    [Fact]
    public async Task Estimate_counts_people_left_out_by_opt_out()
    {
        var harness = new Harness();
        await harness.AddAsync("c1", ShopA, offers: true);
        await harness.AddAsync("c2", ShopA, offers: false);
        await harness.AddAsync("c3", ShopA);

        Assert.Equal(new AudienceEstimate(1, 1, 2, 0), await harness.Service.EstimateAsync(TenantA, [], Ct));
    }
}
