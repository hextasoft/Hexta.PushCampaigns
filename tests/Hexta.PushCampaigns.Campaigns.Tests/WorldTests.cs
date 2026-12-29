using Hexta.PushCampaigns.Campaigns.Internal;
using static Hexta.PushCampaigns.Campaigns.Tests.Harness;

namespace Hexta.PushCampaigns.Campaigns.Tests;

/// <summary>Languages and time zones from anywhere, pictures, personalisation, delivery reports and device health.</summary>
public sealed class WorldTests
{
    private static readonly TimeSpan India = TimeSpan.FromHours(5.5);

    private static void World(CampaignOptions options)
    {
        options.Languages.Add(new LanguageOptions { Code = "ar", Name = "العربية" });
        options.Languages.Add(new LanguageOptions { Code = "zh-Hans", Name = "简体中文" });
        options.Languages.Add(new LanguageOptions { Code = "pt", Name = "Português" });
        options.Languages.Add(new LanguageOptions { Code = "pt-BR", Name = "Português (Brasil)" });
        options.Languages.Add(new LanguageOptions { Code = "es-419", Name = "Español (Latinoamérica)" });
    }

    [Theory]
    [InlineData("pt-BR", "pt-BR")]
    [InlineData("PT-br", "pt-BR")]
    [InlineData("pt-PT", "pt")]
    [InlineData("zh-Hans-CN", "zh-Hans")]
    [InlineData("zh-Hant-TW", null)]
    [InlineData("es-419", "es-419")]
    [InlineData("es-MX", null)]
    [InlineData("ar_AE", "ar")]
    public void Languages_match_exact_tag_then_shorter_forms(string tag, string? expected)
    {
        var options = TestOptions();
        World(options);
        Assert.Equal(expected, new LanguageChooser(options).Match(tag));
    }

    [Theory]
    [InlineData("en", TextDirection.Ltr)]
    [InlineData("ar", TextDirection.Rtl)]
    [InlineData("ur-PK", TextDirection.Rtl)]
    [InlineData("he", TextDirection.Rtl)]
    [InlineData("ku-Arab", TextDirection.Rtl)]
    [InlineData("ku-Latn", TextDirection.Ltr)]
    [InlineData("ta", TextDirection.Ltr)]
    public void Direction_is_worked_out_from_the_tag(string code, TextDirection direction) =>
        Assert.Equal(direction, new LanguageOptions { Code = code, Name = "x" }.GetDirection());

    [Fact]
    public void Configured_direction_wins() =>
        Assert.Equal(TextDirection.Ltr, new LanguageOptions { Code = "ar", Name = "x", Direction = TextDirection.Ltr }.GetDirection());

