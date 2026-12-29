using Hexta.PushCampaigns.Campaigns.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Campaigns.Tests;

public sealed class ConfigurationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IReadOnlyList<string> Problems(Action<CampaignOptions> change)
    {
        var options = Harness.TestOptions();
        change(options);
        var result = new CampaignOptionsValidator().Validate(null, options);
        return result.Failed ? [.. result.Failures!] : [];
    }

    private static void AssertProblem(string expected, Action<CampaignOptions> change) =>
        Assert.Contains(Problems(change), x => x.Contains(expected, StringComparison.Ordinal));

    [Fact]
    public void Defaults_need_only_the_open_token_key()
    {
        var failures = new CampaignOptionsValidator().Validate(null, new CampaignOptions()).Failures!;
        Assert.Contains("Endpoints.OpenTokenKey", Assert.Single(failures), StringComparison.Ordinal);
        Assert.False(new CampaignOptionsValidator().Validate(null, new CampaignOptions { Endpoints = { OpenTokenKey = Harness.TestKey } }).Failed);
        Assert.Empty(Problems(_ => { }));
    }

    [Theory]
    [InlineData("http://app.example.com")]
    [InlineData("/business")]
    [InlineData("https://app.example.com/?x=1")]
    public void Link_base_url_must_be_an_https_address(string value) =>
        AssertProblem("LinkBaseUrl", x => x.LinkBaseUrl = value);

    [Fact]
    public void Open_token_key_is_never_in_a_message()
    {
        var problems = Problems(x =>
        {
            x.Endpoints.OpenTokenKey = "short-secret-value";
            x.Endpoints.OpenTokenDays = 0;
        });
        Assert.Equal(2, problems.Count);
        Assert.DoesNotContain(problems, x => x.Contains("short-secret-value", StringComparison.Ordinal));
    }

    [Fact]
    public void Dispatcher_and_link_keys_are_checked()
    {
        var problems = Problems(x =>
        {
            x.Dispatcher.IntervalSeconds = 1;
            x.Dispatcher.LeaseSeconds = 10;
            x.Dispatcher.RetryMinutes = 1441;
            x.Links.Add(new LinkOptions { Key = "https://x", Label = "X", Path = "/x" });
        });
        Assert.Equal(4, problems.Count);
    }

    [Fact]
    public void Dispatcher_and_endpoint_defaults()
    {
        var options = new CampaignOptions();
        Assert.Equal((60, 600, 60), (options.Dispatcher.IntervalSeconds, options.Dispatcher.LeaseSeconds, options.Dispatcher.RetryMinutes));
        Assert.Equal(30, options.Endpoints.OpenTokenDays);
        Assert.Null(options.Endpoints.DevicePolicy);
        Assert.Equal(1024 * 1024, options.Image.MaxBytes);
    }

    [Fact]
    public void Defaults_match_the_design()
    {
        var options = new CampaignOptions();
        Assert.Equal("Asia/Kolkata", options.TimeZone);
        Assert.Equal(("21:00", "09:00"), (options.QuietHours.From, options.QuietHours.To));
        Assert.Equal(2, options.WeeklyCap);
        Assert.Equal("en", options.DefaultLanguage);
        Assert.Equal("en", Assert.Single(options.EffectiveLanguages).Code);
        Assert.Equal(3, options.Senders.Tenant.WeeklyCapPerTenant);
        Assert.True(options.Senders.Tenant.RequireOptIn);
        Assert.False(options.Senders.Platform.RequireOptIn);
        Assert.Equal([PushDeviceKind.Browser], options.Senders.DevicesFor(PushSenderKind.Tenant));
        Assert.Equal(3, options.Senders.DevicesFor(PushSenderKind.Platform).Count);
        Assert.Equal("offers", options.Channel.AndroidChannelId);
    }

    [Fact]
    public void Providers_bind_by_device_kind_and_must_name_a_provider()
    {
        using var provider = Services(Section(new() { ["PushCampaigns:Campaigns:Providers:Browser"] = "WebPush" }));
        var options = provider.GetRequiredService<IOptions<CampaignOptions>>().Value;
        Assert.Equal("WebPush", options.Providers[PushDeviceKind.Browser]);
        Assert.False(options.Providers.ContainsKey(PushDeviceKind.Android));

        AssertProblem("Providers.Browser must name a push provider", x => x.Providers[PushDeviceKind.Browser] = " ");
    }

    [Fact]
    public void Duplicate_dimension_keys_fail() =>
        AssertProblem("Dimension key \"state\" is used more than once", x => x.Dimensions.Add(new DimensionOptions { Key = "STATE", Label = "Again", Options = ["1"] }));

    [Fact]
    public void Default_language_must_be_listed() =>
        AssertProblem("DefaultLanguage \"mr\" is not one of Languages", x => x.DefaultLanguage = "mr");

    [Fact]
    public void Default_language_must_be_listed_when_none_configured() =>
        Assert.Contains(
            new CampaignOptionsValidator().Validate(null, new CampaignOptions { DefaultLanguage = "hi" }).Failures!,
            x => x.Contains("DefaultLanguage \"hi\"", StringComparison.Ordinal));

    [Fact]
    public void Duplicate_languages_fail() =>
        AssertProblem("Language \"hi\" is listed more than once", x => x.Languages.Add(new LanguageOptions { Code = "hi", Name = "Hindi again" }));

    [Theory]
    [InlineData("25:00", "09:00")]
    [InlineData("9pm", "09:00")]
    [InlineData("21:00", "9")]
    public void Malformed_quiet_hours_fail(string from, string to) =>
        AssertProblem("must be times as \"HH:mm\"", x => x.QuietHours = new QuietHoursOptions { From = from, To = to });

    [Fact]
    public void Quiet_hours_need_both_ends() =>
        AssertProblem("needs both From and To", x => x.QuietHours.To = null);

    [Fact]
    public void Quiet_hours_with_same_ends_fail() =>
        AssertProblem("are the same time", x => x.QuietHours = new QuietHoursOptions { From = "10:00", To = "10:00" });

    [Fact]
    public void No_quiet_hours_is_allowed() =>
        Assert.Empty(Problems(x => x.QuietHours = new QuietHoursOptions { From = null, To = "" }));

    [Fact]
    public void Unknown_built_in_set_fails() =>
        AssertProblem("unknown option source \"IndianCities\"", x => x.Dimensions[0].OptionsSource = "IndianCities");

    [Fact]
    public void Unknown_time_zone_fails() =>
        AssertProblem("TimeZone \"Mars/Olympus\"", x => x.TimeZone = "Mars/Olympus");

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public void Weekly_cap_out_of_range_fails(int cap) =>
        AssertProblem("WeeklyCap must be between 1 and 50", x => x.WeeklyCap = cap);

    [Fact]
    public void At_least_one_sender_must_be_enabled() =>
        AssertProblem("At least one of Senders.Platform and Senders.Tenant must be enabled", x =>
        {
            x.Senders.Platform.Enabled = false;
            x.Senders.Tenant.Enabled = false;
        });

    [Fact]
    public void Tenant_cap_out_of_range_fails() =>
        AssertProblem("Senders.Tenant.WeeklyCapPerTenant", x => x.Senders.Tenant.WeeklyCapPerTenant = 0);

    [Fact]
    public void Choice_dimension_needs_options() =>
        AssertProblem("Dimension \"plan\" needs Options", x => x.Dimensions[1].Options.Clear());

    [Fact]
    public void Options_list_and_source_together_fail() =>
        AssertProblem("both a list of Options and a named source", x => x.Dimensions[0].Options.Add("33"));

    [Fact]
    public void Days_ago_dimension_takes_no_options() =>
        AssertProblem("which takes no Options", x => x.Dimensions[2].Options.Add("7"));

    [Fact]
    public void Only_one_language_dimension() =>
        AssertProblem("Only one dimension of type Language", x => x.Dimensions.Add(new DimensionOptions { Key = "lang2", Label = "Lang", Type = DimensionType.Language }));

    [Fact]
    public void Dimension_needs_key_and_label() =>
        AssertProblem("Every dimension needs a Key and a Label", x => x.Dimensions.Add(new DimensionOptions { Key = "x" }));

    [Fact]
    public void Link_paths_start_with_slash() =>
        AssertProblem("Path starting with \"/\"", x => x.Links.Add(new LinkOptions { Key = "plan", Label = "Plan", Path = "plan" }));

    [Fact]
    public void Duplicate_link_keys_fail() =>
        AssertProblem("Link key \"plan\" is used more than once", x =>
        {
            x.Links.Add(new LinkOptions { Key = "plan", Label = "Plan", Path = "/plan" });
            x.Links.Add(new LinkOptions { Key = "plan", Label = "Plan 2", Path = "/plan2" });
        });

    [Theory]
    [InlineData("push-schema")]
    [InlineData("1push")]
    [InlineData("")]
    public void Storage_names_must_be_identifiers(string schema) =>
        AssertProblem("Storage.Schema and Storage.TablePrefix", x => x.Storage.Schema = schema);

    [Fact]
    public void Text_limits_out_of_range_fail()
    {
        var problems = Problems(x =>
        {
            x.Text.TitleMax = 5;
            x.Text.BodyMax = 5000;
        });
        Assert.Contains(problems, x => x.StartsWith("Text.TitleMax", StringComparison.Ordinal));
        Assert.Contains(problems, x => x.StartsWith("Text.BodyMax", StringComparison.Ordinal));
    }

    [Fact]
    public void Aspect_ratio_and_channel_and_festival_source_are_checked()
    {
        var problems = Problems(x =>
        {
            x.Image.AspectRatio = "wide";
            x.Channel.AndroidChannelId = " ";
            x.FestivalCalendar.Source = "Somewhere";
            x.SendChunkSize = 0;
        });
        Assert.Contains(problems, x => x.Contains("AspectRatio", StringComparison.Ordinal));
        Assert.Contains(problems, x => x.Contains("AndroidChannelId", StringComparison.Ordinal));
        Assert.Contains(problems, x => x.Contains("FestivalCalendar.Source", StringComparison.Ordinal));
        Assert.Contains(problems, x => x.Contains("SendChunkSize", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_problem_is_reported_at_once()
    {
        var problems = Problems(x =>
        {
            x.WeeklyCap = 0;
            x.DefaultLanguage = "mr";
            x.TimeZone = "Nowhere";
        });
        Assert.Equal(3, problems.Count);
    }

    private static IConfigurationSection Section(Dictionary<string, string?> values)
    {
        values.TryAdd("PushCampaigns:Campaigns:Endpoints:OpenTokenKey", Harness.TestKey);
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build().GetSection(CampaignOptions.SectionName);
    }

    private static ServiceProvider Services(IConfigurationSection section)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddPushCampaigns()
            .AddCampaigns(section)
            .AddAudienceSource<ListAudienceSource>()
            .AddInMemoryCampaignStore();
        services.AddSingleton<IPushNotificationService, FakePushService>();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    [Fact]
    public void Configuration_binds_every_part_and_options_as_string_or_list()
    {
        var section = Section(new()
        {
            ["PushCampaigns:Campaigns:TimeZone"] = "UTC",
            ["PushCampaigns:Campaigns:QuietHours:From"] = "22:30",
            ["PushCampaigns:Campaigns:QuietHours:To"] = "07:00",
            ["PushCampaigns:Campaigns:WeeklyCap"] = "3",
            ["PushCampaigns:Campaigns:DefaultLanguage"] = "en",
            ["PushCampaigns:Campaigns:Languages:0:Code"] = "en",
            ["PushCampaigns:Campaigns:Languages:0:Name"] = "English",
            ["PushCampaigns:Campaigns:Languages:1:Code"] = "ta",
            ["PushCampaigns:Campaigns:Languages:1:Name"] = "Tamil",
            ["PushCampaigns:Campaigns:Senders:Tenant:Enabled"] = "false",
            ["PushCampaigns:Campaigns:Senders:Platform:Devices:0"] = "Android",
            ["PushCampaigns:Campaigns:Senders:Platform:Devices:1"] = "Ios",
            ["PushCampaigns:Campaigns:Dimensions:0:Key"] = "state",
            ["PushCampaigns:Campaigns:Dimensions:0:Label"] = "States",
            ["PushCampaigns:Campaigns:Dimensions:0:Options"] = "IndianStates",
            ["PushCampaigns:Campaigns:Dimensions:1:Key"] = "plan",
            ["PushCampaigns:Campaigns:Dimensions:1:Label"] = "Plan",
            ["PushCampaigns:Campaigns:Dimensions:1:Type"] = "Choice",
            ["PushCampaigns:Campaigns:Dimensions:1:Options:0"] = "free",
            ["PushCampaigns:Campaigns:Dimensions:1:Options:1"] = "gold",
            ["PushCampaigns:Campaigns:Dimensions:1:Senders:0"] = "Platform",
            ["PushCampaigns:Campaigns:Dimensions:2:Key"] = "category",
            ["PushCampaigns:Campaigns:Dimensions:2:Label"] = "Category",
            ["PushCampaigns:Campaigns:Dimensions:2:Options"] = "FromProduct",
            ["PushCampaigns:Campaigns:Links:0:Key"] = "plan",
            ["PushCampaigns:Campaigns:Links:0:Label"] = "Plan",
            ["PushCampaigns:Campaigns:Links:0:Path"] = "/business/plan",
            ["PushCampaigns:Campaigns:Storage:Schema"] = "campaigns",
        });

        using var provider = Services(section);
        var options = provider.GetRequiredService<IOptions<CampaignOptions>>().Value;

        Assert.Equal("UTC", options.TimeZone);
        Assert.Equal("22:30", options.QuietHours.From);
        Assert.Equal(3, options.WeeklyCap);
        Assert.Equal(["en", "ta"], options.Languages.Select(x => x.Code));
        Assert.False(options.Senders.Tenant.Enabled);
        Assert.Equal([PushDeviceKind.Android, PushDeviceKind.Ios], options.Senders.DevicesFor(PushSenderKind.Platform));
        Assert.Equal(DimensionOptions.Sources.IndianStates, options.Dimensions[0].OptionsSource);
        Assert.Empty(options.Dimensions[0].Options);
        Assert.Equal(["free", "gold"], options.Dimensions[1].Options);
        Assert.Null(options.Dimensions[1].OptionsSource);
        Assert.Equal(DimensionType.Choice, options.Dimensions[1].Type);
        Assert.Equal([PushSenderKind.Platform], options.Dimensions[1].Senders);
        Assert.Equal(DimensionOptions.Sources.FromProduct, options.Dimensions[2].OptionsSource);
        Assert.Equal("/business/plan", Assert.Single(options.Links).Path);
        Assert.Equal("campaigns", options.Storage.Schema);
        Assert.Equal("Push", options.Storage.TablePrefix);
    }

    [Fact]
    public async Task Invalid_configuration_stops_start_up_with_every_problem()
    {
        var section = Section(new()
        {
            ["PushCampaigns:Campaigns:WeeklyCap"] = "0",
            ["PushCampaigns:Campaigns:QuietHours:From"] = "late",
        });
        using var provider = Services(section);

        // The test registers no push provider, so the core options fail too; the host reports both together.
        var thrown = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
#if NET11_0_OR_GREATER
            await provider.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(Ct);
#else
            provider.GetRequiredService<IStartupValidator>().Validate();
            await Task.CompletedTask;
#endif
        });
        IReadOnlyList<Exception> all = thrown is AggregateException aggregate ? aggregate.InnerExceptions : [thrown];
        var error = Assert.Single(all.OfType<OptionsValidationException>(), x => x.OptionsType == typeof(CampaignOptions));
        Assert.Contains(error.Failures, x => x.Contains("WeeklyCap", StringComparison.Ordinal));
        Assert.Contains(error.Failures, x => x.Contains("QuietHours", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Registered_services_resolve_and_work_in_a_scope()
    {
        using var provider = Services(Section(new()));
        await using var scope = provider.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IPushCampaignService>();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPushCampaignDispatcher>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPushAudienceRegistry>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPushCampaignEvents>());
        Assert.Same(IndiaFestivals.Calendar, provider.GetRequiredService<IFestivalCalendar>());
        Assert.Same(provider.GetRequiredService<InMemoryPushCampaignStore>(), scope.ServiceProvider.GetRequiredService<IPushCampaignStore>());

        var estimate = await service.EstimateAsync(PushSender.Platform(), [], Ct);
        Assert.Equal(new AudienceEstimate(0, 0), estimate);
    }

    [Fact]
    public void Options_in_code_are_validated_too()
    {
        var services = new ServiceCollection();
        services.AddPushCampaigns().AddCampaigns(x => x.WeeklyCap = 99);
        using var provider = services.BuildServiceProvider();
        var error = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<CampaignOptions>>().Value);
        Assert.Contains(error.Failures, x => x.Contains("WeeklyCap", StringComparison.Ordinal));
    }
}
