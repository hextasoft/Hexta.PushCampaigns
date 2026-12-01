using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.WebPush.Tests;

public sealed class RegistrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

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

    private static ServiceProvider Build(Action<WebPushProviderOptions> configure)
    {
        var services = new ServiceCollection();
        services.AddSingleton(NullLoggerFactory.Instance);
        services.AddPushCampaigns().AddWebPush(configure);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
    }

    private static void Valid(WebPushProviderOptions options)
    {
        options.Subject = "mailto:push@example.com";
        options.PublicKey = TestHost.Keys.PublicKey;
        options.PrivateKey = TestHost.Keys.PrivateKey;
    }

    private static async Task<string> FailureAsync(Action<WebPushProviderOptions> change)
    {
        await using var serviceProvider = Build(options =>
        {
            Valid(options);
            change(options);
        });
        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(serviceProvider));
        return error.Message;
    }

    [Fact]
    public async Task Valid_options_pass_start_up()
    {
        await using var serviceProvider = Build(Valid);

        await ValidateOnStartAsync(serviceProvider);
        Assert.NotNull(serviceProvider.GetRequiredService<IPushNotificationService>());
    }

    [Theory]
    [InlineData("https://shop.example.com/contact")]
    [InlineData("mailto:support@example.com")]
    public async Task Subject_may_be_mailto_or_https(string subject)
    {
        await using var serviceProvider = Build(options =>
        {
            Valid(options);
            options.Subject = subject;
        });

        await ValidateOnStartAsync(serviceProvider);
    }

    [Theory]
    [InlineData(null, "Subject is required")]
    [InlineData("support@example.com", "Subject must be")]
    [InlineData("http://shop.example.com", "Subject must be")]
    [InlineData("mailto:", "Subject must be")]
    public async Task Bad_subjects_fail_at_start_up(string? subject, string expected)
    {
        var message = await FailureAsync(options => options.Subject = subject);

        Assert.Contains(expected, message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_keys_fail_at_start_up()
    {
        var message = await FailureAsync(options => options.PrivateKey = null);

        Assert.Contains("PublicKey and PushCampaigns:WebPush:PrivateKey are required", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Keys_from_different_pairs_fail_at_start_up_without_printing_them()
    {
        var other = VapidKeyPair.Generate();

        var message = await FailureAsync(options => options.PrivateKey = other.PrivateKey);

        Assert.Contains("not a valid VAPID key pair", message, StringComparison.Ordinal);
        Assert.DoesNotContain(other.PrivateKey, message, StringComparison.Ordinal);
        Assert.DoesNotContain(TestHost.Keys.PublicKey, message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ttl")]
    [InlineData("topic")]
    [InlineData("concurrency")]
    [InlineData("hosts")]
    [InlineData("urgency")]
    public async Task Out_of_range_settings_fail_at_start_up(string setting)
    {
        var message = await FailureAsync(options =>
        {
            switch (setting)
            {
                case "ttl":
                    options.DefaultTimeToLive = TimeSpan.FromDays(29);
                    break;
                case "topic":
                    options.DefaultTopic = "this topic has spaces";
                    break;
                case "concurrency":
                    options.MaxConcurrentRequests = 0;
                    break;
                case "hosts":
                    options.AllowedEndpointHosts.Add("https://push.example.com/");
                    break;
                case "urgency":
                    options.DefaultUrgency = (WebPushUrgency)9;
                    break;
            }
        });

        Assert.Contains("PushCampaigns:WebPush:", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Options_bind_from_configuration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PushCampaigns:WebPush:Subject"] = "mailto:push@example.com",
                ["PushCampaigns:WebPush:PublicKey"] = TestHost.Keys.PublicKey,
                ["PushCampaigns:WebPush:PrivateKey"] = TestHost.Keys.PrivateKey,
                ["PushCampaigns:WebPush:DefaultTimeToLive"] = "1.00:00:00",
                ["PushCampaigns:WebPush:DefaultUrgency"] = "Low",
                ["PushCampaigns:WebPush:DefaultTopic"] = "offers",
                ["PushCampaigns:WebPush:MaxConcurrentRequests"] = "5",
                ["PushCampaigns:WebPush:AllowedEndpointHosts:0"] = "push.example.com",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton(NullLoggerFactory.Instance);
        services.AddPushCampaigns().AddWebPush(configuration.GetSection(WebPushProviderOptions.SectionName));
        await using var serviceProvider = services.BuildServiceProvider();

        await ValidateOnStartAsync(serviceProvider);
        var options = serviceProvider.GetRequiredService<IOptions<WebPushProviderOptions>>().Value;

        Assert.Equal(TimeSpan.FromDays(1), options.DefaultTimeToLive);
        Assert.Equal(WebPushUrgency.Low, options.DefaultUrgency);
        Assert.Equal("offers", options.DefaultTopic);
        Assert.Equal(5, options.MaxConcurrentRequests);
        Assert.Equal(["push.example.com"], options.AllowedEndpointHosts);
    }

    [Fact]
    public async Task A_second_provider_fails_at_start_up()
    {
        var services = new ServiceCollection();
        services.AddSingleton(NullLoggerFactory.Instance);
        services.AddPushCampaigns().AddWebPush(Valid).AddProvider<OtherProvider>();
        await using var serviceProvider = services.BuildServiceProvider();

        await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(serviceProvider));
    }

    [Fact]
    public async Task Adding_web_push_twice_is_harmless()
    {
        var services = new ServiceCollection();
        services.AddSingleton(NullLoggerFactory.Instance);
        services.AddPushCampaigns().AddWebPush(Valid).AddWebPush(_ => { });
        await using var serviceProvider = services.BuildServiceProvider();

        await ValidateOnStartAsync(serviceProvider);
        Assert.Single(serviceProvider.GetServices<IPushNotificationProvider>());
    }

    private sealed class OtherProvider : IPushNotificationProvider
    {
        public string Name => "Other";

        public PushProviderCapabilities Capabilities => PushProviderCapabilities.Devices;

        public int MaxDevicesPerRequest => 1;

        public Task<IReadOnlyList<PushDelivery>> SendAsync(PushNotification notification, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
