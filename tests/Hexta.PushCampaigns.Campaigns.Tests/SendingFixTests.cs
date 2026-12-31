using Hexta.PushCampaigns.Campaigns.Internal;
using static Hexta.PushCampaigns.Campaigns.Tests.Harness;

namespace Hexta.PushCampaigns.Campaigns.Tests;

/// <summary>
/// Picture stores that fail, browser links, personalised text within the limits and test sends to a tenant's
/// customers.
/// </summary>
public sealed class SendingFixTests
{
    private static async Task RunForAsync(Harness harness, TimeSpan time)
    {
        for (var end = harness.Time.Now + time; harness.Time.Now < end;)
        {
            harness.Time.Advance(TimeSpan.FromMinutes(1));
            await harness.Dispatcher.DispatchDueAsync(Ct);
        }
    }

    private static IReadOnlyList<CampaignContent> WithPicture() =>
        [new CampaignContent("en", "Diwali offer", "20% off all plans this week", ImageKey: "offers/diwali.jpg")];

    [Fact]
    public async Task Failing_picture_store_holds_the_campaign_then_fails_it_with_the_reason()
    {
        var images = new FailingImageStore();
        var harness = new Harness(images: images);
        await harness.AddAsync("u1");
        await harness.AddAsync("u2");
        var campaign = await harness.ScheduleNowAsync(Platform, contents: WithPicture());

        var first = await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(Noon.AddMinutes(5), Assert.Single(first.Deferred).NotBefore);
        Assert.Empty(await harness.Store.GetResultsAsync(campaign.Id, Ct));
        Assert.Equal(CampaignStatus.Scheduled, (await harness.Store.GetCampaignAsync(campaign.Id, Ct))!.Status);

        await RunForAsync(harness, TimeSpan.FromHours(3));

        var results = await harness.Store.GetResultsAsync(campaign.Id, Ct);
        Assert.Equal(2, results.Count);
        Assert.All(results, x =>
        {
            Assert.Equal(RecipientOutcome.Failed, x.Outcome);
            Assert.Contains("picture could not be prepared", x.Error, StringComparison.Ordinal);
        });
        Assert.Equal(CampaignStatus.Sent, (await harness.Store.GetCampaignAsync(campaign.Id, Ct))!.Status);
        Assert.Empty(harness.Push.Sent);

        // Tried within the hour only, then never again.
        var asked = images.Asked;
        Assert.InRange(asked, 2, 14);
        await RunForAsync(harness, TimeSpan.FromHours(1));
        Assert.Equal(asked, images.Asked);
    }

    [Fact]
    public async Task Picture_store_that_recovers_sends_the_campaign()
    {
        var images = new FailingImageStore();
        var harness = new Harness(images: images);
        await harness.AddAsync("u1");
        var campaign = await harness.ScheduleNowAsync(Platform, contents: WithPicture());
        await harness.Dispatcher.DispatchDueAsync(Ct);

        images.Fail = false;
        harness.Time.Advance(TimeSpan.FromMinutes(5));
        var report = await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(1, Assert.Single(report.Sent).Summary.Sent);
        Assert.Equal("https://cdn.example.com/offers/diwali.jpg", Assert.Single(harness.Push.Sent).Data[CampaignDataKeys.Image]);
        Assert.Equal(RecipientOutcome.Sent, Assert.Single(await harness.Store.GetResultsAsync(campaign.Id, Ct)).Outcome);
    }

    [Fact]
    public async Task Failing_picture_store_without_retries_fails_at_once()
    {
        var harness = new Harness(x => x.Dispatcher.RetryMinutes = 0, images: new FailingImageStore());
        await harness.AddAsync("u1");
        await harness.ScheduleNowAsync(Platform, contents: WithPicture());

        var report = await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(1, Assert.Single(report.Sent).Summary.Failed);
    }

    [Fact]
    public async Task Picture_store_is_not_asked_while_everyone_is_in_their_quiet_hours()
    {
        var images = new FailingImageStore();
        var harness = new Harness(images: images);
        await harness.AddAsync("u1");
        harness.Time.Now = new DateTimeOffset(2026, 12, 2, 23, 0, 0, TimeSpan.FromHours(5.5));
        await harness.ScheduleNowAsync(Platform, contents: WithPicture());

        Assert.Single((await harness.Dispatcher.DispatchDueAsync(Ct)).Deferred);
        Assert.Equal(0, images.Asked);
    }

    [Fact]
    public async Task Browser_push_with_a_full_page_address_sets_the_notification_link()
    {
        var harness = new Harness(x => x.LinkBaseUrl = "https://app.example.com/");
        await harness.AddAsync("u1", devices: [PushDeviceKind.Android, PushDeviceKind.Browser]);
        await harness.ScheduleNowAsync(Platform, contents: [new CampaignContent("en", "Diwali", "Offer", null, "plan")]);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        var browser = harness.Push.To("u1-Browser-1");
        Assert.Equal(new Uri("https://app.example.com/business/plan"), browser.Link);
        Assert.Equal("https://app.example.com/business/plan", browser.Data[CampaignDataKeys.Url]);
        Assert.False(browser.Data.ContainsKey(CampaignDataKeys.Link)); // the provider writes the page there
        var phone = harness.Push.To("u1-Android-0");
        Assert.Null(phone.Link);
        Assert.Equal("plan", phone.Data[CampaignDataKeys.Link]);
    }

