using System.Net;
using Hexta.PushCampaigns.Campaigns;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using static Hexta.PushCampaigns.AspNetCore.Tests.TestApp;

namespace Hexta.PushCampaigns.AspNetCore.Tests;

/// <summary>Receipts behind one address, missing policies, archived reports and WebP pictures for iPhones.</summary>
public sealed class EndpointFixTests
{
    private static async Task<string> SendToAsync(TestApp app, params string[] users)
    {
        await EditorTests.AddUsersAsync(app, users);
        var id = (await JsonAsync(await app.AdminAsync(HttpMethod.Post, "/campaigns", Campaign())))["id"].Text();
        await app.AdminAsync(HttpMethod.Post, $"/campaigns/{id}/schedule", new { confirm = true });
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IPushCampaignDispatcher>().DispatchDueAsync(Ct);
        return id;
    }

    private static string TokenOf(TestApp app, string user) =>
        app.Push.Sent.Single(x => ((DeviceListTarget)x.Target).Tokens[0] == user + "-token").Data[CampaignDataKeys.OpenToken];

    private static Task<HttpResponseMessage> ReportAsync(TestApp app, string kind, string token) =>
        app.Client.SendAsync(Request(HttpMethod.Post, "/" + kind, body: new { openToken = token }), Ct);

    [Fact]
    public async Task Many_people_behind_one_address_all_get_their_receipts_counted()
    {
        await using var app = await StartAsync(x => x.Endpoints.ReceiptsPerMinute = 10);
        var users = Enumerable.Range(1, 15).Select(x => $"u{x}").ToArray();
        await SendToAsync(app, users);

        foreach (var user in users)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await ReportAsync(app, "delivered", TokenOf(app, user))).StatusCode);
        }
    }

    [Fact]
    public async Task One_token_reported_too_often_is_refused()
    {
        await using var app = await StartAsync(x => x.Endpoints.ReceiptsPerMinute = 10);
        await SendToAsync(app, "u1", "u2");
        var token = TokenOf(app, "u1");

        var codes = new List<HttpStatusCode>();
        for (var index = 0; index < 11; index++)
        {
            codes.Add((await ReportAsync(app, "opened", token)).StatusCode);
        }

        Assert.All(codes.Take(10), x => Assert.Equal(HttpStatusCode.NoContent, x));
        Assert.Equal(HttpStatusCode.TooManyRequests, codes[10]);
        Assert.Equal(HttpStatusCode.NoContent, (await ReportAsync(app, "opened", TokenOf(app, "u2"))).StatusCode);
    }

    [Fact]
    public async Task Overlong_token_is_refused_without_checking_it()
    {
        await using var app = await StartAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await ReportAsync(app, "opened", new string('a', 1025))).StatusCode);
    }

    [Fact]
    public async Task Missing_policy_is_a_clear_403_not_a_server_error()
    {
        await using var app = await StartAsync(x => x.Senders.Platform.Policy = "NoSuchPolicy");

        var response = await app.AdminAsync(HttpMethod.Get, "/config");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        Assert.Contains("not set up on this server", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await app.OwnerAsync("shop-a", HttpMethod.Get, "/config")).StatusCode);
    }

    [Fact]
    public async Task Archived_report_keeps_the_skipped_count()
    {
        await using var app = await StartAsync();
        await EditorTests.AddUsersAsync(app, "u2");
        await app.Services.GetRequiredService<IPushAudienceRegistry>().SetPreferenceAsync(new PushPreference(AudienceScope.Users, "u2", false, null), Ct);
        var id = await SendToAsync(app, "u1");

        Assert.Equal(1, await app.Store.ArchiveResultsAsync(DateTimeOffset.UtcNow.AddMinutes(1), Ct));
        var totals = (await JsonAsync(await app.AdminAsync(HttpMethod.Get, $"/campaigns/{id}/results")))["totals"]!;

        Assert.Equal((1, 1), (totals["sent"].Number(), totals["skipped"].Number()));
    }

    private static byte[] WebP()
    {
        using var bitmap = new SKBitmap(1024, 512);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Orange);
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Webp, 90);
        return data.ToArray();
    }

    private static Task<HttpResponseMessage> UploadAsync(TestApp app, string sender, string role, byte[] bytes)
    {
        var request = Request(HttpMethod.Post, "/images", "editor", role, sender);
        request.Content = Upload(bytes, "offer.webp");
        return app.Client.SendAsync(request, Ct);
    }

    [Fact]
    public async Task WebP_is_refused_when_campaigns_reach_iphones_and_there_is_no_processor()
    {
        await using var app = await StartAsync();

        var platform = await UploadAsync(app, "platform", "admin", WebP());
        Assert.Equal(HttpStatusCode.BadRequest, platform.StatusCode);
        Assert.Contains("iPhones", await platform.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var platformTypes = (await JsonAsync(await app.AdminAsync(HttpMethod.Get, "/config")))["image"]!["types"]!.AsArray().Select(x => x.Text());
        Assert.DoesNotContain("image/webp", platformTypes);

        // Tenants reach browsers only by default.
        Assert.Equal(HttpStatusCode.Created, (await UploadAsync(app, "shop-a", "owner", WebP())).StatusCode);
        var tenantTypes = (await JsonAsync(await app.OwnerAsync("shop-a", HttpMethod.Get, "/config")))["image"]!["types"]!.AsArray().Select(x => x.Text());
        Assert.Contains("image/webp", tenantTypes);
    }

    [Fact]
    public async Task WebP_is_turned_into_jpeg_by_the_processor()
    {
        await using var app = await StartAsync(more: x => Images.SkiaSharp.SkiaSharpImagesBuilderExtensions.AddSkiaSharpImageProcessor(x));

        var response = await UploadAsync(app, "platform", "admin", WebP());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("image/jpeg", (await JsonAsync(response))["contentType"].Text());
    }
}
