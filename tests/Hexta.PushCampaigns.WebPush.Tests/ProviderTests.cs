using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Hexta.PushCampaigns.WebPush.Tests;

public sealed class ProviderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Declares_devices_and_device_lists_only()
    {
        using var serviceProvider = TestHost.Build(new FakePushService());

        var provider = serviceProvider.GetRequiredService<IPushNotificationProvider>();

        Assert.Equal("WebPush", provider.Name);
        Assert.Equal(PushProviderCapabilities.Devices | PushProviderCapabilities.DeviceLists, provider.Capabilities);
        Assert.Equal(100, provider.MaxDevicesPerRequest);
    }

    [Fact]
    public async Task Sends_an_encrypted_post_with_the_web_push_headers()
    {
        using var browser = new TestBrowser();
        var pushService = new FakePushService();
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(
            PushNotification.ToDevice(browser.Token, "Order ready", "Your order #1042 is packed") with
            {
                TimeToLive = TimeSpan.FromHours(1),
                Priority = PushPriority.High,
                CollapseKey = "order-1042",
            },
            Ct);

        Assert.True(result.Succeeded);
        var delivery = Assert.Single(result.Deliveries);
        Assert.Equal(browser.Token, delivery.Recipient);
        Assert.Equal("https://fcm.googleapis.com/fcm/message/1", delivery.MessageId);

        var request = Assert.Single(pushService.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(browser.Subscription.Endpoint, request.Uri);
        Assert.Equal("3600", request.Headers["TTL"]);
        Assert.Equal("high", request.Headers["Urgency"]);
        Assert.Equal("order-1042", request.Headers["Topic"]);
        Assert.StartsWith("vapid t=", request.Headers["Authorization"], StringComparison.Ordinal);
        Assert.EndsWith(", k=" + TestHost.Keys.PublicKey, request.Headers["Authorization"], StringComparison.Ordinal);
        Assert.Equal("aes128gcm", request.ContentHeaders["Content-Encoding"]);
        Assert.Equal("application/octet-stream", request.ContentHeaders["Content-Type"]);

        using var payload = JsonDocument.Parse(browser.Decrypt(request.Body));
        Assert.Equal("Order ready", payload.RootElement.GetProperty("notification").GetProperty("title").GetString());
    }

    [Fact]
    public async Task Defaults_from_options_apply_when_the_notification_sets_nothing()
    {
        using var browser = new TestBrowser();
        var pushService = new FakePushService();
        await using var serviceProvider = TestHost.Build(pushService, options =>
        {
            options.DefaultTimeToLive = TimeSpan.FromDays(2);
            options.DefaultUrgency = WebPushUrgency.VeryLow;
            options.DefaultTopic = "offers";
        });
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        await push.SendAsync(PushNotification.ToDevice(browser.Token, "Weekend offer") with { CollapseKey = "not a valid topic!" }, Ct);

        var request = Assert.Single(pushService.Requests);
        Assert.Equal("172800", request.Headers["TTL"]);
        Assert.Equal("very-low", request.Headers["Urgency"]);
        Assert.Equal("offers", request.Headers["Topic"]);
    }

    [Fact]
    public async Task Without_defaults_there_is_no_urgency_or_topic_and_ttl_is_four_weeks()
    {
        using var browser = new TestBrowser();
        var pushService = new FakePushService();
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        await push.SendAsync(PushNotification.ToDevice(browser.Token, "Hi"), Ct);

        var request = Assert.Single(pushService.Requests);
        Assert.Equal("2419200", request.Headers["TTL"]);
        Assert.False(request.Headers.ContainsKey("Urgency"));
        Assert.False(request.Headers.ContainsKey("Topic"));
    }

    [Fact]
    public async Task A_list_is_sent_one_request_per_subscription_with_bounded_concurrency_and_results_in_order()
    {
        var browsers = Enumerable.Range(0, 30)
            .Select(index => new TestBrowser($"https://fcm.googleapis.com/fcm/send/subscription-{index}"))
            .ToList();
        var pushService = new FakePushService { Delay = TimeSpan.FromMilliseconds(20) };
        await using var serviceProvider = TestHost.Build(pushService, options => options.MaxConcurrentRequests = 4);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevices(browsers.Select(x => x.Token), "Weekend offer"), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(browsers.Select(x => x.Token), result.Deliveries.Select(x => x.Recipient));
        Assert.Equal(30, pushService.Requests.Count);
        Assert.InRange(pushService.MaxRunning, 2, 4);

        // Each browser can decrypt the request sent to it.
        foreach (var request in pushService.Requests)
        {
            var browser = browsers.Single(x => x.Subscription.Endpoint == request.Uri);
            Assert.Contains("Weekend offer", Encoding.UTF8.GetString(browser.Decrypt(request.Body)), StringComparison.Ordinal);
        }

        browsers.ForEach(x => x.Dispose());
    }

    [Fact]
    public async Task An_invalid_token_fails_alone_without_a_request()
    {
        using var browser = new TestBrowser();
        var pushService = new FakePushService();
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevices([browser.Token, "an-fcm-registration-token"], "Hi"), Ct);

        Assert.True(result.IsPartialFailure);
        var failed = result.Deliveries[1];
        Assert.Equal(PushErrorCategory.InvalidToken, failed.Error!.Category);
        Assert.Equal("InvalidSubscription", failed.Error.ProviderCode);
        Assert.False(failed.ShouldRemoveToken);
        Assert.Single(pushService.Requests);
    }

    [Fact]
    public async Task A_browser_key_that_is_not_on_the_curve_fails_as_an_invalid_token()
    {
        var offCurve = new byte[65];
        offCurve[0] = 0x04;
        var token = new WebPushSubscription(
            new Uri("https://fcm.googleapis.com/fcm/send/a"),
            Internal.Base64Url.Encode(offCurve),
            Internal.Base64Url.Encode(new byte[16])).ToToken();
        var pushService = new FakePushService();
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevice(token, "Hi"), Ct);

        Assert.Equal(PushErrorCategory.InvalidToken, result.Error!.Category);
        Assert.Empty(pushService.Requests);
    }

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/a", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/a", true)]
    [InlineData("https://wns2-pn1p.notify.windows.com/w/?token=a", true)]
    [InlineData("https://web.push.apple.com/a", true)]
    [InlineData("https://169.254.169.254/latest/meta-data", false)]
    [InlineData("https://internal.example.com/admin", false)]
    [InlineData("https://evilfcm.googleapis.com.example.com/a", false)]
    [InlineData("https://notfcm.googleapis.com/a", false)]
    public async Task Only_known_push_services_are_called_by_default(string endpoint, bool allowed)
    {
        using var browser = new TestBrowser(endpoint);
        var pushService = new FakePushService();
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevice(browser.Token, "Hi"), Ct);

        Assert.Equal(allowed, result.Succeeded);
        Assert.Equal(allowed ? 1 : 0, pushService.Requests.Count);
        if (!allowed)
        {
            Assert.Equal("EndpointNotAllowed", result.Error!.ProviderCode);
            Assert.Equal(PushErrorCategory.InvalidToken, result.Error.Category);
        }
    }

    [Fact]
    public async Task The_allowed_hosts_can_be_replaced()
    {
        using var own = new TestBrowser("https://push.example.com/send/a");
        using var google = new TestBrowser();
        var pushService = new FakePushService();
        await using var serviceProvider = TestHost.Build(pushService, options => options.AllowedEndpointHosts.Add("push.example.com"));
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevices([own.Token, google.Token], "Hi"), Ct);

        Assert.True(result.Deliveries[0].Succeeded);
        Assert.Equal("EndpointNotAllowed", result.Deliveries[1].Error!.ProviderCode);
    }

    [Fact]
    public async Task Topics_are_not_supported()
    {
        await using var serviceProvider = TestHost.Build(new FakePushService());
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToTopic("offers", "Hi"), Ct);

        Assert.Equal(PushErrorCategory.NotSupported, result.Error!.Category);
    }

    [Fact]
    public async Task A_too_large_message_is_rejected_before_any_request()
    {
        using var browser = new TestBrowser();
        var pushService = new FakePushService();
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevice(browser.Token, "Hi", new string('x', 4000)), Ct);

        Assert.Equal(PushErrorCategory.InvalidRequest, result.Error!.Category);
        Assert.Empty(pushService.Requests);
    }

    [Fact]
    public async Task Caller_cancellation_throws()
    {
        using var browser = new TestBrowser();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var pushService = new FakePushService { Delay = TimeSpan.FromSeconds(30) };
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        cancellation.CancelAfter(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            push.SendAsync(PushNotification.ToDevices([browser.Token, new TestBrowser().Token], "Hi"), cancellation.Token));
    }

    [Fact]
    public async Task Logs_never_contain_keys_subscriptions_or_content()
    {
        using var browser = new TestBrowser();
        var logs = new ListLoggerFactory();
        var pushService = new FakePushService { Respond = (_, _) => FakePushService.Status(HttpStatusCode.Gone) };
        await using var serviceProvider = TestHost.Build(pushService, logs: logs);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        await push.SendAsync(PushNotification.ToDevices([browser.Token, "bad-token"], "Secret title", "Secret body"), Ct);

        Assert.NotEmpty(logs.Messages);
        foreach (var message in logs.Messages)
        {
            Assert.DoesNotContain(TestHost.Keys.PrivateKey, message, StringComparison.Ordinal);
            Assert.DoesNotContain(browser.Subscription.Auth, message, StringComparison.Ordinal);
            Assert.DoesNotContain(browser.Subscription.P256dh, message, StringComparison.Ordinal);
            Assert.DoesNotContain("test-subscription-1", message, StringComparison.Ordinal);
            Assert.DoesNotContain("bad-token", message, StringComparison.Ordinal);
            Assert.DoesNotContain("Secret", message, StringComparison.Ordinal);
        }
    }
}