    [Fact]
    public async Task Iphone_pushes_play_the_default_sound_and_others_name_none()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", devices: [PushDeviceKind.Android, PushDeviceKind.Ios, PushDeviceKind.Browser]);
        await harness.ScheduleNowAsync(Platform);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal("default", harness.Push.To("u1-Ios-1").Sound);
        Assert.Null(harness.Push.To("u1-Android-0").Sound);
        Assert.Null(harness.Push.To("u1-Browser-2").Sound);
    }

    [Fact]
    public async Task Text_that_fits_as_typed_but_not_with_the_fallback_is_refused()
    {
        var harness = new Harness(x =>
        {
            x.Text.TitleMax = 20;
            x.Personalisation.Add(new PersonalisationOptions { Token = "FirstName", Fact = "firstName", Fallback = "dear valued friend" });
        });

        var error = await Assert.ThrowsAsync<CampaignValidationException>(() =>
            harness.Service.CreateDraftAsync(Platform, "x", [new CampaignContent("en", "{FirstName} 30% off", "Body")], [], Ct));

        Assert.Contains("once the personalisation words are filled in", Assert.Single(error.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Long_name_that_would_pass_the_limit_gets_the_fallback()
    {
        var harness = new Harness(x =>
        {
            x.Text.TitleMax = 25;
            x.Personalisation.Add(new PersonalisationOptions { Token = "FirstName", Fact = "firstName", Fallback = "there" });
        });
        await harness.AddAsync("short", facts: Facts(("firstName", "Meena")));
        await harness.AddAsync("long", facts: Facts(("firstName", "Venkatalakshmi Narayanan")));
        await harness.ScheduleNowAsync(Platform, contents: [new CampaignContent("en", "Hi {FirstName}, 30% off", "Body")]);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal("Hi Meena, 30% off", harness.Push.To("short-Android-0").Data[CampaignDataKeys.Title]);
        Assert.Equal("Hi there, 30% off", harness.Push.To("long-Android-0").Data[CampaignDataKeys.Title]);
    }

    [Fact]
    public void Text_still_too_long_with_the_fallback_is_cut()
    {
        var options = TestOptions();
        options.Personalisation.Add(new PersonalisationOptions { Token = "FirstName", Fact = "firstName", Fallback = "dear valued friend" });
        var personaliser = new Personaliser(options);

        var text = personaliser.RenderWithin("Hi {FirstName}, 30% off", null, "en", 12);

        Assert.Equal("Hi dear val…", text);
        Assert.Equal("Hi dear valued friend", personaliser.RenderWithin("Hi {FirstName}", null, "en", 0));
    }

    [Fact]
    public async Task Test_send_to_me_reaches_a_customer_device_when_the_editor_has_no_user_device()
    {
        var harness = new Harness();
        await harness.Registry.RegisterDeviceAsync(AudienceScope.CustomersOf(ShopA), "owner-a", "owner-as-customer", PushDeviceKind.Browser, "en", Ct);
        var draft = await harness.Service.CreateDraftAsync(TenantA, "Pongal", Text(), [], Ct);

        var result = await harness.Service.TestSendAsync(TenantA, draft.Id, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(["owner-as-customer"], FakePushService.Tokens0(Assert.Single(harness.Push.Sent)));
    }

    [Fact]
    public async Task Test_send_to_me_prefers_the_editors_own_user_devices()
    {
        var harness = new Harness();
        await harness.Registry.RegisterDeviceAsync(AudienceScope.Users, "owner-a", "owner-phone", PushDeviceKind.Android, "en", Ct);
        await harness.Registry.RegisterDeviceAsync(AudienceScope.CustomersOf(ShopA), "owner-a", "owner-as-customer", PushDeviceKind.Browser, "en", Ct);
        var draft = await harness.Service.CreateDraftAsync(TenantA, "Pongal", Text(), [], Ct);

        await harness.Service.TestSendAsync(TenantA, draft.Id, Ct);

        Assert.Equal(["owner-phone"], FakePushService.Tokens0(Assert.Single(harness.Push.Sent)));
    }

    private sealed class FailingImageStore : IPushImageStore
    {
        public bool Fail { get; set; } = true;

        public int Asked { get; private set; }

        public Task<string> SaveAsync(PushImageUpload upload, CancellationToken cancellationToken) =>
            Task.FromResult("offers/" + Guid.NewGuid().ToString("N") + upload.Extension);

        public Task<Uri> GetUrlAsync(string key, CancellationToken cancellationToken)
        {
            Asked++;
            return Fail
                ? throw new PushImageStoreException(PushImageStoreErrorReason.Unavailable, "The store is down.")
                : Task.FromResult(new Uri("https://cdn.example.com/" + key));
        }
    }
}
