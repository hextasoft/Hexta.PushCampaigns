namespace Hexta.PushCampaigns.Tests;

public sealed class ValidationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<PushSendResult> SendAsync(PushNotification notification, FakeProvider? provider = null)
    {
        provider ??= new FakeProvider();
        return await TestServices.Service(provider).SendAsync(notification, Ct);
    }

    private static async Task AssertRejectedAsync(PushNotification notification, string messagePart)
    {
        var provider = new FakeProvider();

        var result = await SendAsync(notification, provider);

        Assert.False(result.Succeeded);
        Assert.Empty(result.Deliveries);
        Assert.Equal(PushErrorCategory.InvalidRequest, result.Error!.Category);
        Assert.Contains(messagePart, result.Error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, provider.CallCount);
    }

    [Fact]
    public Task Notification_without_any_content_is_rejected() =>
        AssertRejectedAsync(PushNotification.ToDevice("token"), "no title, body, image or data");

    [Fact]
    public async Task Data_only_notification_is_sent()
    {
        var result = await SendAsync(PushNotification.ToDevice("token") with
        {
            Data = new Dictionary<string, string> { ["type"] = "sync" },
        });

        Assert.True(result.Succeeded);
    }

    [Fact]
    public Task Empty_data_key_is_rejected() =>
        AssertRejectedAsync(
            PushNotification.ToDevice("token", "Hi") with { Data = new Dictionary<string, string> { [" "] = "x" } },
            "data key is empty");

    [Fact]
    public Task Null_data_value_is_rejected() =>
        AssertRejectedAsync(
            PushNotification.ToDevice("token", "Hi") with { Data = new Dictionary<string, string> { ["key"] = null! } },
            "data value is null");

    [Fact]
    public Task Link_data_key_is_reserved_when_link_is_set() =>
        AssertRejectedAsync(
            PushNotification.ToDevice("token", "Hi") with
            {
                Link = new Uri("myapp://orders/1042"),
                Data = new Dictionary<string, string> { ["link"] = "myapp://other" },
            },
            "\"link\" is reserved");

    [Fact]
    public async Task Link_data_key_is_allowed_without_link()
    {
        var result = await SendAsync(PushNotification.ToDevice("token", "Hi") with
        {
            Data = new Dictionary<string, string> { ["link"] = "myapp://orders/1042" },
        });

        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData("http://cdn.example.com/a.png")]
    [InlineData("ftp://cdn.example.com/a.png")]
    public Task Image_must_be_https(string url) =>
        AssertRejectedAsync(PushNotification.ToDevice("token", "Hi") with { ImageUrl = new Uri(url) }, "image URL");

    [Fact]
    public Task Relative_image_is_rejected() =>
        AssertRejectedAsync(
            PushNotification.ToDevice("token", "Hi") with { ImageUrl = new Uri("/a.png", UriKind.Relative) },
            "image URL");

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,hello")]
    [InlineData("file:///c:/secret.txt")]
    [InlineData("http://example.com/orders")]
    public Task Unsafe_links_are_rejected(string link) =>
        AssertRejectedAsync(PushNotification.ToDevice("token", "Hi") with { Link = new Uri(link) }, "link must be");

    [Theory]
    [InlineData("https://example.com/orders/1042")]
    [InlineData("myapp://orders/1042")]
    [InlineData("http://localhost:5000/orders")]
    public async Task Safe_links_are_accepted(string link)
    {
        var result = await SendAsync(PushNotification.ToDevice("token", "Hi") with { Link = new Uri(link) });

        Assert.True(result.Succeeded);
    }

    [Fact]
    public Task Negative_time_to_live_is_rejected() =>
        AssertRejectedAsync(
            PushNotification.ToDevice("token", "Hi") with { TimeToLive = TimeSpan.FromSeconds(-1) },
            "time to live");

    [Fact]
    public Task Undefined_priority_is_rejected() =>
        AssertRejectedAsync(
            PushNotification.ToDevice("token", "Hi") with { Priority = (PushPriority)7 },
            "priority");

    [Fact]
    public Task Blank_sound_is_rejected() =>
        AssertRejectedAsync(PushNotification.ToDevice("token", "Hi") with { Sound = " " }, "sound");

    [Fact]
    public Task Blank_collapse_key_is_rejected() =>
        AssertRejectedAsync(PushNotification.ToDevice("token", "Hi") with { CollapseKey = "" }, "collapse key");

    [Theory]
    [InlineData("red")]
    [InlineData("#12345")]
    [InlineData("#12345G")]
    public Task Android_colour_must_be_hex(string color) =>
        AssertRejectedAsync(
            PushNotification.ToDevice("token", "Hi") with { Android = new AndroidPushOptions { Color = color } },
            "colour");

    [Fact]
    public Task Negative_apple_badge_is_rejected() =>
        AssertRejectedAsync(
            PushNotification.ToDevice("token", "Hi") with { Apple = new ApplePushOptions { Badge = -1 } },
            "badge");

    [Fact]
    public Task Web_icon_must_be_https() =>
        AssertRejectedAsync(
            PushNotification.ToDevice("token", "Hi") with { Web = new WebPushOptions { Icon = new Uri("http://example.com/i.png") } },
            "web icon");

    [Fact]
    public Task Web_badge_must_be_https() =>
        AssertRejectedAsync(
            PushNotification.ToDevice("token", "Hi") with { Web = new WebPushOptions { Badge = new Uri("http://example.com/b.png") } },
            "web badge");

    [Fact]
    public async Task Valid_platform_options_are_accepted()
    {
        var result = await SendAsync(PushNotification.ToDevice("token", "Invoice paid") with
        {
            Priority = PushPriority.High,
            TimeToLive = TimeSpan.FromHours(1),
            Sound = "default",
            CollapseKey = "invoice-1042",
            ImageUrl = new Uri("https://cdn.example.com/invoice.png"),
            Android = new AndroidPushOptions { ChannelId = "payments", Color = "#1A2b3C", Tag = "t", Icon = "ic", ClickAction = "OPEN" },
            Apple = new ApplePushOptions { Badge = 0, Category = "c", ThreadId = "t", ContentAvailable = true, MutableContent = true },
            Web = new WebPushOptions
            {
                Icon = new Uri("https://cdn.example.com/i.png"),
                Badge = new Uri("https://cdn.example.com/b.png"),
                RequireInteraction = true,
            },
        });

        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("two words")]
    public Task Bad_topic_name_is_rejected(string topic) =>
        AssertRejectedAsync(PushNotification.ToTopic(topic, "Hi"), "topic name");

    [Fact]
    public Task Empty_condition_is_rejected() =>
        AssertRejectedAsync(PushNotification.ToCondition(" ", "Hi"), "condition is empty");

    [Fact]
    public Task Empty_device_list_is_rejected() =>
        AssertRejectedAsync(PushNotification.ToDevices([], "Hi"), "device list is empty");

    [Fact]
    public async Task Device_list_over_the_limit_is_rejected()
    {
        var provider = new FakeProvider();
        var service = TestServices.Service(provider, options => options.MaxDevicesPerSend = 10);

        var result = await service.SendAsync(PushNotification.ToDevices(TestServices.Tokens(11), "Hi"), Ct);

        Assert.Equal(PushErrorCategory.InvalidRequest, result.Error!.Category);
        Assert.Contains("MaxDevicesPerSend", result.Error.Message, StringComparison.Ordinal);
        Assert.Equal(0, provider.CallCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("has space")]
    [InlineData("tab\there")]
    public async Task Bad_single_token_fails_its_delivery_without_calling_the_provider(string token)
    {
        var provider = new FakeProvider();

        var result = await SendAsync(PushNotification.ToDevice(token, "Hi"), provider);

        var delivery = Assert.Single(result.Deliveries);
        Assert.Equal(PushErrorCategory.InvalidToken, delivery.Error!.Category);
        Assert.False(delivery.ShouldRemoveToken);
        Assert.Equal(0, provider.CallCount);
    }

    [Fact]
    public async Task Overlong_token_is_invalid()
    {
        var result = await SendAsync(PushNotification.ToDevice(new string('a', 4097), "Hi"));

        Assert.Equal(PushErrorCategory.InvalidToken, result.Deliveries[0].Error!.Category);
    }

    [Fact]
    public async Task Bad_tokens_in_a_list_fail_alone_and_the_rest_are_sent()
    {
        var provider = new FakeProvider();

        var result = await SendAsync(PushNotification.ToDevices(["good-1", "", "good-2", "bad token", null!], "Hi"), provider);

        Assert.Equal(5, result.Deliveries.Count);
        Assert.Equal(["good-1", "", "good-2", "bad token", ""], result.Deliveries.Select(x => x.Recipient));
        Assert.True(result.Deliveries[0].Succeeded);
        Assert.Equal(PushErrorCategory.InvalidToken, result.Deliveries[1].Error!.Category);
        Assert.True(result.Deliveries[2].Succeeded);
        Assert.Equal(PushErrorCategory.InvalidToken, result.Deliveries[3].Error!.Category);
        Assert.Equal(PushErrorCategory.InvalidToken, result.Deliveries[4].Error!.Category);
        Assert.True(result.IsPartialFailure);
        var sent = Assert.Single(provider.Calls);
        Assert.Equal(["good-1", "good-2"], FakeProvider.RecipientsOf(sent));
    }

    [Fact]
    public async Task Duplicate_tokens_are_sent_once_and_reported_once()
    {
        var provider = new FakeProvider();

        var result = await SendAsync(PushNotification.ToDevices(["a", "b", "a", "c", "b"], "Hi"), provider);

        Assert.Equal(["a", "b", "c"], result.Deliveries.Select(x => x.Recipient));
        Assert.Equal(["a", "b", "c"], FakeProvider.RecipientsOf(Assert.Single(provider.Calls)));
        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task Custom_validators_run_after_the_built_in_rules()
    {
        var provider = new FakeProvider();
        var service = TestServices.Service(provider, extra: builder => builder.AddValidator<NoShoutingValidator>().AddValidator<NoShoutingValidator>());

        var rejected = await service.SendAsync(PushNotification.ToDevice("token", "HELLO"), Ct);
        var accepted = await service.SendAsync(PushNotification.ToDevice("token", "Hello"), Ct);

        Assert.Equal("Titles must not be all capitals.", rejected.Error!.Message);
        Assert.True(accepted.Succeeded);
        Assert.Equal(1, provider.CallCount);
    }

    [Fact]
    public async Task Unsupported_targets_are_reported_without_calling_the_provider()
    {
        var provider = new FakeProvider { Capabilities = PushProviderCapabilities.Devices };
        var service = TestServices.Service(provider);

        var topic = await service.SendAsync(PushNotification.ToTopic("news", "Hi"), Ct);
        var condition = await service.SendAsync(PushNotification.ToCondition("'a' in topics", "Hi"), Ct);

        Assert.Equal(PushErrorCategory.NotSupported, topic.Error!.Category);
        Assert.Equal(PushErrorCategory.NotSupported, condition.Error!.Category);
        Assert.Equal(0, provider.CallCount);
    }

    [Fact]
    public async Task Devices_are_not_supported_by_a_topic_only_provider()
    {
        var provider = new FakeProvider { Capabilities = PushProviderCapabilities.Topics };

        var result = await SendAsync(PushNotification.ToDevice("token", "Hi"), provider);

        Assert.Equal(PushErrorCategory.NotSupported, result.Error!.Category);
    }

    private sealed class NoShoutingValidator : IPushNotificationValidator
    {
        public PushError? Validate(PushNotification notification) =>
            notification.Title is { Length: > 0 } title && string.Equals(title, title.ToUpperInvariant(), StringComparison.Ordinal)
                ? new PushError(PushErrorCategory.InvalidRequest, "Titles must not be all capitals.")
                : null;
    }
}
