using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Tests;

/// <summary>Several providers in one container, each recipient sent through the provider it names (ADR 0014).</summary>
public sealed class RoutingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DeviceToken Phone(string token) => new(token, "Fake");

    private static DeviceToken Browser(string token) => new(token, "WebPush");

    private static (IPushNotificationService Service, FakeProvider Phones, BrowserProvider Browsers) Build(
        Action<PushCampaignsOptions>? configure = null,
        Action<PushCampaignsBuilder>? extra = null,
        ILoggerFactory? loggerFactory = null)
    {
        var phones = new FakeProvider();
        var browsers = new BrowserProvider();
        var service = TestServices.Service(
            phones,
            options =>
            {
                options.DefaultProvider = "Fake";
                configure?.Invoke(options);
            },
            loggerFactory,
            builder =>
            {
                builder.Services.AddSingleton(browsers);
                builder.AddProvider<BrowserProvider>();
                extra?.Invoke(builder);
            });
        return (service, phones, browsers);
    }

    private static PushNotification Offer(IEnumerable<DeviceToken> devices) =>
        new(PushTarget.RoutedDevices(devices)) { Title = "Diwali offer", Body = "20% off today" };

    // What the host runs at start-up for ValidateOnStart. .NET 11 replaced the synchronous validator with an async one.
    private static async Task ValidateOnStartAsync(IServiceProvider serviceProvider)
    {
#if NET11_0_OR_GREATER
        await serviceProvider.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(Ct);
#else
        serviceProvider.GetRequiredService<IStartupValidator>().Validate();
        await Task.CompletedTask;
#endif
    }

    private static ServiceCollection BaseServices()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        return services;
    }

    [Fact]
    public async Task Mixed_list_sends_each_token_through_its_provider_and_keeps_the_input_order()
    {
        var (service, phones, browsers) = Build();

        var result = await service.SendAsync(
            Offer([Phone("p1"), Browser("b1"), Phone("p2"), Browser("b2"), new DeviceToken("p3", null)]), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal("Fake, WebPush", result.Provider);
        Assert.Equal(["p1", "b1", "p2", "b2", "p3"], result.Deliveries.Select(x => x.Recipient));
        Assert.Equal(["message-p1", "browser-b1", "message-p2", "browser-b2", "message-p3"], result.Deliveries.Select(x => x.MessageId));
        Assert.Equal(["p1", "p2", "p3"], FakeProvider.RecipientsOf(Assert.Single(phones.Calls)));
        Assert.Equal(["b1", "b2"], FakeProvider.RecipientsOf(Assert.Single(browsers.Calls)));
        Assert.All(phones.Calls.Concat(browsers.Calls), call =>
        {
            Assert.Equal("Diwali offer", call.Title);
            Assert.Null(Assert.IsType<DeviceListTarget>(call.Target).Providers);
        });
    }

    [Fact]
    public async Task Unknown_provider_fails_only_its_recipients_with_a_clear_reason()
    {
        var (service, phones, browsers) = Build();

        var result = await service.SendAsync(
            Offer([Phone("p1"), new DeviceToken("secret-x1", "Huawei"), Browser("b1"), new DeviceToken("secret-x2", "Huawei")]), Ct);

        Assert.True(result.IsPartialFailure);
        Assert.Equal(["p1", "secret-x1", "b1", "secret-x2"], result.Deliveries.Select(x => x.Recipient));
        Assert.Equal([true, false, true, false], result.Deliveries.Select(x => x.Succeeded));
        var error = result.Deliveries[1].Error!;
        Assert.Equal(PushErrorCategory.NotSupported, error.Category);
        Assert.False(error.IsRetryable);
        Assert.False(result.Deliveries[1].ShouldRemoveToken);
        Assert.Contains("not registered", error.Message, StringComparison.Ordinal);
        Assert.Contains("Fake, WebPush", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", error.Message, StringComparison.Ordinal);
        Assert.Single(phones.Calls);
        Assert.Single(browsers.Calls);
    }

    [Fact]
    public async Task Single_device_naming_an_unknown_provider_fails_without_any_provider_call()
    {
        var (service, phones, browsers) = Build();

        var result = await service.SendAsync(
            new PushNotification(PushTarget.Device("token-a", "Huawei")) { Title = "Hi" }, Ct);

        Assert.False(result.Succeeded);
        Assert.Equal("none", result.Provider);
        var delivery = Assert.Single(result.Deliveries);
        Assert.Equal("token-a", delivery.Recipient);
        Assert.Equal(PushErrorCategory.NotSupported, delivery.Error!.Category);
        Assert.Equal(0, phones.CallCount);
        Assert.Equal(0, browsers.CallCount);
    }

    [Fact]
    public async Task Single_device_is_sent_through_the_provider_it_names()
    {
        var (service, phones, browsers) = Build();

        var result = await service.SendAsync(new PushNotification(PushTarget.Device("b1", "webpush")) { Title = "Hi" }, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal("WebPush", result.Provider);
        Assert.Equal("browser-b1", Assert.Single(result.Deliveries).MessageId);
        Assert.Equal(0, phones.CallCount);
        Assert.Equal("b1", Assert.IsType<DeviceTarget>(Assert.Single(browsers.Calls).Target).Token);
    }

    [Fact]
    public async Task Plain_tokens_topics_and_conditions_go_to_the_default_provider()
    {
        var (service, phones, browsers) = Build();

        var list = await service.SendAsync(PushNotification.ToDevices(["a", "b"], "Hi"), Ct);
        var device = await service.SendAsync(PushNotification.ToDevice("c", "Hi"), Ct);
        var topic = await service.SendAsync(PushNotification.ToTopic("offers", "Hi"), Ct);
        var condition = await service.SendAsync(PushNotification.ToCondition("'a' in topics", "Hi"), Ct);

        Assert.All([list, device, topic, condition], result => Assert.Equal("Fake", result.Provider));
        Assert.Equal(4, phones.CallCount);
        Assert.Equal(0, browsers.CallCount);
    }

    [Fact]
    public async Task Default_provider_is_matched_ignoring_case()
    {
        var (service, phones, browsers) = Build(options => options.DefaultProvider = "webPUSH");

        var result = await service.SendAsync(PushNotification.ToDevices(["b1", "b2"], "Hi"), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal("WebPush", result.Provider);
        Assert.Equal(0, phones.CallCount);
        Assert.Single(browsers.Calls);
    }

    [Fact]
    public async Task Target_the_default_provider_cannot_send_to_is_rejected()
    {
        var (service, _, browsers) = Build(options => options.DefaultProvider = "WebPush");

        var result = await service.SendAsync(PushNotification.ToTopic("offers", "Hi"), Ct);

        Assert.Equal(PushErrorCategory.NotSupported, result.Error!.Category);
        Assert.Contains("WebPush provider cannot send to a topic", result.Error.Message, StringComparison.Ordinal);
        Assert.Empty(result.Deliveries);
        Assert.Equal(0, browsers.CallCount);
    }

    [Fact]
    public async Task Routed_list_for_one_provider_is_chunked_by_that_providers_maximum()
    {
        var (service, phones, browsers) = Build(options => options.ChunkSize = 500);
        var tokens = TestServices.Tokens(250, "b-");

        var result = await service.SendAsync(Offer(tokens.Select(Browser)), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal("WebPush", result.Provider);
        Assert.Equal(tokens, result.Deliveries.Select(x => x.Recipient));
        Assert.Equal([50, 100, 100], browsers.Calls.Select(x => FakeProvider.RecipientsOf(x).Count).Order());
        Assert.Equal(0, phones.CallCount);
    }

    [Fact]
    public async Task Mixed_list_is_chunked_per_provider_and_results_stay_in_input_order()
    {
        var (service, phones, browsers) = Build(options => options.ChunkSize = 500);
        var devices = Enumerable.Range(0, 1200)
            .Select(index => index % 3 == 0 ? Browser($"b-{index:D5}") : Phone($"p-{index:D5}"))
            .ToList();

        var result = await service.SendAsync(Offer(devices), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(devices.Select(x => x.Token), result.Deliveries.Select(x => x.Recipient));
        Assert.All(result.Deliveries, delivery => Assert.Equal(
            delivery.Recipient.StartsWith("b-", StringComparison.Ordinal) ? "browser-" + delivery.Recipient : "message-" + delivery.Recipient,
            delivery.MessageId));

        // 800 phone tokens in calls of at most 500; 400 browser tokens in calls of at most 100.
        Assert.Equal([300, 500], phones.Calls.Select(x => FakeProvider.RecipientsOf(x).Count).Order());
        Assert.Equal([100, 100, 100, 100], browsers.Calls.Select(x => FakeProvider.RecipientsOf(x).Count));
        Assert.All(browsers.Calls, call => Assert.All(FakeProvider.RecipientsOf(call), token => Assert.StartsWith("b-", token, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Duplicates_are_removed_per_provider_and_invalid_tokens_fail_in_place()
    {
        var (service, phones, browsers) = Build();

        var result = await service.SendAsync(
            Offer([Phone("same"), Browser("same"), Phone("same"), Browser(" "), Phone("p2")]), Ct);

        Assert.Equal(["same", "same", " ", "p2"], result.Deliveries.Select(x => x.Recipient));
        Assert.Equal("message-same", result.Deliveries[0].MessageId);
        Assert.Equal("browser-same", result.Deliveries[1].MessageId);
        Assert.Equal(PushErrorCategory.InvalidToken, result.Deliveries[2].Error!.Category);
        Assert.Equal(["same", "p2"], FakeProvider.RecipientsOf(Assert.Single(phones.Calls)));
        Assert.Equal(["same"], FakeProvider.RecipientsOf(Assert.Single(browsers.Calls)));
    }

    [Fact]
    public async Task Provider_validator_fails_only_that_providers_recipients_in_a_mixed_send()
    {
        var (service, phones, browsers) = Build(extra: builder => builder.AddProviderValidator<BrowserProvider, WebLinksOnlyValidator>());
        var appLink = Offer([Phone("p1"), Browser("b1"), Phone("p2")]) with { Link = new Uri("myshop://orders/1042") };

        var result = await service.SendAsync(appLink, Ct);

        Assert.Equal(["p1", "b1", "p2"], result.Deliveries.Select(x => x.Recipient));
        Assert.True(result.Deliveries[0].Succeeded);
        Assert.Equal(PushErrorCategory.InvalidRequest, result.Deliveries[1].Error!.Category);
        Assert.Equal(WebLinksOnlyValidator.Message, result.Deliveries[1].Error!.Message);
        Assert.True(result.Deliveries[2].Succeeded);
        Assert.Single(phones.Calls);
        Assert.Equal(0, browsers.CallCount);
    }

    [Fact]
    public async Task Provider_validator_rejects_the_whole_notification_when_all_recipients_use_that_provider()
    {
        var (service, phones, browsers) = Build(extra: builder => builder.AddProviderValidator<BrowserProvider, WebLinksOnlyValidator>());
        var appLink = new PushNotification(PushTarget.Device("b1", "WebPush")) { Title = "Hi", Link = new Uri("myshop://orders/1042") };

        var toBrowser = await service.SendAsync(appLink, Ct);
        var toPhone = await service.SendAsync(appLink with { Target = PushTarget.Device("p1", "Fake") }, Ct);

        Assert.Equal("WebPush", toBrowser.Provider);
        Assert.Empty(toBrowser.Deliveries);
        Assert.Equal(WebLinksOnlyValidator.Message, toBrowser.Error!.Message);
        Assert.True(toPhone.Succeeded);
        Assert.Equal(0, browsers.CallCount);
        Assert.Single(phones.Calls);
    }

    [Fact]
    public async Task With_one_provider_a_provider_validator_works_like_a_global_one()
    {
        var provider = new FakeProvider();
        var service = TestServices.Service(provider, extra: builder => builder.AddProviderValidator<FakeProvider, WebLinksOnlyValidator>());

        var result = await service.SendAsync(PushNotification.ToDevices(["a", "b"], "Hi") with { Link = new Uri("myshop://x") }, Ct);

        Assert.Equal("Fake", result.Provider);
        Assert.Empty(result.Deliveries);
        Assert.Equal(WebLinksOnlyValidator.Message, result.Error!.Message);
        Assert.Equal(0, provider.CallCount);
    }

    [Fact]
    public async Task Shared_rules_reject_a_mixed_notification_before_any_provider_call()
    {
        var (service, phones, browsers) = Build();

        var empty = await service.SendAsync(new PushNotification(PushTarget.RoutedDevices([Phone("p1"), Browser("b1")])), Ct);
        var noDevices = await service.SendAsync(Offer([]), Ct);

        Assert.Equal(PushErrorCategory.InvalidRequest, empty.Error!.Category);
        Assert.Equal("Fake, WebPush", empty.Provider);
        Assert.Empty(empty.Deliveries);
        Assert.Equal(PushErrorCategory.InvalidRequest, noDevices.Error!.Category);
        Assert.Equal(0, phones.CallCount + browsers.CallCount);
    }

    [Fact]
    public async Task Provider_without_the_capability_fails_only_its_recipients()
    {
        var (service, phones, browsers) = Build();
        browsers.Capabilities = PushProviderCapabilities.Topics;

        var result = await service.SendAsync(Offer([Browser("b1"), Phone("p1")]), Ct);

        Assert.Equal(PushErrorCategory.NotSupported, result.Deliveries[0].Error!.Category);
        Assert.True(result.Deliveries[1].Succeeded);
        Assert.Equal(0, browsers.CallCount);
        Assert.Single(phones.Calls);
    }

    [Fact]
    public async Task Temporary_failures_are_retried_through_the_provider_that_had_them()
    {
        var (service, phones, browsers) = Build();
        browsers.Handler = (notification, call, _) => Task.FromResult(FakeProvider.Map(notification, token => call == 1
            ? PushDelivery.Failure(token, new PushError(PushErrorCategory.ProviderUnavailable, "Busy."))
            : PushDelivery.Success(token, "retried-" + token)));

        var result = await service.SendAsync(Offer([Browser("b1"), Phone("p1"), Browser("b2")]), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(["retried-b1", "message-p1", "retried-b2"], result.Deliveries.Select(x => x.MessageId));
        Assert.Equal(2, browsers.CallCount);
        Assert.Equal(1, phones.CallCount);
    }

    [Fact]
    public async Task Batch_of_phone_browser_mixed_and_topic_notifications_keeps_its_order()
    {
        var (service, phones, browsers) = Build();

        var batch = await service.SendBatchAsync(
            [
                PushNotification.ToDevices(["p1", "p2"], "Phones"),
                Offer([Browser("b1")]),
                Offer([Browser("b2"), Phone("p3"), new DeviceToken("x1", "Huawei")]),
                PushNotification.ToTopic("offers", "Topic"),
            ],
            Ct);

        Assert.Equal(4, batch.Results.Count);
        Assert.Equal(["Fake", "WebPush", "WebPush, Fake", "Fake"], batch.Results.Select(x => x.Provider));
        Assert.Equal(["p1", "p2"], batch.Results[0].Deliveries.Select(x => x.Recipient));
        Assert.Equal(["b1"], batch.Results[1].Deliveries.Select(x => x.Recipient));
        Assert.Equal(["b2", "p3", "x1"], batch.Results[2].Deliveries.Select(x => x.Recipient));
        Assert.True(batch.Results[2].IsPartialFailure);
        Assert.Equal(["offers"], batch.Results[3].Deliveries.Select(x => x.Recipient));
        Assert.Equal(3, batch.SucceededCount);
        Assert.Equal(1, batch.FailedCount);
        Assert.Equal(3, phones.CallCount);
        Assert.Equal(2, browsers.CallCount);
    }

    [Fact]
    public async Task Logs_of_a_mixed_send_never_contain_tokens_or_content()
    {
        var logs = new CapturingLoggerFactory();
        var (service, _, browsers) = Build(loggerFactory: logs, extra: builder => builder.AddProviderValidator<BrowserProvider, WebLinksOnlyValidator>());
        browsers.Handler = (notification, _, _) => Task.FromResult(FakeProvider.Map(notification, token =>
            PushDelivery.Failure(token, new PushError(PushErrorCategory.TokenNotRegistered, "Gone."))));

        await service.SendAsync(Offer([Phone("secret-p1"), Browser("secret-b1"), new DeviceToken("secret-x1", "Huawei")]) with { Title = "Secret title" }, Ct);
        await service.SendAsync(Offer([Phone("secret-p2"), Browser("secret-b2")]) with { Title = "Secret", Link = new Uri("myshop://secret") }, Ct);

        Assert.Contains(logs.Entries, entry => entry.Message.Contains("Fake, WebPush", StringComparison.Ordinal));
        Assert.All(logs.Entries, entry => Assert.DoesNotContain("secret", entry.Message, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Two_providers_with_a_default_pass_start_up_and_without_one_fail_with_guidance()
    {
        var services = BaseServices();
        services.AddPushCampaigns(options => options.DefaultProvider = "Fake").AddProvider<FakeProvider>().AddProvider<BrowserProvider>();
        services.AddSingleton(new FakeProvider());
        services.AddSingleton(new BrowserProvider());
        await using var withDefault = services.BuildServiceProvider();

        var missing = BaseServices();
        missing.AddPushCampaigns().AddProvider<FakeProvider>().AddProvider<BrowserProvider>();
        await using var withoutDefault = missing.BuildServiceProvider();

        await ValidateOnStartAsync(withDefault);
        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(withoutDefault));
        Assert.Contains("More than one push provider", error.Message, StringComparison.Ordinal);
        Assert.Contains("PushCampaigns:DefaultProvider", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Huawei", true)]
    [InlineData("Fake", false)]
    [InlineData("fake", false)]
    public async Task Default_provider_must_name_a_registered_provider_even_with_one(string defaultProvider, bool fails)
    {
        var services = BaseServices();
        services.AddSingleton(new FakeProvider());
        services.AddPushCampaigns(options => options.DefaultProvider = defaultProvider).AddProvider<FakeProvider>();
        await using var serviceProvider = services.BuildServiceProvider();

        if (!fails)
        {
            await ValidateOnStartAsync(serviceProvider);
            return;
        }

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(serviceProvider));
        Assert.Contains("PushCampaigns:DefaultProvider is \"Huawei\"", error.Message, StringComparison.Ordinal);
        Assert.Contains("registered: Fake", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_providers_with_the_same_name_fail_at_start_up()
    {
        var services = BaseServices();
        services.AddSingleton(new FakeProvider());
        services.AddPushCampaigns(options => options.DefaultProvider = "Fake").AddProvider<FakeProvider>().AddProvider<SameNameProvider>();
        await using var serviceProvider = services.BuildServiceProvider();

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(serviceProvider));

        Assert.Contains("More than one push provider has the name \"Fake\"", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Default_provider_binds_from_configuration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["PushCampaigns:DefaultProvider"] = "WebPush" })
            .Build();
        var services = BaseServices();
        services.AddSingleton(new FakeProvider());
        services.AddSingleton(new BrowserProvider());
        services.AddPushCampaigns(configuration.GetSection(PushCampaignsOptions.SectionName))
            .AddProvider<FakeProvider>()
            .AddProvider<BrowserProvider>();
        await using var serviceProvider = services.BuildServiceProvider();

        await ValidateOnStartAsync(serviceProvider);

        Assert.Equal("WebPush", serviceProvider.GetRequiredService<IOptions<PushCampaignsOptions>>().Value.DefaultProvider);
    }

    [Fact]
    public void Provider_validator_is_registered_once_and_not_as_a_global_rule()
    {
        var services = BaseServices();
        services.AddPushCampaigns()
            .AddProviderValidator<FakeProvider, WebLinksOnlyValidator>()
            .AddProviderValidator<FakeProvider, WebLinksOnlyValidator>();

        Assert.Single(services, x => x.ImplementationType == typeof(WebLinksOnlyValidator));
        Assert.DoesNotContain(services, x => x.ServiceType == typeof(IPushNotificationValidator));
    }

    [Fact]
    public void Routed_targets_keep_tokens_out_of_text_and_check_their_arguments()
    {
        var target = PushTarget.RoutedDevices([Phone("secret-1"), new DeviceToken("secret-2", null)]);

        Assert.Equal(["secret-1", "secret-2"], target.Tokens);
        Assert.Equal(new string?[] { "Fake", null }, target.Providers!);
        Assert.Null(PushTarget.Devices(["a"]).Providers);
        Assert.Null(PushTarget.Device("a").Provider);
        Assert.Equal("WebPush", PushTarget.Device("a", "WebPush").Provider);
        Assert.Equal("DeviceToken (Fake)", Phone("secret").ToString());
        Assert.Equal("DeviceToken", new DeviceToken("secret", null).ToString());
        Assert.DoesNotContain("secret", target.ToString(), StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>(() => PushTarget.RoutedDevices(null!));
        Assert.Throws<ArgumentNullException>(() => PushTarget.RoutedDevices([Phone("a"), null!]));
        Assert.Throws<ArgumentNullException>(() => new DeviceToken(null!, "Fake"));
        Assert.Throws<ArgumentNullException>(() => PushTarget.Device(null!, "Fake"));
    }

    /// <summary>A second provider, standing in for Web Push: devices only, at most 100 per call.</summary>
    internal sealed class BrowserProvider : IPushNotificationProvider
    {
        private readonly FakeProvider _inner = new() { MaxDevicesPerRequest = 100 };

        public string Name => "WebPush";

        public PushProviderCapabilities Capabilities { get; set; } =
            PushProviderCapabilities.Devices | PushProviderCapabilities.DeviceLists;

        public int MaxDevicesPerRequest => _inner.MaxDevicesPerRequest;

        public Func<PushNotification, int, CancellationToken, Task<IReadOnlyList<PushDelivery>>>? Handler
        {
            get => _inner.Handler;
            set => _inner.Handler = value;
        }

        public IEnumerable<PushNotification> Calls => _inner.Calls;

        public int CallCount => _inner.CallCount;

        public Task<IReadOnlyList<PushDelivery>> SendAsync(PushNotification notification, CancellationToken cancellationToken)
        {
            _inner.Handler ??= (message, _, _) => Task.FromResult(
                FakeProvider.Map(message, token => PushDelivery.Success(token, "browser-" + token)));
            return _inner.SendAsync(notification, cancellationToken);
        }
    }

    /// <summary>Browsers open https links only, like the Web Push package's own rule.</summary>
    internal sealed class WebLinksOnlyValidator : IPushNotificationValidator
    {
        public const string Message = "Browsers can only open https links.";

        public PushError? Validate(PushNotification notification) =>
            notification.Link is { } link && link.Scheme != Uri.UriSchemeHttps
                ? new PushError(PushErrorCategory.InvalidRequest, Message)
                : null;
    }

    private sealed class SameNameProvider : IPushNotificationProvider
    {
        public string Name => "fake";

        public PushProviderCapabilities Capabilities => PushProviderCapabilities.Devices;

        public int MaxDevicesPerRequest => 1;

        public Task<IReadOnlyList<PushDelivery>> SendAsync(PushNotification notification, CancellationToken cancellationToken) =>
            Task.FromResult(FakeProvider.SucceedAll(notification));
    }
}
