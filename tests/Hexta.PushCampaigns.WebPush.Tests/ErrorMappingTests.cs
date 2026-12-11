using System.Net;
using System.Net.Http.Headers;
using Hexta.PushCampaigns.WebPush.Internal;
using Microsoft.Extensions.DependencyInjection;

namespace Hexta.PushCampaigns.WebPush.Tests;

public sealed class ErrorMappingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(404, PushErrorCategory.TokenNotRegistered, "NotFound", false)]
    [InlineData(410, PushErrorCategory.TokenNotRegistered, "Gone", false)]
    [InlineData(413, PushErrorCategory.ProviderRejected, "PayloadTooLarge", false)]
    [InlineData(429, PushErrorCategory.RateLimited, "TooManyRequests", true)]
    [InlineData(400, PushErrorCategory.ProviderRejected, "BadRequest", false)]
    [InlineData(401, PushErrorCategory.AuthenticationFailed, "Unauthorized", false)]
    [InlineData(403, PushErrorCategory.TokenNotRegistered, "Forbidden", false)]
    [InlineData(500, PushErrorCategory.ProviderUnavailable, "Http500", true)]
    [InlineData(502, PushErrorCategory.ProviderUnavailable, "Http502", true)]
    [InlineData(503, PushErrorCategory.ProviderUnavailable, "Http503", true)]
    [InlineData(422, PushErrorCategory.ProviderRejected, "Http422", false)]
    [InlineData(302, PushErrorCategory.Unknown, "Http302", false)]
    public void Maps_status_codes(int status, PushErrorCategory category, string code, bool retryable)
    {
        var error = WebPushErrorMapper.FromStatus(status, retryAfter: null);

        Assert.Equal(category, error.Category);
        Assert.Equal(code, error.ProviderCode);
        Assert.Equal(retryable, error.IsRetryable);
        Assert.False(error.ProviderRetried);
    }

    [Theory]
    [InlineData(HttpStatusCode.Gone, true)]
    [InlineData(HttpStatusCode.NotFound, true)]
    [InlineData(HttpStatusCode.Forbidden, false)] // our keys haven't worked at this push service yet: kept
    [InlineData(HttpStatusCode.Unauthorized, false)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, false)]
    public async Task Only_expired_subscriptions_are_flagged_for_removal(HttpStatusCode status, bool remove)
    {
        using var browser = new TestBrowser();
        var pushService = new FakePushService { Respond = (_, _) => FakePushService.Status(status) };
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevice(browser.Token, "Hi"), Ct);

        var delivery = Assert.Single(result.Deliveries);
        Assert.False(delivery.Succeeded);
        Assert.Equal(remove, delivery.ShouldRemoveToken);
        Assert.Single(pushService.Requests); // not retried
        Assert.DoesNotContain("endpoint echoed", delivery.Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_error_is_retried_by_the_core_and_then_succeeds()
    {
        using var browser = new TestBrowser();
        var pushService = new FakePushService
        {
            Respond = (_, call) => call == 1 ? FakePushService.Status(HttpStatusCode.ServiceUnavailable) : FakePushService.Created(call),
        };
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevice(browser.Token, "Hi"), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(2, pushService.Requests.Count);
    }

    [Fact]
    public async Task Retry_after_in_seconds_is_reported_and_a_long_wait_is_left_to_the_caller()
    {
        using var browser = new TestBrowser();
        var pushService = new FakePushService
        {
            Respond = (_, _) =>
            {
                var response = FakePushService.Status(HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(120));
                return response;
            },
        };
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevice(browser.Token, "Hi"), Ct);

        var error = Assert.Single(result.Deliveries).Error!;
        Assert.Equal(PushErrorCategory.RateLimited, error.Category);
        Assert.Equal(TimeSpan.FromSeconds(120), error.RetryAfter);
        Assert.True(error.IsRetryable);
        Assert.Single(pushService.Requests); // 120 s is over MaxRetryDelay (30 s): no in-process wait
    }

    [Fact]
    public async Task Retry_after_as_a_date_is_measured_from_now()
    {
        var now = new DateTimeOffset(2026, 12, 1, 6, 0, 0, TimeSpan.Zero);
        using var browser = new TestBrowser();
        var pushService = new FakePushService
        {
            Respond = (_, _) =>
            {
                var response = FakePushService.Status(HttpStatusCode.ServiceUnavailable);
                response.Headers.RetryAfter = new RetryConditionHeaderValue(now.AddMinutes(5));
                return response;
            },
        };
        await using var serviceProvider = TestHost.Build(pushService, timeProvider: new ManualTimeProvider(now));
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevice(browser.Token, "Hi"), Ct);

        Assert.Equal(TimeSpan.FromMinutes(5), Assert.Single(result.Deliveries).Error!.RetryAfter);
    }

    [Fact]
    public async Task A_network_failure_is_reported_and_retried()
    {
        using var browser = new TestBrowser();
        var pushService = new FakePushService { Throw = _ => new HttpRequestException("connection refused to endpoint") };
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevice(browser.Token, "Hi"), Ct);

        var error = Assert.Single(result.Deliveries).Error!;
        Assert.Equal(PushErrorCategory.NetworkFailure, error.Category);
        Assert.DoesNotContain("endpoint", error.Message, StringComparison.Ordinal);
        Assert.Equal(3, pushService.Requests.Count); // first try + MaxRetries (2)
    }

    [Fact]
    public async Task An_http_client_timeout_is_a_timeout_not_a_cancellation()
    {
        using var browser = new TestBrowser();
        var pushService = new FakePushService { Throw = _ => new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout") };
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevice(browser.Token, "Hi"), Ct);

        Assert.Equal(PushErrorCategory.Timeout, Assert.Single(result.Deliveries).Error!.Category);
        Assert.Single(pushService.Requests); // timeouts are not retried by default
    }

    [Fact]
    public async Task Rate_limiting_without_retry_after_waits_60_seconds()
    {
        using var browser = new TestBrowser();
        var pushService = new FakePushService { Respond = (_, _) => FakePushService.Status(HttpStatusCode.TooManyRequests) };
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevice(browser.Token, "Hi"), Ct);

        var error = Assert.Single(result.Deliveries).Error!;
        Assert.Equal(PushErrorCategory.RateLimited, error.Category);
        Assert.Equal(TimeSpan.FromSeconds(60), error.RetryAfter);
        Assert.True(error.IsRetryable);
        Assert.Single(pushService.Requests); // 60 s is over MaxRetryDelay (30 s): handed back to the caller
    }

    [Fact]
    public async Task A_403_for_one_subscription_among_others_flags_only_that_one_for_removal()
    {
        var browsers = Enumerable.Range(0, 3)
            .Select(index => new TestBrowser($"https://fcm.googleapis.com/fcm/send/subscription-{index}"))
            .ToList();
        var pushService = new FakePushService
        {
            Respond = (request, call) => request.Uri.AbsolutePath.EndsWith("-1", StringComparison.Ordinal)
                ? Forbidden("the key in the authorization header does not correspond to the sender used to subscribe this user.")
                : FakePushService.Created(call),
        };
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevices(browsers.Select(x => x.Token), "Hi"), Ct);

        Assert.True(result.Deliveries[0].Succeeded);
        Assert.True(result.Deliveries[2].Succeeded);
        var refused = result.Deliveries[1];
        Assert.Equal(PushErrorCategory.TokenNotRegistered, refused.Error!.Category);
        Assert.Equal("Forbidden", refused.Error.ProviderCode);
        Assert.True(refused.ShouldRemoveToken);
        browsers.ForEach(x => x.Dispose());
    }

    [Fact]
    public async Task A_single_403_flags_the_subscription_for_removal_once_our_keys_have_worked_at_that_push_service()
    {
        using var working = new TestBrowser("https://fcm.googleapis.com/fcm/send/working");
        using var stale = new TestBrowser("https://fcm.googleapis.com/fcm/send/stale");
        var pushService = new FakePushService
        {
            Respond = (request, call) => request.Uri.AbsolutePath.EndsWith("stale", StringComparison.Ordinal)
                ? Forbidden("VapidPkHashMismatch")
                : FakePushService.Created(call),
        };
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        Assert.True((await push.SendAsync(PushNotification.ToDevice(working.Token, "Hi"), Ct)).Succeeded);
        var result = await push.SendAsync(PushNotification.ToDevice(stale.Token, "Hi"), Ct);

        var refused = Assert.Single(result.Deliveries);
        Assert.Equal(PushErrorCategory.TokenNotRegistered, refused.Error!.Category);
        Assert.True(refused.ShouldRemoveToken);
    }

    [Fact]
    public async Task A_single_403_before_our_keys_have_worked_at_that_push_service_keeps_the_subscription()
    {
        using var browser = new TestBrowser();
        var logs = new ListLoggerFactory();
        var pushService = new FakePushService { Respond = (_, _) => Forbidden("VapidPkHashMismatch") };
        await using var serviceProvider = TestHost.Build(pushService, logs: logs);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevice(browser.Token, "Hi"), Ct);

        var refused = Assert.Single(result.Deliveries);
        Assert.Equal(PushErrorCategory.AuthenticationFailed, refused.Error!.Category);
        Assert.False(refused.ShouldRemoveToken);
        Assert.False(refused.Error.IsRetryable);
        var warning = Assert.Single(logs.Messages, x => x.Contains("before this server's VAPID keys had worked", StringComparison.Ordinal));
        Assert.DoesNotContain(TestHost.Keys.PrivateKey, warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task After_a_key_change_one_browser_per_send_keeps_every_subscription()
    {
        // Campaigns send one notification per person, so each call has one browser: the all-refused guard can't see
        // that everyone is refused. Every browser subscribed with the old keys answers 403.
        var browsers = Enumerable.Range(0, 5)
            .Select(index => new TestBrowser($"https://fcm.googleapis.com/fcm/send/subscription-{index}"))
            .ToList();
        var pushService = new FakePushService { Respond = (_, _) => Forbidden("the key in the authorization header does not correspond to the sender used to subscribe this user.") };
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var batch = await push.SendBatchAsync([.. browsers.Select(x => PushNotification.ToDevice(x.Token, "Hi"))], Ct);

        Assert.Equal(5, batch.Results.Count);
        Assert.All(batch.Results, result => Assert.All(result.Deliveries, delivery =>
        {
            Assert.Equal(PushErrorCategory.AuthenticationFailed, delivery.Error!.Category);
            Assert.False(delivery.ShouldRemoveToken);
        }));
        browsers.ForEach(x => x.Dispose());
    }

    [Fact]
    public async Task Keys_working_at_one_push_service_do_not_count_for_another()
    {
        using var chrome = new TestBrowser("https://fcm.googleapis.com/fcm/send/chrome");
        using var safari = new TestBrowser("https://web.push.apple.com/safari");
        var pushService = new FakePushService
        {
            Respond = (request, call) => request.Uri.Host == "web.push.apple.com" ? Forbidden("refused") : FakePushService.Created(call),
        };
        await using var serviceProvider = TestHost.Build(pushService);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        Assert.True((await push.SendAsync(PushNotification.ToDevice(chrome.Token, "Hi"), Ct)).Succeeded);
        var result = await push.SendAsync(PushNotification.ToDevice(safari.Token, "Hi"), Ct);

        Assert.False(Assert.Single(result.Deliveries).ShouldRemoveToken);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized)]
    public async Task When_every_recipient_of_a_call_is_refused_the_keys_are_blamed_and_subscriptions_kept(
        HttpStatusCode first, HttpStatusCode others)
    {
        var browsers = Enumerable.Range(0, 4)
            .Select(index => new TestBrowser($"https://fcm.googleapis.com/fcm/send/subscription-{index}"))
            .ToList();
        var logs = new ListLoggerFactory();
        var pushService = new FakePushService
        {
            Respond = (request, _) => request.Uri.AbsolutePath.EndsWith("-0", StringComparison.Ordinal)
                ? FakePushService.Status(first)
                : FakePushService.Status(others),
        };
        await using var serviceProvider = TestHost.Build(pushService, logs: logs);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevices(browsers.Select(x => x.Token), "Hi"), Ct);

        Assert.All(result.Deliveries, delivery =>
        {
            Assert.Equal(PushErrorCategory.AuthenticationFailed, delivery.Error!.Category);
            Assert.False(delivery.ShouldRemoveToken);
        });
        var warning = Assert.Single(logs.Messages, x => x.Contains("refused the VAPID authorization for all", StringComparison.Ordinal));
        Assert.Contains("4 recipients", warning, StringComparison.Ordinal);
        Assert.DoesNotContain(TestHost.Keys.PrivateKey, warning, StringComparison.Ordinal);
        Assert.DoesNotContain(TestHost.Keys.PublicKey, warning, StringComparison.Ordinal);
        browsers.ForEach(x => x.Dispose());
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, """{"reason":"BadJwtToken"}""")]
    [InlineData(HttpStatusCode.Forbidden, """{"reason":"ExpiredJwtToken"}""")]
    [InlineData(HttpStatusCode.Unauthorized, "invalid JWT provided")]
    public async Task An_answer_that_names_the_jwt_keeps_the_subscription_with_one_warning(HttpStatusCode status, string answer)
    {
        var browsers = Enumerable.Range(0, 2)
            .Select(index => new TestBrowser($"https://web.push.apple.com/subscription-{index}"))
            .ToList();
        var logs = new ListLoggerFactory();
        var pushService = new FakePushService
        {
            // The first subscription succeeds, so the all-refused guard does not apply; the answer alone decides.
            Respond = (request, call) => request.Uri.AbsolutePath.EndsWith("-1", StringComparison.Ordinal)
                ? new HttpResponseMessage(status) { Content = new StringContent(answer) }
                : FakePushService.Created(call),
        };
        await using var serviceProvider = TestHost.Build(pushService, logs: logs);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevices(browsers.Select(x => x.Token), "Hi"), Ct);

        Assert.True(result.Deliveries[0].Succeeded);
        var refused = result.Deliveries[1];
        Assert.Equal(PushErrorCategory.AuthenticationFailed, refused.Error!.Category);
        Assert.False(refused.ShouldRemoveToken);
        Assert.DoesNotContain("Jwt", refused.Error.Message, StringComparison.Ordinal);
        var warning = Assert.Single(logs.Messages, x => x.Contains("VAPID token is invalid", StringComparison.Ordinal));
        Assert.DoesNotContain(answer, warning, StringComparison.Ordinal);
        browsers.ForEach(x => x.Dispose());
    }

    private static HttpResponseMessage Forbidden(string answer) =>
        new(HttpStatusCode.Forbidden) { Content = new StringContent(answer) };
}
