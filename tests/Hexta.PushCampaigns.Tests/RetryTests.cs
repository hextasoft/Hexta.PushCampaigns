using System.Diagnostics;

namespace Hexta.PushCampaigns.Tests;

public sealed class RetryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PushError RateLimited(TimeSpan? retryAfter = null) =>
        new(PushErrorCategory.RateLimited, "Too many requests.") { RetryAfter = retryAfter };

    [Fact]
    public async Task Only_failed_recipients_are_sent_again()
    {
        var provider = new FakeProvider
        {
            Handler = (notification, call, _) => Task.FromResult(FakeProvider.Map(notification, token =>
                call == 1 && token is "b" or "d"
                    ? PushDelivery.Failure(token, RateLimited())
                    : PushDelivery.Success(token, $"id-{call}"))),
        };

        var result = await TestServices.Service(provider).SendAsync(PushNotification.ToDevices(["a", "b", "c", "d"], "Hi"), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(2, provider.CallCount);
        Assert.Equal(["b", "d"], FakeProvider.RecipientsOf(provider.Calls.Last()));
        Assert.Equal(["id-1", "id-2", "id-1", "id-2"], result.Deliveries.Select(x => x.MessageId));
        Assert.Equal(["a", "b", "c", "d"], result.Deliveries.Select(x => x.Recipient));
    }

    [Fact]
    public async Task Topic_send_is_retried_after_a_temporary_failure()
    {
        var provider = new FakeProvider
        {
            Handler = (notification, call, _) => Task.FromResult(call == 1
                ? FakeProvider.Map(notification, topic => PushDelivery.Failure(topic, new PushError(PushErrorCategory.ProviderUnavailable, "Busy.")))
                : FakeProvider.SucceedAll(notification)),
        };

        var result = await TestServices.Service(provider).SendAsync(PushNotification.ToTopic("news", "Hi"), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(2, provider.CallCount);
        Assert.IsType<TopicTarget>(provider.Calls.Last().Target);
    }

    [Fact]
    public async Task Retries_stop_after_MaxRetries_and_the_last_error_is_returned()
    {
        var provider = new FakeProvider { Handler = AlwaysFail(new PushError(PushErrorCategory.NetworkFailure, "Unreachable.")) };

        var result = await TestServices.Service(provider, options => options.Retry.MaxRetries = 3)
            .SendAsync(PushNotification.ToDevice("a", "Hi"), Ct);

        Assert.Equal(4, provider.CallCount);
        Assert.Equal(PushErrorCategory.NetworkFailure, result.Error!.Category);
        Assert.True(result.Error.IsRetryable);
    }

    [Fact]
    public async Task MaxRetries_zero_turns_retrying_off()
    {
        var provider = new FakeProvider { Handler = AlwaysFail(RateLimited()) };

        await TestServices.Service(provider, options => options.Retry.MaxRetries = 0)
            .SendAsync(PushNotification.ToDevice("a", "Hi"), Ct);

        Assert.Equal(1, provider.CallCount);
    }

    [Theory]
    [InlineData(PushErrorCategory.TokenNotRegistered)]
    [InlineData(PushErrorCategory.InvalidToken)]
    [InlineData(PushErrorCategory.ProviderRejected)]
    [InlineData(PushErrorCategory.AuthenticationFailed)]
    [InlineData(PushErrorCategory.Unknown)]
    public async Task Permanent_failures_are_not_retried(PushErrorCategory category)
    {
        var provider = new FakeProvider { Handler = AlwaysFail(new PushError(category, "No.")) };

        await TestServices.Service(provider).SendAsync(PushNotification.ToDevice("a", "Hi"), Ct);

        Assert.Equal(1, provider.CallCount);
    }

    [Fact]
    public async Task Failures_the_provider_already_retried_are_not_retried_again()
    {
        var provider = new FakeProvider
        {
            Handler = AlwaysFail(new PushError(PushErrorCategory.ProviderUnavailable, "Busy.") { ProviderRetried = true }),
        };

        var result = await TestServices.Service(provider).SendAsync(PushNotification.ToDevice("a", "Hi"), Ct);

        Assert.Equal(1, provider.CallCount);
        Assert.True(result.Error!.IsRetryable);
    }

    [Fact]
    public async Task Provider_can_mark_an_error_not_retryable()
    {
        var provider = new FakeProvider
        {
            Handler = AlwaysFail(new PushError(PushErrorCategory.RateLimited, "Daily quota used.") { IsRetryable = false }),
        };

        await TestServices.Service(provider).SendAsync(PushNotification.ToDevice("a", "Hi"), Ct);

        Assert.Equal(1, provider.CallCount);
    }

    [Fact]
    public async Task Retry_after_is_honoured()
    {
        var provider = new FakeProvider
        {
            Handler = (notification, call, _) => Task.FromResult(call == 1
                ? FakeProvider.Map(notification, token => PushDelivery.Failure(token, RateLimited(TimeSpan.FromMilliseconds(300))))
                : FakeProvider.SucceedAll(notification)),
        };
        var stopwatch = Stopwatch.StartNew();

        var result = await TestServices.Service(provider).SendAsync(PushNotification.ToDevice("a", "Hi"), Ct);

        Assert.True(result.Succeeded);
        Assert.True(stopwatch.Elapsed >= TimeSpan.FromMilliseconds(250), $"Waited only {stopwatch.Elapsed}.");
    }

    [Fact]
    public async Task Retry_after_longer_than_MaxRetryDelay_is_returned_to_the_caller_instead_of_waited()
    {
        var provider = new FakeProvider { Handler = AlwaysFail(RateLimited(TimeSpan.FromMinutes(1))) };

        var result = await TestServices.Service(provider).SendAsync(PushNotification.ToDevice("a", "Hi"), Ct);

        Assert.Equal(1, provider.CallCount);
        Assert.True(result.Error!.IsRetryable);
        Assert.Equal(TimeSpan.FromMinutes(1), result.Error.RetryAfter);
    }

    [Fact]
    public async Task Backoff_waits_grow_but_never_exceed_MaxRetryDelay()
    {
        var provider = new FakeProvider { Handler = AlwaysFail(RateLimited()) };
        var stopwatch = Stopwatch.StartNew();

        await TestServices.Service(provider, options =>
        {
            options.Retry.MaxRetries = 5;
            options.Retry.BaseDelay = TimeSpan.FromMilliseconds(40);
            options.Retry.MaxRetryDelay = TimeSpan.FromMilliseconds(50);
        }).SendAsync(PushNotification.ToDevice("a", "Hi"), Ct);

        Assert.Equal(6, provider.CallCount);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Took {stopwatch.Elapsed}.");
    }

    [Fact]
    public async Task Timed_out_attempts_become_timeout_results_and_are_not_retried_by_default()
    {
        var provider = new FakeProvider { Handler = Hang };

        var result = await TestServices.Service(provider, options => options.AttemptTimeout = TimeSpan.FromMilliseconds(100))
            .SendAsync(PushNotification.ToDevices(["a", "b"], "Hi"), Ct);

        Assert.Equal(1, provider.CallCount);
        Assert.All(result.Deliveries, delivery => Assert.Equal(PushErrorCategory.Timeout, delivery.Error!.Category));
        Assert.True(result.Error!.IsRetryable);
    }

    [Fact]
    public async Task Timed_out_attempts_are_retried_when_RetryOnTimeout_is_on()
    {
        var provider = new FakeProvider
        {
            Handler = (notification, call, token) => call == 1 ? Hang(notification, call, token) : Task.FromResult(FakeProvider.SucceedAll(notification)),
        };

        var result = await TestServices.Service(provider, options =>
        {
            options.AttemptTimeout = TimeSpan.FromMilliseconds(100);
            options.Retry.RetryOnTimeout = true;
        }).SendAsync(PushNotification.ToDevice("a", "Hi"), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(2, provider.CallCount);
    }

    [Fact]
    public async Task Cancelling_while_waiting_to_retry_stops_at_once()
    {
        var firstCall = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new FakeProvider
        {
            Handler = (notification, _, _) =>
            {
                firstCall.TrySetResult();
                return Task.FromResult(FakeProvider.Map(notification, token => PushDelivery.Failure(token, RateLimited(TimeSpan.FromSeconds(20)))));
            },
        };
        var service = TestServices.Service(provider, options => options.Retry.MaxRetryDelay = TimeSpan.FromSeconds(30));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var stopwatch = Stopwatch.StartNew();

        var send = service.SendAsync(PushNotification.ToDevice("a", "Hi"), cancellation.Token);
        await firstCall.Task;
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => send);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5));
        Assert.Equal(1, provider.CallCount);
    }

    private static Func<PushNotification, int, CancellationToken, Task<IReadOnlyList<PushDelivery>>> AlwaysFail(PushError error) =>
        (notification, _, _) => Task.FromResult(FakeProvider.Map(notification, token => PushDelivery.Failure(token, error)));

    private static async Task<IReadOnlyList<PushDelivery>> Hang(PushNotification notification, int call, CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        return FakeProvider.SucceedAll(notification);
    }
}
