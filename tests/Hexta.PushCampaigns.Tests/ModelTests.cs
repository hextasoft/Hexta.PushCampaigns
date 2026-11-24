namespace Hexta.PushCampaigns.Tests;

public sealed class ModelTests
{
    [Fact]
    public void Factories_set_target_title_and_body()
    {
        var device = PushNotification.ToDevice("token-a", "Order ready", "Your order #1042 is packed");
        var devices = PushNotification.ToDevices(["a", "b"], "Offer");
        var topic = PushNotification.ToTopic("offers", body: "New arrivals");
        var condition = PushNotification.ToCondition("'offers' in topics");

        Assert.Equal("token-a", Assert.IsType<DeviceTarget>(device.Target).Token);
        Assert.Equal("Order ready", device.Title);
        Assert.Equal("Your order #1042 is packed", device.Body);
        Assert.Equal(["a", "b"], Assert.IsType<DeviceListTarget>(devices.Target).Tokens);
        Assert.Equal("offers", Assert.IsType<TopicTarget>(topic.Target).Name);
        Assert.Null(topic.Title);
        Assert.Equal("'offers' in topics", Assert.IsType<ConditionTarget>(condition.Target).Expression);
    }

    [Fact]
    public void Data_is_empty_by_default_and_never_null()
    {
        var notification = PushNotification.ToDevice("token-a", "Hi");

        Assert.Empty(notification.Data);
        Assert.Throws<ArgumentNullException>(() => notification with { Data = null! });
    }

    [Fact]
    public void Target_can_be_replaced_but_never_with_null()
    {
        var notification = PushNotification.ToDevice("token-a", "Hi");

        var moved = notification with { Target = PushTarget.Topic("news") };

        Assert.IsType<TopicTarget>(moved.Target);
        Assert.Equal("Hi", moved.Title);
        Assert.Throws<ArgumentNullException>(() => notification with { Target = null! });
        Assert.Throws<ArgumentNullException>(() => new PushNotification(null!));
    }

    [Fact]
    public void Null_arguments_throw()
    {
        Assert.Throws<ArgumentNullException>(() => PushNotification.ToDevice(null!));
        Assert.Throws<ArgumentNullException>(() => PushNotification.ToDevices(null!));
        Assert.Throws<ArgumentNullException>(() => PushNotification.ToTopic(null!));
        Assert.Throws<ArgumentNullException>(() => PushNotification.ToCondition(null!));
    }

    [Fact]
    public void Device_list_uses_a_list_as_given_and_materialises_other_sequences()
    {
        string[] tokens = ["a", "b"];
        var fromList = new DeviceListTarget(tokens);
        var fromSequence = new DeviceListTarget(tokens.Select(x => x));

        Assert.Same(tokens, fromList.Tokens);
        Assert.Equal(tokens, fromSequence.Tokens);
    }

