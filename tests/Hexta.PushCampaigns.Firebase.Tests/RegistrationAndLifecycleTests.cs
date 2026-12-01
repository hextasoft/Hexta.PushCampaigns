using System.Text;
using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Hexta.PushCampaigns.Firebase.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Firebase.Tests;

public sealed class RegistrationAndLifecycleTests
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

    private static ServiceProvider Build(Action<PushCampaignsBuilder> addFirebase, FakeFirebaseClient? client = null, ILoggerFactory? logs = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(logs ?? NullLoggerFactory.Instance);
        if (client is not null)
        {
            services.AddSingleton<IFirebaseMessagingClient>(client);
        }

        addFirebase(services.AddPushCampaigns(options =>
        {
            options.Retry.BaseDelay = TimeSpan.FromMilliseconds(1);
            options.Retry.MaxRetryDelay = TimeSpan.FromSeconds(30);
        }));
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
    }

    private static GoogleCredential OfflineCredential() => GoogleCredential.FromAccessToken("offline-test-access-token");

    [Fact]
    public async Task Valid_service_account_json_passes_start_up_in_plain_and_base64_form()
    {
        var json = TestKeys.ServiceAccountJson();

        await using var plain = Build(builder => builder.AddFirebase(options => options.CredentialJson = json));
        await using var base64 = Build(builder => builder.AddFirebase(options => options.CredentialJson = Convert.ToBase64String(Encoding.UTF8.GetBytes(json))));

        await ValidateOnStartAsync(plain);
        await ValidateOnStartAsync(base64);
    }

    [Fact]
    public async Task Missing_credentials_fail_at_start_up()
    {
        await using var serviceProvider = Build(builder => builder.AddFirebase(_ => { }));

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(serviceProvider));

        Assert.Contains("No Firebase credentials are configured", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_credential_sources_fail_at_start_up()
    {
        await using var serviceProvider = Build(builder => builder.AddFirebase(options =>
        {
            options.CredentialFile = "key.json";
            options.UseApplicationDefaultCredentials = true;
        }));

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(serviceProvider));

        Assert.Contains("More than one Firebase credential source is set (CredentialFile, UseApplicationDefaultCredentials)", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{\"type\":\"service_account\",\"private_key\":\"not-a-key\"}")]
    [InlineData("bm90IGpzb24=")]
    [InlineData("%%% not base64 %%%")]
    public async Task Invalid_service_account_json_fails_without_echoing_it(string value)
    {
        await using var serviceProvider = Build(builder => builder.AddFirebase(options => options.CredentialJson = value));

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(serviceProvider));

        Assert.Contains("CredentialJson is not a valid service-account key", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(value, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_key_file_fails_without_naming_the_path()
    {
        var path = Path.Combine(Path.GetTempPath(), "no-such-folder-" + Guid.NewGuid().ToString("N"), "key.json");
        await using var serviceProvider = Build(builder => builder.AddFirebase(options => options.CredentialFile = path));

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(serviceProvider));

        Assert.Contains("CredentialFile does not exist", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(path, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Application_default_credentials_or_a_credential_object_alone_pass_start_up()
    {
        await using var adc = Build(builder => builder.AddFirebase(options => options.UseApplicationDefaultCredentials = true));
        await using var inCode = Build(builder => builder.AddFirebase(options => options.Credential = OfflineCredential()));

        await ValidateOnStartAsync(adc);
        await ValidateOnStartAsync(inCode);
    }

    [Fact]
    public async Task Options_bind_from_configuration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PushCampaigns:Firebase:ProjectId"] = "demo-project",
                ["PushCampaigns:Firebase:UseApplicationDefaultCredentials"] = "true",
                ["PushCampaigns:Firebase:DryRun"] = "true",
            })
            .Build();
        await using var serviceProvider = Build(builder => builder.AddFirebase(configuration.GetSection(FirebasePushOptions.SectionName)));

        await ValidateOnStartAsync(serviceProvider);
        var options = serviceProvider.GetRequiredService<IOptions<FirebasePushOptions>>().Value;

        Assert.Equal("demo-project", options.ProjectId);
        Assert.True(options.UseApplicationDefaultCredentials);
        Assert.True(options.DryRun);
    }

    [Fact]
    public async Task An_application_app_counts_as_the_credential_and_cannot_be_combined()
    {
        var app = FirebaseApp.Create(new AppOptions { Credential = OfflineCredential(), ProjectId = "demo-project" }, "test-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using var alone = Build(builder => builder.AddFirebase(app, options => options.DryRun = true));
            await using var combined = Build(builder => builder.AddFirebase(app, options => options.UseApplicationDefaultCredentials = true));
            await using var twice = Build(builder => builder.AddFirebase(app).AddFirebase(app));

            await ValidateOnStartAsync(alone);
            Assert.True(alone.GetRequiredService<IOptions<FirebasePushOptions>>().Value.DryRun);
            await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(combined));
            var error = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(twice));
            Assert.Contains("More than one FirebaseApp", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            app.Delete();
        }
    }

    [Fact]
    public async Task AddFirebase_registers_one_provider_and_the_firebase_limits()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddPushCampaigns()
            .AddFirebase(options => options.UseApplicationDefaultCredentials = true)
            .AddFirebase(options => options.ProjectId = "demo-project");

        Assert.Single(services, x => x.ServiceType == typeof(IPushNotificationProvider));
        Assert.Single(services, x => x.ServiceType == typeof(FirebaseClientHolder));
        Assert.Single(services, x => x.ImplementationType == typeof(FirebaseLimitsValidator));
        await using var serviceProvider = services.BuildServiceProvider();
        await ValidateOnStartAsync(serviceProvider);
        Assert.IsType<FirebasePushProvider>(serviceProvider.GetRequiredService<IPushNotificationProvider>());
    }

    [Fact]
    public void Firebase_limits_apply_only_to_recipients_sent_through_firebase()
    {
        var services = new ServiceCollection();
        services.AddPushCampaigns().AddFirebase(options => options.UseApplicationDefaultCredentials = true);

        // Registered for the Firebase provider only (ADR 0015), so another provider's recipients aren't held to FCM limits.
        Assert.DoesNotContain(services, x => x.ServiceType == typeof(IPushNotificationValidator));
        Assert.Single(services, x => x.ImplementationType == typeof(FirebaseLimitsValidator));
    }

    [Fact]
    public void Null_arguments_throw()
    {
        var builder = new ServiceCollection().AddPushCampaigns();

        Assert.Throws<ArgumentNullException>(() => builder.AddFirebase((IConfiguration)null!));
        Assert.Throws<ArgumentNullException>(() => builder.AddFirebase((Action<FirebasePushOptions>)null!));
        Assert.Throws<ArgumentNullException>(() => builder.AddFirebase((FirebaseApp)null!));
        Assert.Throws<ArgumentNullException>(() => ((PushCampaignsBuilder)null!).AddFirebase(_ => { }));
    }

    [Fact]
    public async Task End_to_end_through_the_service_maps_errors_and_retries_only_what_firebase_did_not()
    {
        var client = new FakeFirebaseClient
        {
            Outcome = (token, call) => token switch
            {
                "other-project" => Failures.Messaging(MessagingErrorCode.SenderIdMismatch),
                "quota" => Failures.Messaging(MessagingErrorCode.QuotaExceeded),
                "unavailable" => Failures.Messaging(MessagingErrorCode.Unavailable),
                "internal" when call == 1 => Failures.Messaging(MessagingErrorCode.Internal),
                _ => FirebaseSendOutcome.Success("id-" + token),
            },
        };
        await using var serviceProvider = Build(builder => builder.AddFirebase(options => options.UseApplicationDefaultCredentials = true), client);
        var push = serviceProvider.GetRequiredService<IPushNotificationService>();

        var result = await push.SendAsync(PushNotification.ToDevices(["ok", "other-project", "quota", "unavailable", "internal"], "Hi"), Ct);

        Assert.Equal(2, client.Multicasts.Count); // first send, then one retry for "internal" only
        Assert.Equal(["internal"], FakeFirebaseClient.TokensOf(client.Multicasts.Last().Message));
        Assert.True(result.Deliveries[0].Succeeded);
        Assert.True(result.Deliveries[1].ShouldRemoveToken);
        Assert.Equal(PushErrorCategory.RateLimited, result.Deliveries[2].Error!.Category);
        Assert.Equal(TimeSpan.FromSeconds(60), result.Deliveries[2].Error!.RetryAfter);
        Assert.True(result.Deliveries[2].Error!.IsRetryable);
        Assert.True(result.Deliveries[3].Error!.ProviderRetried);
        Assert.True(result.Deliveries[4].Succeeded);
    }

    [Fact]
    public async Task End_to_end_firebase_limits_reject_before_sending()
    {
        var client = new FakeFirebaseClient();
        await using var serviceProvider = Build(builder => builder.AddFirebase(options => options.UseApplicationDefaultCredentials = true), client);

        var result = await serviceProvider.GetRequiredService<IPushNotificationService>().SendAsync(
            PushNotification.ToDevice("token", "Hi") with { Data = new Dictionary<string, string> { ["from"] = "x" } }, Ct);

        Assert.Equal(PushErrorCategory.InvalidRequest, result.Error!.Category);
        Assert.Equal(0, client.CallCount);
    }

    [Fact]
    public async Task Holder_creates_one_app_under_concurrent_first_use_and_deletes_it_on_dispose()
    {
        var logs = new ListLoggerFactory();
        var holder = new FirebaseClientHolder(
            Options.Create(new FirebasePushOptions { Credential = OfflineCredential(), ProjectId = "demo-project" }),
            [],
            logs);

        var clients = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(() => holder.GetMessagingAsync(Ct), Ct)));
        var name = holder.OwnedAppName!;

        Assert.All(clients, messaging => Assert.Same(clients[0], messaging));
        Assert.StartsWith("Hexta.PushCampaigns-", name, StringComparison.Ordinal);
        Assert.NotNull(FirebaseApp.GetInstance(name));
        Assert.Null(FirebaseApp.DefaultInstance);
        Assert.Single(logs.Messages, message => message.Contains("created for project demo-project", StringComparison.Ordinal));

        holder.Dispose();
        holder.Dispose();

        Assert.Null(FirebaseApp.GetInstance(name));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => holder.GetMessagingAsync(Ct));
    }

    [Fact]
    public async Task Two_containers_in_one_process_get_separate_apps()
    {
        var options = Options.Create(new FirebasePushOptions { Credential = OfflineCredential(), ProjectId = "demo-project" });
        using var first = new FirebaseClientHolder(options, [], NullLoggerFactory.Instance);
        using var second = new FirebaseClientHolder(options, [], NullLoggerFactory.Instance);

        var firstMessaging = await first.GetMessagingAsync(Ct);
        var secondMessaging = await second.GetMessagingAsync(Ct);

        Assert.NotSame(firstMessaging, secondMessaging);
        Assert.NotEqual(first.OwnedAppName, second.OwnedAppName);
        Assert.Same(firstMessaging, await first.GetMessagingAsync(Ct));
    }

    [Fact]
    public async Task Project_id_comes_from_the_key_when_not_configured()
    {
        using var holder = new FirebaseClientHolder(
            Options.Create(new FirebasePushOptions { CredentialJson = TestKeys.ServiceAccountJson("key-project") }),
            [],
            NullLoggerFactory.Instance);

        await holder.GetMessagingAsync(Ct);

        Assert.Equal("key-project", FirebaseApp.GetInstance(holder.OwnedAppName!).Options.ProjectId);
    }

    [Fact]
    public async Task Key_file_is_read_when_configured()
    {
        var path = Path.Combine(Path.GetTempPath(), "hexta-push-test-key-" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(path, TestKeys.ServiceAccountJson("file-project"), Ct);
        try
        {
            using var holder = new FirebaseClientHolder(
                Options.Create(new FirebasePushOptions { CredentialFile = path }), [], NullLoggerFactory.Instance);

            await holder.GetMessagingAsync(Ct);

            Assert.Equal("file-project", FirebaseApp.GetInstance(holder.OwnedAppName!).Options.ProjectId);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Application_app_is_used_and_never_deleted()
    {
        var app = FirebaseApp.Create(new AppOptions { Credential = OfflineCredential(), ProjectId = "demo-project" }, "test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var holder = new FirebaseClientHolder(Options.Create(new FirebasePushOptions()), [new ExternalFirebaseApp(app)], NullLoggerFactory.Instance);

            var messaging = await holder.GetMessagingAsync(Ct);
            holder.Dispose();

            Assert.Same(FirebaseMessaging.GetMessaging(app), messaging);
            Assert.Null(holder.OwnedAppName);
            Assert.NotNull(FirebaseApp.GetInstance(app.Name));
        }
        finally
        {
            app.Delete();
        }
    }

    [Fact]
    public async Task Failed_creation_is_not_cached_and_is_logged_without_details()
    {
        var logs = new ListLoggerFactory();
        using var holder = new FirebaseClientHolder(
            Options.Create(new FirebasePushOptions { CredentialJson = "{\"type\":\"service_account\",\"private_key\":\"secret-material\"}" }),
            [],
            logs);

        await Assert.ThrowsAnyAsync<Exception>(() => holder.GetMessagingAsync(Ct));
        await Assert.ThrowsAnyAsync<Exception>(() => holder.GetMessagingAsync(Ct));

        Assert.Equal(2, logs.Messages.Count(message => message.Contains("could not be created", StringComparison.Ordinal)));
        Assert.All(logs.Messages, message => Assert.DoesNotContain("secret-material", message, StringComparison.Ordinal));
        Assert.Null(holder.OwnedAppName);
    }

    [Fact]
    public async Task No_credential_source_fails_on_first_use()
    {
        using var holder = new FirebaseClientHolder(Options.Create(new FirebasePushOptions()), [], NullLoggerFactory.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => holder.GetMessagingAsync(Ct));
    }
}