    [Theory]
    [InlineData("english")]
    [InlineData("e")]
    [InlineData("en-")]
    [InlineData("en_US")]
    public void Language_codes_must_be_bcp47_tags(string code)
    {
        var options = TestOptions();
        options.Languages.Add(new LanguageOptions { Code = code, Name = "x" });
        Assert.Contains(new CampaignOptionsValidator().Validate(null, options).Failures!, x => x.Contains("BCP 47", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Text_limits_count_characters_as_people_see_them()
    {
        var harness = new Harness(x => x.Text.TitleMax = 10);

        // "தமிழ்" is 5 UTF-16 chars but 3 text elements; ten of them is 30 elements, an emoji with skin tone one.
        var fits = string.Concat(Enumerable.Repeat("கு", 10));
        Assert.Equal(20, fits.Length);
        await harness.Service.CreateDraftAsync(Platform, "x", [new CampaignContent("en", fits, "Body text")], [], Ct);
        await harness.Service.CreateDraftAsync(Platform, "x", [new CampaignContent("en", string.Concat(Enumerable.Repeat("👍🏽", 10)), "Body text")], [], Ct);

        var error = await Assert.ThrowsAsync<CampaignValidationException>(() =>
            harness.Service.CreateDraftAsync(Platform, "x", [new CampaignContent("en", fits + "கு", "Body text")], [], Ct));
        Assert.Contains("longer than 10", Assert.Single(error.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Quiet_hours_follow_each_recipients_time_zone()
    {
        var harness = new Harness();
        await harness.AddAsync("india");
        await harness.AddAsync("dubai", timeZone: "Asia/Dubai");
        await harness.AddAsync("london", devices: [], timeZone: null);
        await harness.Registry.RegisterDeviceAsync(AudienceScope.Users, "london", "london-phone", PushDeviceKind.Android, "en-GB", "Europe/London", Ct);
        await harness.AddAsync("newyork");
        await harness.Registry.SetPreferenceAsync(new PushPreference(AudienceScope.Users, "newyork", true, null, "America/New_York"), Ct);

        // 07:00 in India = 05:30 Dubai, 01:30 London, 20:30 New York: only New York is outside 21:00-09:00.
        harness.Time.Now = new DateTimeOffset(2026, 12, 3, 7, 0, 0, India);
        var campaign = await harness.ScheduleNowAsync(Platform);
        var first = await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(["newyork-Android-0"], harness.Push.Tokens);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 9, 0, 0, India), Assert.Single(first.Deferred).NotBefore);
        var stored = await harness.Store.GetCampaignAsync(campaign.Id, Ct);
        Assert.Equal((CampaignStatus.Scheduled, 4), (stored!.Status, stored.Targeted));

        // 09:00 India: India goes; Dubai (07:30) and London (03:30) still wait, Dubai's window ends first.
        harness.Time.Now = new DateTimeOffset(2026, 12, 3, 9, 0, 0, India);
        var second = await harness.Dispatcher.DispatchDueAsync(Ct);
        Assert.Contains("india-Android-0", harness.Push.Tokens);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.FromHours(4)), Assert.Single(second.Deferred).NotBefore);

        harness.Time.Now = new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.FromHours(4));
        await harness.Dispatcher.DispatchDueAsync(Ct);
        harness.Time.Now = new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);
        var last = await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(4, Assert.Single(last.Sent).Summary.Sent);
        Assert.Equal(4, harness.Push.Sent.Count);
        Assert.Equal(CampaignStatus.Sent, (await harness.Store.GetCampaignAsync(campaign.Id, Ct))!.Status);
    }

    [Fact]
    public async Task Unknown_time_zones_fall_back_to_the_default()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", timeZone: "Mars/Olympus");
        harness.Time.Now = new DateTimeOffset(2026, 12, 2, 22, 0, 0, India);
        await harness.ScheduleNowAsync(Platform);