    [Fact]
    public void ToString_never_reveals_tokens_topics_conditions_or_content()
    {
        var notification = PushNotification.ToDevices(["secret-token-1", "secret-token-2"], "Secret title", "Secret body") with
        {
            Data = new Dictionary<string, string> { ["secret-key"] = "secret-value" },
        };

        string[] texts =
        [
            notification.ToString(),
            PushNotification.ToDevice("secret-token").ToString(),
            PushTarget.Topic("secret-topic").ToString(),
            PushTarget.Condition("'secret' in topics").ToString(),
            PushDelivery.Success("secret-token", "id").ToString(),
            PushDelivery.Failure("secret-token", new PushError(PushErrorCategory.TokenNotRegistered, "Gone.")).ToString(),
        ];

        Assert.All(texts, text => Assert.DoesNotContain("secret", text, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("count: 2", notification.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PushErrorCategory.RateLimited, true)]
    [InlineData(PushErrorCategory.ProviderUnavailable, true)]
    [InlineData(PushErrorCategory.NetworkFailure, true)]
    [InlineData(PushErrorCategory.Timeout, true)]
    [InlineData(PushErrorCategory.Unknown, false)]
    [InlineData(PushErrorCategory.InvalidRequest, false)]
    [InlineData(PushErrorCategory.NotSupported, false)]
    [InlineData(PushErrorCategory.AuthenticationFailed, false)]
    [InlineData(PushErrorCategory.AuthorizationFailed, false)]
    [InlineData(PushErrorCategory.InvalidToken, false)]
    [InlineData(PushErrorCategory.TokenNotRegistered, false)]
    [InlineData(PushErrorCategory.ProviderRejected, false)]
    public void Error_is_retryable_by_default_only_for_temporary_categories(PushErrorCategory category, bool retryable)
    {
        Assert.Equal(retryable, new PushError(category, "Message.").IsRetryable);
    }

    [Fact]
    public void Error_defaults_can_be_overridden_by_the_provider()
    {
        var error = new PushError(PushErrorCategory.ProviderUnavailable, "Busy.")
        {
            ProviderCode = "Unavailable",
            IsRetryable = false,
            RetryAfter = TimeSpan.FromSeconds(5),
            ProviderRetried = true,
        };

        Assert.False(error.IsRetryable);
        Assert.True(error.ProviderRetried);
        Assert.Equal(TimeSpan.FromSeconds(5), error.RetryAfter);
        Assert.Equal("ProviderUnavailable (Unavailable): Busy.", error.ToString());
        Assert.Equal("Timeout: Slow.", new PushError(PushErrorCategory.Timeout, "Slow.").ToString());
        Assert.Throws<ArgumentException>(() => new PushError(PushErrorCategory.Unknown, " "));
    }

    [Theory]
    [InlineData(PushErrorCategory.TokenNotRegistered, true)]
    [InlineData(PushErrorCategory.InvalidToken, false)]
    [InlineData(PushErrorCategory.ProviderRejected, false)]
    [InlineData(PushErrorCategory.RateLimited, false)]
    public void Only_not_registered_tokens_should_be_removed(PushErrorCategory category, bool remove)
    {
        var delivery = PushDelivery.Failure("token", new PushError(category, "Failed."));

        Assert.Equal(remove, delivery.ShouldRemoveToken);
        Assert.False(delivery.Succeeded);
        Assert.False(PushDelivery.Success("token", "id").ShouldRemoveToken);
    }

    [Fact]
    public void Delivery_factories_reject_null()
    {
        Assert.Throws<ArgumentNullException>(() => PushDelivery.Success(null!, "id"));
        Assert.Throws<ArgumentNullException>(() => PushDelivery.Failure(null!, new PushError(PushErrorCategory.Unknown, "x")));
        Assert.Throws<ArgumentNullException>(() => PushDelivery.Failure("token", null!));
    }

    [Fact]
    public void Send_result_counts_deliveries_and_reports_the_first_error()
    {
        var gone = new PushError(PushErrorCategory.TokenNotRegistered, "Gone.");
        var busy = new PushError(PushErrorCategory.RateLimited, "Busy.");

        var result = PushSendResult.Create("Fake",
        [
            PushDelivery.Success("a", "1"),
            PushDelivery.Failure("b", gone),
            PushDelivery.Failure("c", busy),
        ]);

        Assert.Equal(1, result.SucceededCount);
        Assert.Equal(2, result.FailedCount);
        Assert.False(result.Succeeded);
        Assert.True(result.IsPartialFailure);
        Assert.Same(gone, result.Error);
        Assert.Equal("Fake: 1 succeeded, 2 failed", result.ToString());
    }

    [Fact]
    public void Send_result_succeeds_when_every_delivery_succeeds()
    {
        var result = PushSendResult.Create("Fake", [PushDelivery.Success("a", "1")]);

        Assert.True(result.Succeeded);
        Assert.False(result.IsPartialFailure);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Rejected_result_has_no_deliveries_and_the_rejection_as_error()
    {
        var invalid = new PushError(PushErrorCategory.InvalidRequest, "No content.");

        var result = PushSendResult.Rejected("Fake", invalid);

        Assert.Empty(result.Deliveries);
        Assert.False(result.Succeeded);
        Assert.Same(invalid, result.Error);
        Assert.Equal("Rejected by Fake: InvalidRequest", result.ToString());
        Assert.Throws<ArgumentNullException>(() => PushSendResult.Rejected("Fake", null!));
        Assert.Throws<ArgumentNullException>(() => PushSendResult.Create("Fake", [null!]));
    }

    [Fact]
    public void Batch_result_counts_notifications()
    {
        var ok = PushSendResult.Create("Fake", [PushDelivery.Success("a", "1")]);
        var rejected = PushSendResult.Rejected("Fake", new PushError(PushErrorCategory.InvalidRequest, "Bad."));

        var batch = PushBatchResult.Create([ok, rejected, ok]);

        Assert.Equal(2, batch.SucceededCount);
        Assert.Equal(1, batch.FailedCount);
        Assert.False(batch.Succeeded);
        Assert.Equal("2 succeeded, 1 failed", batch.ToString());
        Assert.True(PushBatchResult.Create([]).Succeeded);
        Assert.Throws<ArgumentNullException>(() => PushBatchResult.Create([null!]));
    }
}
