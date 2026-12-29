using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Hexta.PushCampaigns.Campaigns;
using Microsoft.Extensions.DependencyInjection;
using static Hexta.PushCampaigns.AspNetCore.Tests.TestApp;

namespace Hexta.PushCampaigns.AspNetCore.Tests;

public sealed class AuthorizationTests
{
    [Fact]
    public async Task Editor_routes_need_a_signed_in_sender_with_the_senders_policy()
    {
        await using var app = await StartAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Client.SendAsync(Request(HttpMethod.Get, "/config"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await app.Client.SendAsync(Request(HttpMethod.Get, "/config", "u1"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await app.Client.SendAsync(Request(HttpMethod.Get, "/config", "u1", "owner", "platform"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await app.Client.SendAsync(Request(HttpMethod.Get, "/config", "u1", "admin", "shop-a"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.AdminAsync(HttpMethod.Get, "/config")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.OwnerAsync("shop-a", HttpMethod.Get, "/config")).StatusCode);
    }

    [Fact]
    public async Task Turned_off_sender_is_forbidden()
    {
        await using var app = await StartAsync(x => x.Senders.Tenant.Enabled = false);
        var response = await app.OwnerAsync("shop-a", HttpMethod.Get, "/campaigns");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task A_tenant_sees_and_changes_only_its_own_campaigns_and_reports()
    {
        await using var app = await StartAsync();
        var created = await JsonAsync(await app.OwnerAsync("shop-a", HttpMethod.Post, "/campaigns", Campaign()));
        var id = created["id"].Text();

        foreach (var (method, path) in new[]
        {
            (HttpMethod.Get, $"/campaigns/{id}"),
            (HttpMethod.Get, $"/campaigns/{id}/results"),
            (HttpMethod.Get, $"/campaigns/{id}/results?details=true"),
            (HttpMethod.Get, $"/campaigns/{id}/results.csv"),
            (HttpMethod.Post, $"/campaigns/{id}/cancel"),
            (HttpMethod.Post, $"/campaigns/{id}/duplicate"),
            (HttpMethod.Delete, $"/campaigns/{id}"),
        })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await app.OwnerAsync("shop-b", method, path)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await app.AdminAsync(method, path)).StatusCode);
        }

        Assert.Equal(0, (await JsonAsync(await app.OwnerAsync("shop-b", HttpMethod.Get, "/campaigns")))["total"].Number());
        Assert.Equal(1, (await JsonAsync(await app.OwnerAsync("shop-a", HttpMethod.Get, "/campaigns")))["total"].Number());
    }

    [Fact]
    public async Task Device_routes_use_the_configured_policy()
    {
        await using var app = await StartAsync(x => x.Endpoints.DevicePolicy = "PlatformAdmin");
        Assert.Equal(HttpStatusCode.Forbidden, (await app.MemberAsync("u1", HttpMethod.Get, "/preferences")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.AdminAsync(HttpMethod.Get, "/preferences")).StatusCode);
    }

    [Fact]
    public async Task A_caller_the_application_does_not_name_as_a_recipient_is_forbidden()
    {
        await using var app = await StartAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Client.SendAsync(Request(HttpMethod.Get, "/preferences"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await app.MemberAsync("u1", HttpMethod.Get, "/preferences", member: "none")).StatusCode);
    }

    [Fact]
    public async Task Mapping_without_the_services_fails_clearly()
    {
        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder();
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        var error = Assert.Throws<InvalidOperationException>(() => app.MapPushCampaigns());
        Assert.Contains("AddCampaignEndpoints", error.Message, StringComparison.Ordinal);
    }
}

public sealed class EditorTests
{
    private static readonly string[] AndroidOnly = ["android"];
    private static readonly string[] TwoUsers = ["u1", "u2"];

    [Fact]
    public async Task Config_has_what_the_editor_needs()
    {
        await using var app = await StartAsync();
        var config = await JsonAsync(await app.AdminAsync(HttpMethod.Get, "/config"));

        Assert.Equal("platform", config["sender"].Text());
        Assert.Equal("rtl", config["languages"]![2]!["direction"].Text());
        Assert.Equal("ltr", config["languages"]![1]!["direction"].Text());
        Assert.Equal(1048576, config["image"]!["maxBytes"].Number());
        Assert.Equal(1024, config["image"]!["recommendedWidth"].Number());
        Assert.True(config["image"]!["upload"]!.GetValue<bool>());
        Assert.Equal(["android", "ios", "browser"], config["devices"]!.AsArray().Select(x => x.Text()));
        Assert.Equal(["state", "plan", "lastActive"], config["dimensions"]!.AsArray().Select(x => x!["key"].Text()));
        Assert.Equal("daysAgo", config["dimensions"]![2]!["type"].Text());
        Assert.Equal("plan", config["links"]![0]!["key"].Text());
        Assert.Equal("FirstName", config["personalisation"]![0]!["token"].Text());

        var tenant = await JsonAsync(await app.OwnerAsync("shop-a", HttpMethod.Get, "/config"));
        Assert.Equal(["browser"], tenant["devices"]!.AsArray().Select(x => x.Text()));
        Assert.DoesNotContain("plan", tenant["dimensions"]!.AsArray().Select(x => x!["key"].Text()));
    }

    [Fact]
    public async Task Dimension_options_and_festivals()
    {
        await using var app = await StartAsync();
        var states = await JsonAsync(await app.AdminAsync(HttpMethod.Get, "/dimensions/state/options"));
        Assert.Contains(states.AsArray(), x => x!["value"].Text() == "33" && x["label"].Text() == "Tamil Nadu");
        Assert.Equal(["free", "gold"], (await JsonAsync(await app.AdminAsync(HttpMethod.Get, "/dimensions/plan/options"))).AsArray().Select(x => x!["value"].Text()));
        Assert.Equal(HttpStatusCode.NotFound, (await app.OwnerAsync("shop-a", HttpMethod.Get, "/dimensions/plan/options")).StatusCode);

        var festivals = await JsonAsync(await app.AdminAsync(HttpMethod.Get, "/festivals?year=2027"));
        var pongal = festivals.AsArray().Single(x => x!["key"].Text() == "pongal")!;
        Assert.Equal("2027-01-15", pongal["date"].Text());
        Assert.Contains("33", pongal["states"]!.AsArray().Select(x => x.Text()));
        Assert.False(pongal["dateConfirmed"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.BadRequest, (await app.AdminAsync(HttpMethod.Get, "/festivals?year=1900")).StatusCode);
    }

    [Fact]
    public async Task Campaign_life_create_read_update_schedule_cancel_duplicate_delete()
    {
        await using var app = await StartAsync();
        var audience = new
        {
            devices = new[] { "android", "ios" },
            conditions = new object[]
            {
                new { key = "state", op = "notIn", values = new[] { "33" } },
                new { key = "lastActive", op = "withinDays", days = 30 },
            },
        };

        var createdResponse = await app.AdminAsync(HttpMethod.Post, "/campaigns", Campaign(audience: audience));
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        var created = await JsonAsync(createdResponse);
        var id = created["id"].Text();
        Assert.Equal(("draft", "pongal", "admin-1"), (created["status"].Text(), created["festival"].Text(), created["createdBy"].Text()));
        Assert.Equal("notIn", created["audience"]!["conditions"]![0]!["op"].Text());
        Assert.Equal(30, created["audience"]!["conditions"]![1]!["days"].Number());
        Assert.Equal(["android", "ios"], created["audience"]!["devices"]!.AsArray().Select(x => x.Text()));

        var updated = await JsonAsync(await app.AdminAsync(HttpMethod.Put, $"/campaigns/{id}", Campaign("Pongal 2027")));
        Assert.Equal("Pongal 2027", updated["name"].Text());

        var scheduled = await JsonAsync(await app.AdminAsync(HttpMethod.Post, $"/campaigns/{id}/schedule", new { sendAtUtc = "2099-01-14T03:30:00Z" }));
        Assert.Equal(("scheduled", "2099-01-14T03:30:00+00:00"), (scheduled["status"].Text(), scheduled["scheduledAtUtc"].Text()));

        Assert.Equal(HttpStatusCode.Conflict, (await app.AdminAsync(HttpMethod.Delete, $"/campaigns/{id}")).StatusCode);
        Assert.Equal("cancelled", (await JsonAsync(await app.AdminAsync(HttpMethod.Post, $"/campaigns/{id}/cancel")))["status"].Text());

        var copyResponse = await app.AdminAsync(HttpMethod.Post, $"/campaigns/{id}/duplicate");
        Assert.Equal(HttpStatusCode.Created, copyResponse.StatusCode);
        Assert.Equal("Pongal 2027 (copy)", (await JsonAsync(copyResponse))["name"].Text());

        Assert.Equal(HttpStatusCode.NoContent, (await app.AdminAsync(HttpMethod.Delete, $"/campaigns/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.AdminAsync(HttpMethod.Get, $"/campaigns/{id}")).StatusCode);

        var list = await JsonAsync(await app.AdminAsync(HttpMethod.Get, "/campaigns?status=draft&page=1&pageSize=10"));
        Assert.Equal((1, 1, 10), (list["total"].Number(), list["page"].Number(), list["pageSize"].Number()));
    }

    [Fact]
    public async Task Problems_come_back_as_problem_details()
    {
        await using var app = await StartAsync();

        var invalid = await app.AdminAsync(HttpMethod.Post, "/campaigns", new { name = "", content = new[] { new { language = "fr", title = "x", body = "y" } } });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var problem = await JsonAsync(invalid);
        Assert.True(problem["errors"]!["campaign"]!.AsArray().Count >= 2);

        Assert.Equal(HttpStatusCode.BadRequest, (await app.AdminAsync(HttpMethod.Post, "/campaigns", "{not json")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.AdminAsync(HttpMethod.Post, "/campaigns", Campaign(audience: new { conditions = new[] { new { key = "state", op = "withinDays", days = 3 } } }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.AdminAsync(HttpMethod.Get, "/campaigns?status=lost")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.AdminAsync(HttpMethod.Post, $"/campaigns/{Guid.NewGuid()}/schedule", new { })).StatusCode);
    }

    [Fact]
    public async Task Large_audience_needs_a_confirmation()
    {
        await using var app = await StartAsync(x => x.ConfirmAudienceAbove = 1);
        await AddUsersAsync(app, "u1", "u2");
        var id = (await JsonAsync(await app.AdminAsync(HttpMethod.Post, "/campaigns", Campaign())))["id"].Text();

        var refused = await app.AdminAsync(HttpMethod.Post, $"/campaigns/{id}/schedule", new { sendAtUtc = (string?)null });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var problem = await JsonAsync(refused);
        Assert.True(problem["confirmationNeeded"]!.GetValue<bool>());
        Assert.Equal(2, problem["people"].Number());

        Assert.Equal(HttpStatusCode.OK, (await app.AdminAsync(HttpMethod.Post, $"/campaigns/{id}/schedule", new { confirm = true })).StatusCode);
    }

    [Fact]
    public async Task Audience_count_and_test_send()
    {
        await using var app = await StartAsync();
        await AddUsersAsync(app, "u1", "u2", "admin-1");
        await app.Services.GetRequiredService<IPushAudienceRegistry>().SetPreferenceAsync(new PushPreference(AudienceScope.Users, "u2", false, null), Ct);

        var count = await JsonAsync(await app.AdminAsync(HttpMethod.Post, "/audience/count", new { conditions = Array.Empty<object>(), devices = AndroidOnly }));
        Assert.Equal((2, 2, 1, 0), (count["people"].Number(), count["devices"].Number(), count["skippedOptedOut"].Number(), count["skippedCap"].Number()));

        var id = (await JsonAsync(await app.AdminAsync(HttpMethod.Post, "/campaigns", Campaign())))["id"].Text();
        var test = await JsonAsync(await app.AdminAsync(HttpMethod.Post, $"/campaigns/{id}/test"));
        Assert.Equal((1, 1, 0), (test["devices"].Number(), test["sent"].Number(), test["failed"].Number()));
        var chosen = await JsonAsync(await app.AdminAsync(HttpMethod.Post, $"/campaigns/{id}/test", new { recipientIds = TwoUsers }));
        Assert.Equal(2, chosen["sent"].Number());
        Assert.All(app.Push.Sent, x => Assert.Equal("1", x.Data[CampaignDataKeys.Test]));
    }

    internal static async Task AddUsersAsync(TestApp app, params string[] ids)
    {
        var registry = app.Services.GetRequiredService<IPushAudienceRegistry>();
        foreach (var id in ids)
        {
            app.Audience.Recipients.Add(new PushRecipient(id, null, null, new Dictionary<string, string?> { ["firstName"] = id }));
            await registry.RegisterDeviceAsync(AudienceScope.Users, id, id + "-token", PushDeviceKind.Android, "en", Ct);
        }
    }
}

public sealed class ReportTests
{
    private static async Task<(TestApp App, string Id)> SentCampaignAsync()
    {
        var app = await StartAsync();
        await EditorTests.AddUsersAsync(app, "u1", "u2", "=cmd");
        app.Audience.Names["u1"] = "Meena Stores";
        await app.Services.GetRequiredService<IPushAudienceRegistry>().SetPreferenceAsync(new PushPreference(AudienceScope.Users, "u2", false, null), Ct);
        var id = (await JsonAsync(await app.AdminAsync(HttpMethod.Post, "/campaigns", Campaign())))["id"].Text();
        await app.AdminAsync(HttpMethod.Post, $"/campaigns/{id}/schedule", new { confirm = true });
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IPushCampaignDispatcher>().DispatchDueAsync(Ct);
        return (app, id);
    }

    [Fact]
    public async Task Report_says_waiting_while_people_are_tried_again()
    {
        await using var app = await StartAsync();
        await EditorTests.AddUsersAsync(app, "u1");
        var id = (await JsonAsync(await app.AdminAsync(HttpMethod.Post, "/campaigns", Campaign())))["id"].Text();
        await app.AdminAsync(HttpMethod.Post, $"/campaigns/{id}/schedule", new { confirm = true });
        Assert.Equal("queued", (await JsonAsync(await app.AdminAsync(HttpMethod.Get, $"/campaigns/{id}/results")))["state"].Text());

        app.Push.FailWith = new PushError(PushErrorCategory.ProviderUnavailable, "Down");
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IPushCampaignDispatcher>().DispatchDueAsync(Ct);

        var report = await JsonAsync(await app.AdminAsync(HttpMethod.Get, $"/campaigns/{id}/results"));
        Assert.Equal(("scheduled", "waiting"), (report["status"].Text(), report["state"].Text()));
        Assert.NotEmpty(report["nextAtUtc"].Text());
        Assert.Equal((0, 1), (report["progress"]!["done"].Number(), report["progress"]!["total"].Number()));
        Assert.Empty(report["failedByReason"]!.AsArray());
    }

    [Fact]
    public async Task Receipts_need_only_the_signed_token_and_feed_the_report()
    {
        var (app, id) = await SentCampaignAsync();
        await using var _ = app;
        var token = app.Push.Sent.Single(x => ((DeviceListTarget)x.Target).Tokens[0] == "u1-token").Data[CampaignDataKeys.OpenToken];

        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.SendAsync(Request(HttpMethod.Post, "/delivered", body: new { campaignId = id, openToken = token }), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.SendAsync(Request(HttpMethod.Post, "/delivered", body: new { openToken = token }), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.SendAsync(Request(HttpMethod.Post, "/opened", body: new { campaignId = id, openToken = token }), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.Client.SendAsync(Request(HttpMethod.Post, "/opened", body: new { campaignId = Guid.NewGuid(), openToken = token }), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.Client.SendAsync(Request(HttpMethod.Post, "/opened", body: new { openToken = "forged.token" }), Ct)).StatusCode);

        var report = await JsonAsync(await app.AdminAsync(HttpMethod.Get, $"/campaigns/{id}/results"));
        var totals = report["totals"]!;
        Assert.Equal(("sent", "done"), (report["status"].Text(), report["state"].Text()));
        Assert.Null(report["progress"]);
        Assert.Equal((3, 2, 1, 1, 1), (totals["targeted"].Number(), totals["sent"].Number(), totals["skipped"].Number(), totals["delivered"].Number(), totals["opened"].Number()));
        Assert.Equal(50.0, totals["deliveredRate"]!.GetValue<double>());
        Assert.Equal(("optedOut", 1), (report["skippedByReason"]![0]!["reason"].Text(), report["skippedByReason"]![0]!["count"].Number()));
        Assert.Empty(report["failedByReason"]!.AsArray());
        Assert.Matches("^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:00:00Z$", report["byHour"]![0]!["hourUtc"].Text());
        Assert.Equal(1, report["byDay"]![0]!["delivered"].Number());
        Assert.Equal("en", report["byLanguage"]![0]!["language"].Text());
        Assert.Equal("android", report["byDevice"]![0]!["device"].Text());
        Assert.NotEmpty(report["byHour"]!.AsArray());
    }

    [Fact]
    public async Task Receipts_are_rate_limited_per_address()
    {
        await using var app = await StartAsync(x => x.Endpoints.ReceiptsPerMinute = 10);
        var codes = new List<HttpStatusCode>();
        for (var index = 0; index < 11; index++)
        {
            codes.Add((await app.Client.SendAsync(Request(HttpMethod.Post, "/opened", body: new { openToken = "x" }), Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.BadRequest, codes[9]);
        Assert.Equal(HttpStatusCode.TooManyRequests, codes[10]);
    }

    [Fact]
    public async Task Per_recipient_rows_with_names_never_tokens_paged_and_as_csv()
    {
        var (app, id) = await SentCampaignAsync();
        await using var _ = app;

        var page = await JsonAsync(await app.AdminAsync(HttpMethod.Get, $"/campaigns/{id}/results?details=true&page=1&pageSize=2"));
        Assert.Equal(3, page["total"].Number());
        var first = page["items"]![0]!;
        Assert.Equal(("=cmd", "sent", "android"), (first["reference"].Text(), first["status"].Text(), first["device"].Text()));
        var meena = page["items"]![1]!;
        Assert.Equal(("Meena Stores", "u1"), (meena["name"].Text(), meena["reference"].Text()));
        Assert.DoesNotContain("token", page.ToJsonString(), StringComparison.Ordinal);

        var skipped = await JsonAsync(await app.AdminAsync(HttpMethod.Get, $"/campaigns/{id}/results?details=true&status=skipped"));
        Assert.Equal("optedOut", skipped["items"]![0]!["reason"].Text());

        var csv = await app.AdminAsync(HttpMethod.Get, $"/campaigns/{id}/results.csv");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        var lines = (await csv.Content.ReadAsStringAsync(Ct)).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(x => x.Split('\n', StringSplitOptions.RemoveEmptyEntries)).ToList();
        Assert.Equal("Name,Reference,Status,Reason,Device,Language,At", lines[0]);
        Assert.Equal(4, lines.Count);
        Assert.StartsWith(",'=cmd,sent,", lines[1], StringComparison.Ordinal);
        Assert.Contains(lines, x => x.StartsWith("Meena Stores,u1,sent,", StringComparison.Ordinal));
    }

    [Fact]
    public async Task List_shows_counts()
    {
        var (app, id) = await SentCampaignAsync();
        await using var _ = app;
        var item = (await JsonAsync(await app.AdminAsync(HttpMethod.Get, "/campaigns")))["items"]![0]!;
        Assert.Equal((id, "sent", 3, 2), (item["id"].Text(), item["status"].Text(), item["audienceCount"].Number(), item["sent"].Number()));
    }
}

public sealed class AppTests
{
    [Fact]
    public async Task Devices_register_with_tokens_or_browser_subscriptions_and_only_the_owner_removes_them()
    {
        await using var app = await StartAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await app.MemberAsync("u1", HttpMethod.Put, "/devices", new { token = "phone-1", platform = "android", language = "ta-IN", timeZone = "Asia/Kolkata" })).StatusCode);
        var subscription = new { endpoint = "https://fcm.googleapis.com/fcm/send/abc", p256dh = "key", auth = "secret" };
        Assert.Equal(HttpStatusCode.NoContent, (await app.MemberAsync("c1", HttpMethod.Put, "/devices", new { platform = "browser", subscription }, member: "shop-a")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.MemberAsync("u1", HttpMethod.Put, "/devices", new { token = "x", platform = "nokia" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.MemberAsync("u1", HttpMethod.Put, "/devices", new { platform = "browser", subscription = new { endpoint = "http://insecure" } })).StatusCode);

        var store = app.Store;
        var phone = Assert.Single(await store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
        Assert.Equal(("ta-IN", "Asia/Kolkata", PushDeviceKind.Android), (phone.Language, phone.TimeZone, phone.Kind));
        var browser = Assert.Single(await store.GetDevicesAsync(AudienceScope.CustomersOf("shop-a"), ["c1"], Ct));
        Assert.Equal("{\"endpoint\":\"https://fcm.googleapis.com/fcm/send/abc\",\"keys\":{\"p256dh\":\"key\",\"auth\":\"secret\"}}", browser.Token);

        await app.MemberAsync("u2", HttpMethod.Delete, "/devices", new { token = "phone-1" });
        Assert.Single(await store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
        await app.MemberAsync("u1", HttpMethod.Delete, "/devices", new { token = "phone-1" });
        Assert.Empty(await store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
        await app.MemberAsync("c1", HttpMethod.Delete, "/devices", new { subscription }, member: "shop-a");
        Assert.Empty(await store.GetDevicesAsync(AudienceScope.CustomersOf("shop-a"), ["c1"], Ct));
    }

    [Fact]
    public async Task Registering_a_device_again_keeps_fields_left_out_and_clears_fields_sent_as_null()
    {
        await using var app = await StartAsync();
        await app.MemberAsync("u1", HttpMethod.Put, "/devices", new { token = "phone-1", platform = "android", language = "ta-IN", timeZone = "Asia/Kolkata" });

        Assert.Equal(HttpStatusCode.NoContent, (await app.MemberAsync("u1", HttpMethod.Put, "/devices", new { token = "phone-1", platform = "android" })).StatusCode);
        var kept = Assert.Single(await app.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
        Assert.Equal(("ta-IN", "Asia/Kolkata"), (kept.Language, kept.TimeZone));

        await app.MemberAsync("u1", HttpMethod.Put, "/devices", new { token = "phone-1", platform = "android", language = "hi-IN", timeZone = (string?)null });
        var changed = Assert.Single(await app.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
        Assert.Equal(("hi-IN", (string?)null), (changed.Language, changed.TimeZone));
    }

    [Fact]
    public async Task A_browser_sent_as_a_subscription_or_as_its_own_json_is_one_device()
    {
        await using var app = await StartAsync();
        var subscription = new { endpoint = "https://FCM.googleapis.com:443/fcm/send/abc", p256dh = "key", auth = "secret" };
        var browserJson = "{\"endpoint\":\"https://fcm.googleapis.com/fcm/send/abc\",\"expirationTime\":null,\"keys\":{\"p256dh\":\"key\",\"auth\":\"secret\"}}";

        await app.MemberAsync("u1", HttpMethod.Put, "/devices", new { platform = "browser", subscription, language = "ta-IN" });
        await app.MemberAsync("u1", HttpMethod.Put, "/devices", new { platform = "browser", token = browserJson });
        var browser = Assert.Single(await app.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
        Assert.Equal("{\"endpoint\":\"https://fcm.googleapis.com/fcm/send/abc\",\"keys\":{\"p256dh\":\"key\",\"auth\":\"secret\"}}", browser.Token);
        Assert.Equal("ta-IN", browser.Language);

        await app.MemberAsync("u1", HttpMethod.Delete, "/devices", new { token = browserJson });
        Assert.Empty(await app.Store.GetDevicesAsync(AudienceScope.Users, ["u1"], Ct));
    }

    [Fact]
    public async Task Preferences_change_only_the_fields_sent()
    {
        await using var app = await StartAsync();
        Assert.Equal("{\"offers\":null,\"language\":null,\"timeZone\":null}", await (await app.MemberAsync("u1", HttpMethod.Get, "/preferences")).Content.ReadAsStringAsync(Ct));

        await app.MemberAsync("u1", HttpMethod.Put, "/preferences", new { language = "ta-IN", timeZone = "Asia/Dubai" });
        var after = await JsonAsync(await app.MemberAsync("u1", HttpMethod.Put, "/preferences", new { offers = false }));
        Assert.Equal((false, "ta", "Asia/Dubai"), (after["offers"]!.GetValue<bool>(), after["language"].Text(), after["timeZone"].Text()));

        var cleared = await JsonAsync(await app.MemberAsync("u1", HttpMethod.Put, "/preferences", new { language = (string?)null }));
        Assert.Null(cleared["language"]);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.MemberAsync("u1", HttpMethod.Put, "/preferences", new { language = "xx" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.MemberAsync("u1", HttpMethod.Put, "/preferences", new { colour = "red" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.MemberAsync("u1", HttpMethod.Put, "/preferences", new { offers = "yes" })).StatusCode);
    }

    [Fact]
    public async Task Actions_are_recorded_for_campaigns_of_the_callers_audience()
    {
        await using var app = await StartAsync();
        var id = (await JsonAsync(await app.AdminAsync(HttpMethod.Post, "/campaigns", Campaign())))["id"].Text();

        Assert.Equal(HttpStatusCode.NoContent, (await app.MemberAsync("u1", HttpMethod.Post, "/actions", new { campaignId = id, action = "plan-paid" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.MemberAsync("c1", HttpMethod.Post, "/actions", new { campaignId = id, action = "plan-paid" }, member: "shop-a")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.MemberAsync("u1", HttpMethod.Post, "/actions", new { campaignId = id })).StatusCode);
        Assert.Single(await app.Store.GetEventsAsync(Guid.Parse(id), Ct));
    }

    [Fact]
    public async Task Background_service_sends_due_campaigns()
    {
        await using var app = await StartAsync(more: x => x.AddCampaignDispatcherService());
        await EditorTests.AddUsersAsync(app, "u1");
        var id = (await JsonAsync(await app.AdminAsync(HttpMethod.Post, "/campaigns", Campaign())))["id"].Text();
        await app.AdminAsync(HttpMethod.Post, $"/campaigns/{id}/schedule", new { confirm = true });

        var service = app.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<Internal.CampaignDispatcherService>().Single();
        await service.RunOnceAsync(Ct);

        Assert.Single(app.Push.Sent);
        Assert.Equal(CampaignStatus.Sent, (await app.Store.GetCampaignAsync(Guid.Parse(id), Ct))!.Status);
    }
}

public sealed class ImageTests
{
    private static Task<HttpResponseMessage> UploadAsync(TestApp app, HttpContent content)
    {
        var request = Request(HttpMethod.Post, "/images", "admin-1", "admin", "platform");
        request.Content = content;
        return app.Client.SendAsync(request, Ct);
    }

    [Fact]
    public async Task Upload_checks_the_file_itself_and_stores_it_under_a_new_key()
    {
        await using var app = await StartAsync();
        var response = await UploadAsync(app, Upload(Png(1024, 512), "anything.jpg", "dark"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonAsync(response);
        var key = body["key"].Text();
        Assert.Matches("^campaigns/[0-9]{4}/[0-9]{2}/[0-9a-f]{32}\\.png$", key);
        Assert.Equal("https://cdn.example.com/push/" + key, body["url"].Text());
        Assert.Equal(("image/png", 1024, 512, "dark"), (body["contentType"].Text(), body["width"].Number(), body["height"].Number(), body["theme"].Text()));
        Assert.Empty(body["warnings"]!.AsArray());
        Assert.True(app.Services.GetRequiredService<InMemoryPushImageStore>().Images.ContainsKey(key));
    }

    [Fact]
    public async Task Wrong_shape_is_a_warning_unless_enforced()
    {
        await using var app = await StartAsync();
        var body = await JsonAsync(await UploadAsync(app, Upload(Png(600, 600))));
        Assert.Contains("2:1", Assert.Single(body["warnings"]!.AsArray()).Text(), StringComparison.Ordinal);

        await using var strict = await StartAsync(x => x.Image.EnforceAspectRatio = true);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(strict, Upload(Png(600, 600)))).StatusCode);
    }

    [Fact]
    public async Task Not_a_picture_too_big_too_small_or_two_files_are_refused()
    {
        await using var app = await StartAsync(x => x.Image.MaxBytes = 2048);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(app, Upload("GIF89a-not-allowed"u8.ToArray(), "x.png"))).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await UploadAsync(app, Upload(new byte[4096]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(app, Upload(Png(100, 50)))).StatusCode);

        var two = Upload(Png(1024, 512));
        two.Add(new ByteArrayContent(Png(1024, 512)), "second", "b.png");
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(app, two)).StatusCode);
    }

    [Fact]
    public async Task Without_a_store_upload_is_not_set_up()
    {
        await using var app = await StartAsync(images: false);
        Assert.Equal(HttpStatusCode.NotImplemented, (await UploadAsync(app, Upload(Png(1024, 512)))).StatusCode);
    }

    [Fact]
    public async Task With_the_skiasharp_processor_every_picture_becomes_1024_by_512_jpeg()
    {
        await using var app = await StartAsync(more: x => Images.SkiaSharp.SkiaSharpImagesBuilderExtensions.AddSkiaSharpImageProcessor(x));
        var body = await JsonAsync(await UploadAsync(app, Upload(Png(3000, 3000))));

        Assert.Equal(("image/jpeg", 1024, 512), (body["contentType"].Text(), body["width"].Number(), body["height"].Number()));
        Assert.EndsWith(".jpg", body["key"].Text(), StringComparison.Ordinal);
        Assert.True(body["bytes"].Number() <= 1024 * 1024);
    }

    [Theory]
    [InlineData(PushImageStoreErrorReason.Unavailable, HttpStatusCode.ServiceUnavailable)]
    [InlineData(PushImageStoreErrorReason.StorageNotFound, HttpStatusCode.BadGateway)]
    [InlineData(PushImageStoreErrorReason.AccessDenied, HttpStatusCode.BadGateway)]
    [InlineData(PushImageStoreErrorReason.Unknown, HttpStatusCode.BadGateway)]
    public async Task A_picture_storage_that_fails_gives_a_plain_message_without_its_details(PushImageStoreErrorReason reason, HttpStatusCode status)
    {
        await using var app = await StartAsync(more: x => x.Services.AddSingleton<IPushImageStore>(new FailingStore(reason)));
        var response = await UploadAsync(app, Upload(Png(1024, 512)));

        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("The picture storage", text, StringComparison.Ordinal);
        Assert.DoesNotContain("the-bucket", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Campaigns_can_be_saved_and_read_while_the_picture_storage_fails()
    {
        await using var app = await StartAsync(more: x => x.Services.AddSingleton<IPushImageStore>(new FailingStore(PushImageStoreErrorReason.Unavailable)));
        var response = await app.AdminAsync(HttpMethod.Post, "/campaigns", Campaign(imageKey: "campaigns/a.jpg"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await JsonAsync(response);
        Assert.Equal("campaigns/a.jpg", created["content"]![0]!["imageKey"].Text());
        Assert.Null(created["content"]![0]!["imageUrl"]);
        Assert.Equal(HttpStatusCode.OK, (await app.AdminAsync(HttpMethod.Get, "/campaigns/" + created["id"].Text())).StatusCode);

        // A test send needs the picture, so it says what is wrong.
        app.Audience.Recipients.Add(new PushRecipient("admin-1", null, "en", new Dictionary<string, string?>(), null));
        await app.MemberAsync("admin-1", HttpMethod.Put, "/devices", new { token = "t-1", platform = "android" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await app.AdminAsync(HttpMethod.Post, "/campaigns/" + created["id"].Text() + "/test")).StatusCode);
    }

    private sealed class FailingStore(PushImageStoreErrorReason reason) : IPushImageStore
    {
        public Task<string> SaveAsync(PushImageUpload upload, CancellationToken cancellationToken) => throw new PushImageStoreException(reason, "Something about the-bucket.");

        public Task<Uri> GetUrlAsync(string key, CancellationToken cancellationToken) => throw new PushImageStoreException(reason, "Something about the-bucket.");
    }

    [Fact]
    public async Task Campaign_with_picture_keys_shows_their_addresses()
    {
        await using var app = await StartAsync();
        var key = (await JsonAsync(await UploadAsync(app, Upload(Png(1024, 512)))))["key"].Text();

        var created = await JsonAsync(await app.AdminAsync(HttpMethod.Post, "/campaigns", Campaign(imageKey: key)));

        Assert.Equal(key, created["content"]![0]!["imageKey"].Text());
        Assert.Equal("https://cdn.example.com/push/" + key, created["content"]![0]!["imageUrl"].Text());
    }
}

public sealed class SenderSelectionTests
{
    [Fact]
    public async Task A_person_who_is_both_chooses_with_the_header()
    {
        await using var app = await StartAsync();
        HttpRequestMessage Ask(string? kind)
        {
            var request = Request(HttpMethod.Get, "/config", "both", "admin", "platform,shop-a");
            request.Headers.Add("X-Role", "owner");
            if (kind is not null)
            {
                request.Headers.Add("X-Push-Sender", kind);
            }

            return request;
        }

        Assert.Equal("platform", (await JsonAsync(await app.Client.SendAsync(Ask(null), Ct)))["sender"].Text());
        Assert.Equal("tenant", (await JsonAsync(await app.Client.SendAsync(Ask("tenant"), Ct)))["sender"].Text());
        Assert.Equal(HttpStatusCode.BadRequest, (await app.Client.SendAsync(Ask("someone"), Ct)).StatusCode);
    }

    [Fact]
    public async Task A_mapping_can_be_fixed_to_one_kind_of_sender()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication(HeaderAuthentication.SchemeName)
            .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, HeaderAuthentication>(HeaderAuthentication.SchemeName, null);
        builder.Services.AddAuthorization(x =>
        {
            x.AddPolicy("PlatformAdmin", p => p.RequireRole("admin"));
            x.AddPolicy("TenantAdmin", p => p.RequireRole("owner"));
        });
        builder.Services.AddSingleton<IPushNotificationService>(new RecordingPush());
        builder.Services.AddSingleton(new StaticAudience());
        builder.Services.AddPushCampaigns().AddProvider<NoProvider>()
            .AddCampaigns(x => x.Endpoints.OpenTokenKey = Key)
            .AddAudienceSource<StaticAudienceAdapter>()
            .AddInMemoryCampaignStore()
            .AddCampaignEndpoints<HeaderCallerResolver>();
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapPushCampaigns("/api/admin/push", PushSenderKind.Platform);
        app.MapPushCampaigns("/api/shop/push", PushSenderKind.Tenant);
        await app.StartAsync(Ct);
        using var client = app.GetTestClient();

        async Task<HttpResponseMessage> Get(string path, string roles)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-User", "both");
            foreach (var role in roles.Split(','))
            {
                request.Headers.Add("X-Role", role);
            }

            request.Headers.Add("X-Sender", "platform,shop-a");
            return await client.SendAsync(request, Ct);
        }

        Assert.Equal("platform", (await JsonAsync(await Get("/api/admin/push/config", "admin,owner")))["sender"].Text());
        Assert.Equal("tenant", (await JsonAsync(await Get("/api/shop/push/config", "admin,owner")))["sender"].Text());
        Assert.Equal(HttpStatusCode.Forbidden, (await Get("/api/shop/push/config", "admin")).StatusCode);
    }

    [Fact]
    public async Task People_can_be_filtered_by_how_far_they_got()
    {
        await using var app = await StartAsync();
        await EditorTests.AddUsersAsync(app, "u1", "u2", "u3");
        var id = (await JsonAsync(await app.AdminAsync(HttpMethod.Post, "/campaigns", Campaign())))["id"].Text();
        await app.AdminAsync(HttpMethod.Post, $"/campaigns/{id}/schedule", new { confirm = true });
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IPushCampaignDispatcher>().DispatchDueAsync(Ct);
        }

        string Token(string user) => app.Push.Sent.Single(x => ((DeviceListTarget)x.Target).Tokens[0] == user + "-token").Data[CampaignDataKeys.OpenToken];
        await app.Client.SendAsync(Request(HttpMethod.Post, "/opened", body: new { openToken = Token("u1") }), Ct);
        await app.Client.SendAsync(Request(HttpMethod.Post, "/delivered", body: new { openToken = Token("u2") }), Ct);

        async Task<string[]> People(string status) =>
            [.. (await JsonAsync(await app.AdminAsync(HttpMethod.Get, $"/campaigns/{id}/results?details=true&status={status}")))["items"]!.AsArray().Select(x => x!["reference"].Text() + ":" + x["status"].Text())];

        Assert.Equal(["u1:opened"], await People("opened"));
        Assert.Equal(["u1:opened", "u2:delivered"], await People("delivered"));
        Assert.Equal(["u1:opened", "u2:delivered", "u3:sent"], await People("sent"));
        Assert.Equal(HttpStatusCode.BadRequest, (await app.AdminAsync(HttpMethod.Get, $"/campaigns/{id}/results?details=true&status=lost")).StatusCode);
    }
}

public sealed class OpenTokenKeyTests
{
    [Fact]
    public void Development_gets_a_temporary_key_and_every_other_environment_must_set_one()
    {
        var development = Options("Development");
        Assert.True(development.Endpoints.OpenTokenKey!.Length >= 32);
        Assert.Equal(development.Endpoints.OpenTokenKey, Options("Development").Endpoints.OpenTokenKey);

        foreach (var environment in new[] { "Production", "Staging" })
        {
            var error = Assert.Throws<Microsoft.Extensions.Options.OptionsValidationException>(() => Options(environment));
            Assert.Contains("Endpoints.OpenTokenKey", error.Message, StringComparison.Ordinal);
        }

        // A key that is set is always used as it is.
        Assert.Equal(new string('s', 40), Options("Development", new string('s', 40)).Endpoints.OpenTokenKey);
    }

    private static CampaignOptions Options(string environmentName, string? key = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new Environment(environmentName));
        services.AddPushCampaigns().AddProvider<NoProvider>()
            .AddCampaigns(x => x.Endpoints.OpenTokenKey = key)
            .AddInMemoryCampaignStore()
            .AddCampaignEndpoints<HeaderCallerResolver>()
            .AddCampaignDispatcherService();
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<CampaignOptions>>().Value;
    }

    private sealed class Environment(string name) : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "Tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
