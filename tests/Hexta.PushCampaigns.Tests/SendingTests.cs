namespace Hexta.PushCampaigns.Tests;

public sealed class SendingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Single_device_send_returns_the_provider_message_id()
    {
        var provider = new FakeProvider();

        var result = await TestServices.Service(provider).SendAsync(PushNotification.ToDevice("token-a", "Hi"), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal("Fake", result.Provider);
        var delivery = Assert.Single(result.Deliveries);
        Assert.Equal("token-a", delivery.Recipient);
        Assert.Equal("message-token-a", delivery.MessageId);
        Assert.IsType<DeviceTarget>(Assert.Single(provider.Calls).Target);
    }

    [Fact]
    public async Task Topic_and_condition_sends_have_one_delivery_each()
    {
        var provider = new FakeProvider();
        var service = TestServices.Service(provider);

        var topic = await service.SendAsync(PushNotification.ToTopic("offers", "Hi"), Ct);
        var condition = await service.SendAsync(PushNotification.ToCondition("'a' in topics", "Hi"), Ct);

        Assert.Equal("offers", Assert.Single(topic.Deliveries).Recipient);
        Assert.Equal("'a' in topics", Assert.Single(condition.Deliveries).Recipient);
    }

    [Fact]
    public async Task Long_lists_are_split_into_chunks_of_the_default_size_in_order()
    {
        var provider = new FakeProvider();
        var tokens = TestServices.Tokens(1200);

        var result = await TestServices.Service(provider).SendAsync(PushNotification.ToDevices(tokens, "Offer"), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(1200, result.SucceededCount);
        Assert.Equal(tokens, result.Deliveries.Select(x => x.Recipient));
        // Default chunk 250 (ADR 0010): 4 full chunks and the 200 left over.
        Assert.Equal([200, 250, 250, 250, 250], provider.Calls.Select(x => FakeProvider.RecipientsOf(x).Count).Order());
        Assert.All(provider.Calls, call => Assert.Equal("Offer", call.Title));
    }

    [Fact]
    public async Task Chunk_size_option_and_provider_maximum_both_limit_a_chunk()
    {
        var bySmallOption = new FakeProvider();
        await TestServices.Service(bySmallOption, options => options.ChunkSize = 100)
            .SendAsync(PushNotification.ToDevices(TestServices.Tokens(250), "Hi"), Ct);

        var bySmallProvider = new FakeProvider { MaxDevicesPerRequest = 50 };
        await TestServices.Service(bySmallProvider, options => options.ChunkSize = 100)
            .SendAsync(PushNotification.ToDevices(TestServices.Tokens(120), "Hi"), Ct);

        Assert.Equal([50, 100, 100], bySmallOption.Calls.Select(x => FakeProvider.RecipientsOf(x).Count).Order());
        Assert.Equal([20, 50, 50], bySmallProvider.Calls.Select(x => FakeProvider.RecipientsOf(x).Count).Order());
    }

    [Fact]
    public async Task Lists_are_sent_one_device_at_a_time_when_the_provider_has_no_multicast()
    {
        var provider = new FakeProvider { Capabilities = PushProviderCapabilities.Devices };

        var result = await TestServices.Service(provider).SendAsync(PushNotification.ToDevices(["a", "b", "c"], "Hi"), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(3, provider.CallCount);
        Assert.All(provider.Calls, call => Assert.IsType<DeviceTarget>(call.Target));
        Assert.Equal(["a", "b", "c"], result.Deliveries.Select(x => x.Recipient));
    }

    [Fact]
    public async Task A_single_device_is_sent_as_a_list_of_one_when_the_provider_only_has_multicast()
    {
        var provider = new FakeProvider { Capabilities = PushProviderCapabilities.DeviceLists };

        var result = await TestServices.Service(provider).SendAsync(PushNotification.ToDevice("a", "Hi"), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(["a"], Assert.IsType<DeviceListTarget>(Assert.Single(provider.Calls).Target).Tokens);
    }

    [Fact]
    public async Task Partial_failures_are_reported_per_recipient()
    {
        var provider = new FakeProvider
        {
            Handler = (notification, _, _) => Task.FromResult(FakeProvider.Map(notification, token => token.EndsWith('3')
                ? PushDelivery.Failure(token, new PushError(PushErrorCategory.TokenNotRegistered, "Gone."))
                : PushDelivery.Success(token, "id"))),
        };

        var result = await TestServices.Service(provider).SendAsync(PushNotification.ToDevices(TestServices.Tokens(20), "Hi"), Ct);

        Assert.True(result.IsPartialFailure);
        Assert.Equal(2, result.FailedCount);
        Assert.Equal(["token-00003", "token-00013"], result.Deliveries.Where(x => x.ShouldRemoveToken).Select(x => x.Recipient));
        Assert.Equal(PushErrorCategory.TokenNotRegistered, result.Error!.Category);
    }

    [Fact]
    public async Task Concurrent_provider_calls_never_exceed_MaxConcurrency()
    {
        var provider = new FakeProvider { Handler = DelayedSuccess };

        await TestServices.Service(provider, options => { options.MaxConcurrency = 3; options.ChunkSize = 10; })
            .SendAsync(PushNotification.ToDevices(TestServices.Tokens(200), "Hi"), Ct);

        Assert.Equal(20, provider.CallCount);
        Assert.Equal(3, provider.MaxInFlight);
    }

    [Fact]
    public async Task Default_concurrency_is_two()
    {
        var provider = new FakeProvider { Handler = DelayedSuccess };

        await TestServices.Service(provider, options => options.ChunkSize = 10)
            .SendAsync(PushNotification.ToDevices(TestServices.Tokens(100), "Hi"), Ct);

        Assert.Equal(2, provider.MaxInFlight);
    }

    [Fact]
    public async Task A_batch_of_lists_shares_one_concurrency_limit()
    {
        var provider = new FakeProvider { Handler = DelayedSuccess };
        var service = TestServices.Service(provider, options => { options.MaxConcurrency = 2; options.ChunkSize = 5; });
        var notifications = Enumerable.Range(0, 6)
            .Select(index => PushNotification.ToDevices(TestServices.Tokens(20, $"n{index}-"), "Hi"))
            .ToList();

        var batch = await service.SendBatchAsync(notifications, Ct);

        Assert.True(batch.Succeeded);
        Assert.Equal(24, provider.CallCount);
        Assert.Equal(2, provider.MaxInFlight);
    }

    [Fact]
    public async Task Many_concurrent_callers_share_the_service_safely()
    {
        var provider = new FakeProvider { Handler = DelayedSuccess };
        var service = TestServices.Service(provider, options => options.ChunkSize = 7);

        var results = await Task.WhenAll(Enumerable.Range(0, 50).Select(index =>
            service.SendAsync(PushNotification.ToDevices(TestServices.Tokens(30, $"caller{index}-"), "Hi"), Ct)));

        Assert.All(results, result => Assert.Equal(30, result.SucceededCount));
        Assert.Equal(50 * 5, provider.CallCount);
        for (var index = 0; index < results.Length; index++)
        {
            Assert.All(results[index].Deliveries, delivery => Assert.StartsWith($"caller{index}-", delivery.Recipient, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Batch_results_keep_input_order_and_one_failure_does_not_stop_the_rest()
    {
        var provider = new FakeProvider { Handler = DelayedSuccess };
        var service = TestServices.Service(provider);
        PushNotification[] notifications =
        [
            PushNotification.ToDevice("a", "One"),
            PushNotification.ToDevice("b"),
            PushNotification.ToTopic("news", "Three"),
        ];

        var batch = await service.SendBatchAsync(notifications, Ct);

        Assert.Equal(3, batch.Results.Count);
        Assert.Equal("a", batch.Results[0].Deliveries[0].Recipient);
        Assert.Equal(PushErrorCategory.InvalidRequest, batch.Results[1].Error!.Category);
        Assert.Equal("news", batch.Results[2].Deliveries[0].Recipient);
        Assert.Equal(2, batch.SucceededCount);
        Assert.Equal(1, batch.FailedCount);
    }

    [Fact]
    public async Task Batch_arguments_are_checked()
    {
        var service = TestServices.Service(new FakeProvider(), options => options.MaxNotificationsPerBatch = 2);
        var hi = PushNotification.ToDevice("a", "Hi");

        await Assert.ThrowsAsync<ArgumentNullException>(() => service.SendBatchAsync(null!, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SendBatchAsync([hi, null!], Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SendBatchAsync([hi, hi, hi], Ct));
        Assert.Empty((await service.SendBatchAsync([], Ct)).Results);
    }

    [Fact]
    public async Task Null_notification_throws()
    {
        var service = TestServices.Service(new FakeProvider());

        await Assert.ThrowsAsync<ArgumentNullException>(() => service.SendAsync(null!, Ct));
    }

    [Fact]
    public async Task Provider_returning_the_wrong_number_of_results_is_a_bug_and_throws()
    {
        var provider = new FakeProvider
        {
            Handler = (_, _, _) => Task.FromResult<IReadOnlyList<PushDelivery>>([]),
        };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TestServices.Service(provider).SendAsync(PushNotification.ToDevices(["a", "b"], "Hi"), Ct));

        Assert.Contains("returned 0 results for 2 recipients", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unexpected_provider_exceptions_propagate_and_stop_the_other_chunks()
    {
        var provider = new FakeProvider
        {
            Handler = async (notification, call, token) =>
            {
                if (call == 1)
                {
                    throw new InvalidDataException("Unexpected response.");
                }

                await Task.Delay(TimeSpan.FromSeconds(30), token);
                return FakeProvider.SucceedAll(notification);
            },
        };
        var service = TestServices.Service(provider, options => options.ChunkSize = 1);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            service.SendAsync(PushNotification.ToDevices(["a", "b", "c", "d"], "Hi"), Ct));
    }

    [Fact]
    public async Task Cancelled_before_sending_throws_without_calling_the_provider()
    {
        var provider = new FakeProvider();
        var service = TestServices.Service(provider);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SendAsync(PushNotification.ToDevice("a", "Hi"), cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SendBatchAsync([PushNotification.ToDevice("a", "Hi")], cancelled.Token));
        Assert.Equal(0, provider.CallCount);
    }

    [Fact]
    public async Task Cancelling_during_a_send_throws_promptly()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new FakeProvider
        {
            Handler = async (notification, _, token) =>
            {
                started.TrySetResult();
                await Task.Delay(TimeSpan.FromMinutes(1), token);
                return FakeProvider.SucceedAll(notification);
            },
        };
        var service = TestServices.Service(provider, options => options.ChunkSize = 10);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var send = service.SendAsync(PushNotification.ToDevices(TestServices.Tokens(100), "Hi"), cancellation.Token);
        await started.Task;
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => send);
    }

    [Fact]
    public async Task Cancelling_a_batch_under_load_throws_and_leaves_no_call_running()
    {
        var provider = new FakeProvider
        {
            Handler = async (notification, _, token) =>
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20), token);
                return FakeProvider.SucceedAll(notification);
            },
        };
        var service = TestServices.Service(provider, options => options.MaxConcurrency = 8);
        var notifications = Enumerable.Range(0, 500).Select(index => PushNotification.ToDevice($"t{index}", "Hi")).ToList();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cancellation.CancelAfter(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SendBatchAsync(notifications, cancellation.Token));

        var callsAfterCancel = provider.CallCount;
        await Task.Delay(100, Ct);
        Assert.Equal(callsAfterCancel, provider.CallCount);
        Assert.True(callsAfterCancel < 500);
    }

    private static async Task<IReadOnlyList<PushDelivery>> DelayedSuccess(
        PushNotification notification, int call, CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(15), cancellationToken);
        return FakeProvider.SucceedAll(notification);
    }
}