        var report = await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Single(report.Deferred);
        await Assert.ThrowsAsync<CampaignValidationException>(() =>
            harness.Registry.SetPreferenceAsync(new PushPreference(AudienceScope.Users, "u1", true, null, "Mars/Olympus"), Ct));
    }

    [Fact]
    public async Task First_name_is_filled_per_recipient_with_a_fallback_per_language()
    {
        var harness = new Harness(x => x.Personalisation.Add(new PersonalisationOptions
        {
            Token = "FirstName",
            Fact = "firstName",
            Fallback = "there",
            Fallbacks = { ["ta"] = "நண்பரே" },
        }));
        await harness.AddAsync("meena", facts: Facts(("firstName", " Meena ")));
        await harness.AddAsync("nobody");
        await harness.AddAsync("tamil", preferredLanguage: "ta");
        await harness.ScheduleNowAsync(Platform, contents:
        [
            new CampaignContent("en", "Hi {FirstName}", "{FirstName}, gold is 30% off"),
            new CampaignContent("ta", "வணக்கம் {firstname}", "தங்கம் 30% தள்ளுபடி"),
        ]);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal("Hi Meena", harness.Push.To("meena-Android-0").Data[CampaignDataKeys.Title]);
        Assert.Equal("Meena, gold is 30% off", harness.Push.To("meena-Android-0").Data[CampaignDataKeys.Body]);
        Assert.Equal("Hi there", harness.Push.To("nobody-Android-0").Data[CampaignDataKeys.Title]);
        Assert.Equal("வணக்கம் நண்பரே", harness.Push.To("tamil-Android-0").Data[CampaignDataKeys.Title]);
    }

    [Fact]
    public async Task Unknown_personalisation_words_are_refused()
    {
        var harness = new Harness();
        var error = await Assert.ThrowsAsync<CampaignValidationException>(() =>
            harness.Service.CreateDraftAsync(Platform, "x", [new CampaignContent("en", "Hi {Name}", "Body {FirstName}")], [], Ct));
        Assert.Contains("{Name}", Assert.Single(error.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public void Renderer_leaves_unknown_words_as_typed() =>
        Assert.Equal("Hi there {Shop}", new Personaliser(TestOptions()).Render("Hi {FirstName} {Shop}", null, "en"));

    [Fact]
    public async Task Picture_keys_are_resolved_when_sending_with_dark_and_default_language_fallbacks()
    {
        var images = new FakeImageStore();
        var harness = new Harness(images: images);
        await harness.AddAsync("english");
        await harness.AddAsync("tamil", preferredLanguage: "ta");
        await harness.AddAsync("hindi", preferredLanguage: "hi");
        await harness.ScheduleNowAsync(Platform, contents:
        [
            new CampaignContent("en", "Title", "Body", ImageKey: "light-en", DarkImageKey: "dark-en"),
            new CampaignContent("ta", "Title", "Body", ImageKey: "light-ta"),
            new CampaignContent("hi", "Title", "Body"),
        ]);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        var english = harness.Push.To("english-Android-0").Data;
        Assert.Equal(("https://cdn.example.com/light-en", "https://cdn.example.com/dark-en"), (english[CampaignDataKeys.Image], english[CampaignDataKeys.ImageDark]));
        var tamil = harness.Push.To("tamil-Android-0").Data;
        Assert.Equal("https://cdn.example.com/light-ta", tamil[CampaignDataKeys.Image]);
        Assert.False(tamil.ContainsKey(CampaignDataKeys.ImageDark)); // apps show the light one, and the push stays small
        var hindi = harness.Push.To("hindi-Android-0").Data;
        Assert.Equal("https://cdn.example.com/light-en", hindi[CampaignDataKeys.Image]);
        Assert.Equal(3, images.Asked);
    }

    [Theory]
    [InlineData("https://pub-0123456789abcdef.r2.dev/offers/diwali.png")]
    [InlineData("https://minio.example.com:9000/push/diwali.png?X-Amz-Credential=key%2F20261229%2Fus-east-1%2Fs3%2Faws4_request&X-Amz-Signature=ab12")]
    [InlineData("https://example.blob.core.windows.net/push/diwali.png?sv=2025-01-05&se=2027-01-05T00%3A00%3A00Z&sig=a%2Bb%2Fc%3D")]
    [InlineData("https://example.s3.ap-south-1.amazonaws.com/push/diwali%20offer.png")]
    public async Task Any_https_picture_address_goes_out_unchanged_without_a_store(string address)
    {
        var harness = new Harness();
        await harness.AddAsync("u1", devices: [PushDeviceKind.Android, PushDeviceKind.Ios, PushDeviceKind.Browser]);
        await harness.ScheduleNowAsync(Platform, contents: [new CampaignContent("en", "T", "Body text", new Uri(address))]);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(3, harness.Push.Sent.Count);
        Assert.All(harness.Push.Sent, x => Assert.Equal(address, x.Data[CampaignDataKeys.Image]));
    }

    [Fact]
    public async Task Picture_keys_need_a_store()
    {
        var harness = new Harness();
        var error = await Assert.ThrowsAsync<CampaignValidationException>(() =>
            harness.Service.CreateDraftAsync(Platform, "x", [new CampaignContent("en", "T", "Body text", ImageKey: "a.jpg")], [], Ct));
        Assert.Contains("picture store", Assert.Single(error.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Browser_and_iphone_get_the_picture_too()
    {
        var harness = new Harness(images: new FakeImageStore());
        await harness.AddAsync("u1", devices: [PushDeviceKind.Browser, PushDeviceKind.Ios]);
        await harness.ScheduleNowAsync(Platform, contents: [new CampaignContent("en", "T", "Body text", ImageKey: "k")]);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.All(harness.Push.Sent, x => Assert.Equal(new Uri("https://cdn.example.com/k"), x.ImageUrl));
    }

    [Fact]
    public async Task Delivery_receipts_count_once_and_opening_implies_delivery()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        await harness.AddAsync("u2");
        await harness.AddAsync("u3");
        var campaign = await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        string Token(string id) => harness.Push.To(id + "-Android-0").Data[CampaignDataKeys.OpenToken];

        Assert.True(await harness.Events.ReportDeliveredByTokenAsync(Token("u1"), campaign.Id, Ct));
        Assert.True(await harness.Events.ReportDeliveredByTokenAsync(Token("u1"), null, Ct));
        Assert.True(await harness.Events.ReportOpenedByTokenAsync(Token("u2"), null, Ct));
        Assert.False(await harness.Events.ReportDeliveredByTokenAsync("bad", null, Ct));

        Assert.Single(await harness.Store.GetEventsAsync(campaign.Id, Ct), x => x.Kind == CampaignEventKind.Delivered);
        var summary = await harness.Service.GetSummaryAsync(Platform, campaign.Id, Ct);
        Assert.Equal((3, 2, 1, 3), (summary!.Sent, summary.Delivered, summary.Opened, summary.Targeted));
    }

    [Fact]
    public async Task Old_results_are_archived_and_totals_kept()
    {
        var harness = new Harness(x => x.Retention.ResultsDays = 30);
        await harness.AddAsync("u1");
        await harness.AddAsync("u2", offers: false);
        var old = await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        await harness.Events.ReportOpenedAsync(old.Id, "u1", Ct);

        harness.Time.Advance(TimeSpan.FromDays(29));
        var recent = await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        harness.Time.Advance(TimeSpan.FromDays(2));

        Assert.Equal(1, await harness.Dispatcher.ArchiveOldResultsAsync(Ct));

        Assert.Empty(await harness.Store.GetResultsAsync(old.Id, Ct));
        Assert.NotEmpty(await harness.Store.GetResultsAsync(recent.Id, Ct));
        Assert.Equal(new CampaignTotals(1, 0, 1, 1, 1), (await harness.Store.GetCampaignAsync(old.Id, Ct))!.ArchivedTotals);
        Assert.Equal(new CampaignTotals(1, 0, 1, 1, 1), (await harness.Store.GetTotalsAsync([old.Id], Ct))[old.Id]);
        var summary = await harness.Service.GetSummaryAsync(Platform, old.Id, Ct);
        Assert.Equal((1, 1, 2), (summary!.Sent, summary.Opened, summary.Targeted));
        Assert.Equal(0, await harness.Dispatcher.ArchiveOldResultsAsync(Ct));
    }

    [Fact]
    public async Task Failures_are_recorded_with_their_category()
    {
        var harness = new Harness(x => x.Dispatcher.RetryMinutes = 0);
        await harness.AddAsync("u1");
        await harness.AddAsync("u2");
        harness.Push.Handler = token => token.StartsWith("u1", StringComparison.Ordinal)
            ? PushDelivery.Failure(token, new PushError(PushErrorCategory.TokenNotRegistered, "Gone"))
            : PushDelivery.Failure(token, new PushError(PushErrorCategory.RateLimited, "Slow down"));
        var campaign = await harness.ScheduleNowAsync(Platform);

        await harness.Dispatcher.DispatchDueAsync(Ct);

        var summary = await harness.Service.GetSummaryAsync(Platform, campaign.Id, Ct);
        Assert.Equal(1, summary!.FailedBy![PushErrorCategory.TokenNotRegistered]);
        Assert.Equal(1, summary.FailedBy[PushErrorCategory.RateLimited]);
    }

    [Fact]
    public async Task Unregistered_devices_become_inactive_and_come_back_when_registered_again()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        harness.Push.Handler = token => PushDelivery.Failure(token, new PushError(PushErrorCategory.TokenNotRegistered, "Gone"));
        await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.True(harness.Store.IsInactive(AudienceScope.Users, "u1-Android-0"));
        Assert.Empty(await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));

        await harness.Registry.RegisterDeviceAsync(AudienceScope.Users, "u1", "u1-Android-0", PushDeviceKind.Android, null, Ct);
        Assert.Single(await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
    }

    [Fact]
    public async Task An_import_never_brings_back_a_device_the_provider_said_is_gone()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        harness.Push.Handler = token => PushDelivery.Failure(token, new PushError(PushErrorCategory.TokenNotRegistered, "Gone"));
        await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);
        Assert.True(harness.Store.IsInactive(AudienceScope.Users, "u1-Android-0"));

        // A copy from the product's older device table: known (inactive) token, so nothing changes.
        Assert.False(await harness.Registry.ImportDeviceAsync(AudienceScope.Users, "u1", "u1-Android-0", PushDeviceKind.Android, null, null, Ct));
        Assert.True(harness.Store.IsInactive(AudienceScope.Users, "u1-Android-0"));
        Assert.Empty(await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));

        // A known active token isn't moved to someone else either; an unknown one is added.
        await harness.Registry.RegisterDeviceAsync(AudienceScope.Users, "u2", "u2-phone", PushDeviceKind.Android, "ta-IN", "Asia/Kolkata", Ct);
        Assert.False(await harness.Registry.ImportDeviceAsync(AudienceScope.Users, "u3", "u2-phone", PushDeviceKind.Android, "en", null, Ct));
        Assert.True(await harness.Registry.ImportDeviceAsync(AudienceScope.Users, "u3", " u3-phone ", PushDeviceKind.Ios, "en", "Mars/Olympus", Ct));
        var kept = Assert.Single(await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u2"], Ct));
        Assert.Equal(("ta-IN", "Asia/Kolkata"), (kept.Language, kept.TimeZone));
        var added = Assert.Single(await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u3"], Ct));
        Assert.Equal(("u3-phone", "en", (string?)null), (added.Token, added.Language, added.TimeZone));
    }

    [Fact]
    public async Task Registering_again_without_language_or_time_zone_keeps_them_and_empty_clears_them()
    {
        var harness = new Harness();
        await harness.Registry.RegisterDeviceAsync(AudienceScope.Users, "u1", "phone", PushDeviceKind.Android, "ta-IN", "Asia/Kolkata", Ct);

        await harness.Registry.RegisterDeviceAsync(AudienceScope.Users, "u1", "phone", PushDeviceKind.Android, null, Ct);
        await harness.Registry.RegisterDeviceAsync(AudienceScope.Users, "u1", "phone", PushDeviceKind.Android, null, "Not/AZone", Ct);
        var kept = Assert.Single(await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
        Assert.Equal(("ta-IN", "Asia/Kolkata"), (kept.Language, kept.TimeZone));

        await harness.Registry.RegisterDeviceAsync(AudienceScope.Users, "u1", "phone", PushDeviceKind.Android, " ", "", Ct);
        var cleared = Assert.Single(await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
        Assert.Equal(((string?)null, (string?)null), (cleared.Language, cleared.TimeZone));
    }

    [Fact]
    public async Task A_browser_is_one_device_whichever_spelling_of_its_subscription_arrives()
    {
        var harness = new Harness();
        const string Keys = "\"keys\":{\"p256dh\":\" BPk \",\"auth\":\"a1\"}";
        var fromBrowser = "{\"endpoint\":\"https://Push.Example.com:443/send/abc\",\"expirationTime\":null," + Keys + "}";
        var canonical = PushDeviceTokens.Browser(new Uri("https://push.example.com/send/abc"), "BPk", "a1");

        // An older version stored the browser's own spelling; registering again replaces it with the canonical one.
        await harness.Store.UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u1", fromBrowser, PushDeviceKind.Browser, "ta", DateTimeOffset.UnixEpoch), Ct);
        await harness.Registry.RegisterDeviceAsync(AudienceScope.Users, "u1", fromBrowser, PushDeviceKind.Browser, null, Ct);
        var browser = Assert.Single(await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
        Assert.Equal(canonical, browser.Token);
        Assert.Empty(await harness.Store.FindDevicesAsync(AudienceScope.Users, [fromBrowser], Ct));

        // Any spelling removes it.
        await harness.Registry.RemoveDeviceAsync(AudienceScope.Users, fromBrowser, Ct);
        Assert.Empty(await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
    }

    [Fact]
    public async Task Passing_errors_do_not_count_against_a_device()
    {
        var harness = new Harness();
        await harness.AddAsync("u1");
        harness.Push.Handler = token => PushDelivery.Failure(token, new PushError(PushErrorCategory.ProviderUnavailable, "Busy"));
        await harness.ScheduleNowAsync(Platform);
        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(0, Assert.Single(await harness.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct)).Failures);
    }

    [Fact]
    public async Task Language_condition_without_a_matching_device_is_no_language()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", deviceLanguage: "hi");
        var campaign = await harness.ScheduleNowAsync(Platform, audience: [new("language", ["ta"])], contents: Text("en", "ta"));

        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(SkipReason.NoLanguage, Assert.Single(await harness.Store.GetResultsAsync(campaign.Id, Ct)).SkipReason);
    }

    [Fact]
    public async Task Test_send_to_chosen_people_in_the_senders_audience()
    {
        var harness = new Harness();
        await harness.AddAsync("c1", ShopA, offers: false);
        await harness.AddAsync("c2", ShopA);
        var draft = await harness.Service.CreateDraftAsync(TenantA, "x", Text(), [], Ct);

        var result = await harness.Service.TestSendAsync(TenantA, draft.Id, ["c1", "c2", "c1"], Ct);

        Assert.Equal(2, result.SucceededCount);
        Assert.All(harness.Push.Sent, x => Assert.Equal("1", x.Data[CampaignDataKeys.Test]));
        Assert.Empty(await harness.Store.GetResultsAsync(draft.Id, Ct));
        await Assert.ThrowsAsync<CampaignValidationException>(() =>
            harness.Service.TestSendAsync(TenantA, draft.Id, [.. Enumerable.Range(0, 21).Select(x => $"p{x}")], Ct));
    }

    [Fact]
    public async Task Who_created_and_scheduled_is_kept()
    {
        var harness = new Harness();
        var draft = await harness.Service.CreateDraftAsync(Platform, "x", Text(), [], Ct);
        var scheduled = await harness.Service.ScheduleAsync(PushSender.Platform("admin-2"), draft.Id, null, Ct);
        Assert.Equal(("admin-1", "admin-2"), (scheduled.CreatedBy, scheduled.ScheduledBy));
    }

    private sealed class FakeImageStore : IPushImageStore
    {
        public int Asked { get; private set; }

        public Task<string> SaveAsync(PushImageUpload upload, CancellationToken cancellationToken) =>
            Task.FromResult(Guid.NewGuid().ToString("N") + upload.Extension);

        public Task<Uri> GetUrlAsync(string key, CancellationToken cancellationToken)
        {
            Asked++;
            return Task.FromResult(new Uri("https://cdn.example.com/" + key));
        }
    }
}
