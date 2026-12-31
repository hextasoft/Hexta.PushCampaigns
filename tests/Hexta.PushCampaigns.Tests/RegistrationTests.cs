using System.Diagnostics.Metrics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Tests;

public sealed class RegistrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ServiceCollection BaseServices()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        return services;
    }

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

    [Fact]
    public void Service_is_a_singleton_with_defaults()
    {
        using var serviceProvider = TestServices.Build(new FakeProvider());

        var first = serviceProvider.GetRequiredService<IPushNotificationService>();
        var second = serviceProvider.GetRequiredService<IPushNotificationService>();
        var options = serviceProvider.GetRequiredService<IOptions<PushCampaignsOptions>>().Value;

        Assert.Same(first, second);
        Assert.Equal(2, options.MaxConcurrency);
        Assert.Equal(250, options.ChunkSize);
        Assert.Equal(TimeSpan.FromSeconds(120), options.AttemptTimeout);
        Assert.Equal(2, options.Retry.MaxRetries);
        Assert.False(options.Retry.RetryOnTimeout);
    }

    [Fact]
    public async Task Calling_AddPushCampaigns_twice_registers_everything_once()
    {
        var services = BaseServices();
        services.AddPushCampaigns();
        services.AddPushCampaigns().AddProvider<FakeProvider>().AddProvider<FakeProvider>();

        Assert.Single(services, x => x.ServiceType == typeof(IPushNotificationService));
        Assert.Single(services, x => x.ServiceType == typeof(IPushNotificationProvider));
        Assert.Single(services, x => x.ServiceType == typeof(IValidateOptions<PushCampaignsOptions>));
        using var serviceProvider = services.BuildServiceProvider();
        await ValidateOnStartAsync(serviceProvider);
    }

    [Fact]
    public async Task Missing_provider_fails_at_start_up_with_a_clear_message()
    {
        var services = BaseServices();
        services.AddPushCampaigns();
        using var serviceProvider = services.BuildServiceProvider();

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(serviceProvider));

        Assert.Contains("No push provider is registered", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_provider_also_fails_on_first_use_without_a_host()
    {
        var services = BaseServices();
        services.AddPushCampaigns();
        using var serviceProvider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() => serviceProvider.GetRequiredService<IPushNotificationService>());
    }

    [Fact]
    public async Task Two_different_providers_fail_at_start_up()
    {
        var services = BaseServices();
        services.AddPushCampaigns().AddProvider<FakeProvider>().AddProvider<OtherProvider>();
        using var serviceProvider = services.BuildServiceProvider();

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(serviceProvider));

        Assert.Contains("More than one push provider", error.Message, StringComparison.Ordinal);
        Assert.Contains("OtherProvider", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("MaxConcurrency", 0)]
    [InlineData("MaxConcurrency", 65)]
    [InlineData("ChunkSize", 0)]
    [InlineData("MaxDevicesPerSend", 0)]
    [InlineData("MaxNotificationsPerBatch", 100_001)]
    [InlineData("Retry.MaxRetries", 11)]
    [InlineData("Retry.MaxRetries", -1)]
    public async Task Out_of_range_options_fail_at_start_up(string name, int value)
    {
        var services = BaseServices();
        services.AddPushCampaigns(options =>
        {
            switch (name)
            {
                case "MaxConcurrency": options.MaxConcurrency = value; break;
                case "ChunkSize": options.ChunkSize = value; break;
                case "MaxDevicesPerSend": options.MaxDevicesPerSend = value; break;
                case "MaxNotificationsPerBatch": options.MaxNotificationsPerBatch = value; break;
                default: options.Retry.MaxRetries = value; break;
            }
        }).AddProvider<FakeProvider>();
        using var serviceProvider = services.BuildServiceProvider();

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(serviceProvider));

        Assert.Contains($"PushCampaigns:{name}", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bad_timing_options_fail_at_start_up()
    {
        var services = BaseServices();
        services.AddPushCampaigns(options =>
        {
            options.AttemptTimeout = TimeSpan.FromMilliseconds(1);
            options.Retry.BaseDelay = TimeSpan.FromSeconds(10);
            options.Retry.MaxRetryDelay = TimeSpan.FromSeconds(5);
        }).AddProvider<FakeProvider>();
        using var serviceProvider = services.BuildServiceProvider();

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(serviceProvider));

        Assert.Contains("AttemptTimeout", error.Message, StringComparison.Ordinal);
        Assert.Contains("BaseDelay must not be longer", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Null_retry_options_fail_at_start_up()
    {
        var services = BaseServices();
        services.AddPushCampaigns(options => options.Retry = null!).AddProvider<FakeProvider>();
        using var serviceProvider = services.BuildServiceProvider();

        await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(serviceProvider));
    }

    [Fact]
    public async Task Options_bind_from_configuration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PushCampaigns:MaxConcurrency"] = "8",
                ["PushCampaigns:ChunkSize"] = "100",
                ["PushCampaigns:AttemptTimeout"] = "00:00:20",
                ["PushCampaigns:Retry:MaxRetries"] = "4",
                ["PushCampaigns:Retry:RetryOnTimeout"] = "true",
            })
            .Build();
        var services = BaseServices();
        services.AddPushCampaigns(configuration.GetSection(PushCampaignsOptions.SectionName)).AddProvider<FakeProvider>();
        using var serviceProvider = services.BuildServiceProvider();

        await ValidateOnStartAsync(serviceProvider);
        var options = serviceProvider.GetRequiredService<IOptions<PushCampaignsOptions>>().Value;

        Assert.Equal(8, options.MaxConcurrency);
        Assert.Equal(100, options.ChunkSize);
        Assert.Equal(TimeSpan.FromSeconds(20), options.AttemptTimeout);
        Assert.Equal(4, options.Retry.MaxRetries);
        Assert.True(options.Retry.RetryOnTimeout);
    }

    private static IConfiguration AppConfiguration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(x => x.Key, x => (string?)x.Value))
            .Build();

    [Fact]
    public void Without_a_section_the_applications_configuration_is_read()
    {
        var services = BaseServices();
        services.AddSingleton(AppConfiguration(("PushCampaigns:DefaultProvider", "Fake"), ("PushCampaigns:ChunkSize", "100")));
        services.AddPushCampaigns().AddProvider<FakeProvider>();
        using var serviceProvider = services.BuildServiceProvider();

        var options = serviceProvider.GetRequiredService<IOptions<PushCampaignsOptions>>().Value;

        Assert.Equal(("Fake", 100), (options.DefaultProvider, options.ChunkSize));
    }

    [Fact]
    public void Code_given_to_AddPushCampaigns_runs_after_the_configuration()
    {
        var services = BaseServices();
        services.AddSingleton(AppConfiguration(("PushCampaigns:ChunkSize", "100"), ("PushCampaigns:MaxConcurrency", "8")));
        services.AddPushCampaigns(x => x.ChunkSize = 50).AddProvider<FakeProvider>();
        using var serviceProvider = services.BuildServiceProvider();

        var options = serviceProvider.GetRequiredService<IOptions<PushCampaignsOptions>>().Value;

        Assert.Equal((50, 8), (options.ChunkSize, options.MaxConcurrency));
    }

    [Fact]
    public void A_section_given_in_is_the_only_one_read()
    {
        var services = BaseServices();
        var configuration = AppConfiguration(("PushCampaigns:ChunkSize", "100"), ("Other:MaxConcurrency", "8"));
        services.AddSingleton(configuration);
        services.AddPushCampaigns(configuration.GetSection("Other")).AddProvider<FakeProvider>();
        using var serviceProvider = services.BuildServiceProvider();

        var options = serviceProvider.GetRequiredService<IOptions<PushCampaignsOptions>>().Value;

        Assert.Equal((250, 8), (options.ChunkSize, options.MaxConcurrency));
    }

    [Fact]
    public void Without_any_configuration_the_defaults_stay()
    {
        var services = BaseServices();
        services.AddPushCampaigns().AddProvider<FakeProvider>();
        using var serviceProvider = services.BuildServiceProvider();

        Assert.Null(serviceProvider.GetRequiredService<IOptions<PushCampaignsOptions>>().Value.DefaultProvider);
    }

    [Fact]
    public void Null_arguments_throw()
    {
        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddPushCampaigns());
        Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddPushCampaigns((Action<PushCampaignsOptions>)null!));
        Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddPushCampaigns((IConfiguration)null!));
    }

    [Fact]
    public void Builder_exposes_the_service_collection()
    {
        var services = new ServiceCollection();

        Assert.Same(services, services.AddPushCampaigns().Services);
    }

    [Fact]
    public async Task Logs_never_contain_tokens_topics_or_content()
    {
        var logs = new CapturingLoggerFactory();
        var provider = new FakeProvider
        {
            Handler = (notification, call, _) => Task.FromResult(FakeProvider.Map(notification, token => call == 1
                ? PushDelivery.Failure(token, new PushError(PushErrorCategory.RateLimited, "Busy."))
                : PushDelivery.Failure(token, new PushError(PushErrorCategory.TokenNotRegistered, "Gone.")))),
        };
        var service = TestServices.Service(provider, loggerFactory: logs);
        var secret = PushNotification.ToDevices(["secret-token-1", "secret-token-2"], "Secret title", "Secret body") with
        {
            Data = new Dictionary<string, string> { ["secret-key"] = "secret-value" },
        };

        await service.SendAsync(secret, Ct);
        await service.SendAsync(PushNotification.ToTopic("secret-topic", "Secret title"), Ct);
        await service.SendAsync(PushNotification.ToDevice("secret-token", "Secret title") with { ImageUrl = new Uri("http://x") }, Ct);
        await service.SendBatchAsync([PushNotification.ToCondition("'secret' in topics", "Secret title")], Ct);

        Assert.NotEmpty(logs.Entries);
        Assert.Contains(logs.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("TokenNotRegistered: 2", StringComparison.Ordinal));
        Assert.All(logs.Entries, entry => Assert.DoesNotContain("secret", entry.Message, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Metrics_are_recorded_when_the_container_has_a_meter_factory()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddMetrics();
        services.AddSingleton(new FakeProvider
        {
            Handler = (notification, _, _) => Task.FromResult(FakeProvider.Map(notification, token => token == "b"
                ? PushDelivery.Failure(token, new PushError(PushErrorCategory.TokenNotRegistered, "Gone."))
                : PushDelivery.Success(token, "id"))),
        });
        services.AddPushCampaigns().AddProvider<FakeProvider>();
        await using var serviceProvider = services.BuildServiceProvider();
        var meterFactory = serviceProvider.GetRequiredService<IMeterFactory>();
        var recorded = new List<(string Instrument, double Value, string? Outcome)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == "Hexta.PushCampaigns" && instrument.Meter.Scope == meterFactory)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            recorded.Add((instrument.Name, value, OutcomeOf(tags))));
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            recorded.Add((instrument.Name, value, OutcomeOf(tags))));
        listener.Start();

        await serviceProvider.GetRequiredService<IPushNotificationService>()
            .SendAsync(PushNotification.ToDevices(["a", "b", "c"], "Hi"), Ct);

        Assert.Contains(("hexta.push.deliveries", 2d, "success"), recorded);
        Assert.Contains(("hexta.push.deliveries", 1d, "failure"), recorded);
        Assert.Contains(recorded, x => x.Instrument == "hexta.push.send.duration");
    }

    private static string? OutcomeOf(ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        foreach (var tag in tags)
        {
            if (tag.Key == "push.outcome")
            {
                return tag.Value as string;
            }
        }

        return null;
    }

    private sealed class OtherProvider : IPushNotificationProvider
    {
        public string Name => "Other";

        public PushProviderCapabilities Capabilities => PushProviderCapabilities.Devices;

        public int MaxDevicesPerRequest => 1;

        public Task<IReadOnlyList<PushDelivery>> SendAsync(PushNotification notification, CancellationToken cancellationToken) =>
            Task.FromResult(FakeProvider.SucceedAll(notification));
    }
}
