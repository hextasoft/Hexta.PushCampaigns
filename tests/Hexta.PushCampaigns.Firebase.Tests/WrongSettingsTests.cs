using System.Net;
using System.Security.Cryptography;
using System.Text;
using FirebaseAdmin;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Http;
using Hexta.PushCampaigns.Firebase.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Firebase.Tests;

/// <summary>
/// What an application sees when its Firebase settings are wrong (ADR 0020). The refused keys run through the real
/// Google and Firebase SDKs, against a fake token server.
/// </summary>
public sealed class WrongSettingsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\",\"error_description\":\"secret-detail\"}", PushErrorCategory.AuthenticationFailed, "invalid_grant")]
    [InlineData(HttpStatusCode.Unauthorized, "{\"error\":\"unauthorized_client\"}", PushErrorCategory.AuthenticationFailed, "unauthorized_client")]
    [InlineData(HttpStatusCode.BadRequest, "secret-detail", PushErrorCategory.AuthenticationFailed, "TokenRequestRefused")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "secret-detail", PushErrorCategory.ProviderUnavailable, "TokenRequestRefused")]
    public async Task A_key_google_refuses_is_a_result_never_an_exception(
        HttpStatusCode status, string body, PushErrorCategory category, string code)
    {
        var logs = new ListLoggerFactory();
        await using var provider = WithTokenServer(status, body, logs);
        var push = provider.GetRequiredService<IPushNotificationService>();

        var one = await push.SendAsync(PushNotification.ToDevice("a", "Hi"), Ct);
        var many = await push.SendAsync(PushNotification.ToDevices(["a", "b"], "Hi"), Ct);

        foreach (var delivery in one.Deliveries.Concat(many.Deliveries))
        {
            Assert.Equal(category, delivery.Error!.Category);
            Assert.Equal(code, delivery.Error.ProviderCode);
            Assert.Equal(category == PushErrorCategory.ProviderUnavailable, delivery.Error.IsRetryable);
            Assert.False(delivery.ShouldRemoveToken);
            Assert.DoesNotContain("secret-detail", delivery.Error.ToString(), StringComparison.Ordinal);
        }

        Assert.All(logs.Messages, message => Assert.DoesNotContain("secret-detail", message, StringComparison.Ordinal));
        Assert.Equal(
            category == PushErrorCategory.AuthenticationFailed ? 2 : 0,
            logs.Messages.Count(x => x.StartsWith("Google refused the Firebase key", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("{ damaged")]
    [InlineData("")]
    [InlineData("{\"project_info\":{\"project_id\":\"demo-project\"}}")] // the app's google-services.json
    public async Task A_key_file_that_is_no_key_stops_the_start(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), "hexta-push-bad-key-" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(path, content, Ct);
        try
        {
            var result = Validate(path);

            Assert.True(result.Failed);
            Assert.Contains("CredentialFile is not a valid service-account key", result.FailureMessage, StringComparison.Ordinal);
            Assert.DoesNotContain(path, result.FailureMessage, StringComparison.Ordinal);

            await File.WriteAllTextAsync(path, TestKeys.ServiceAccountJson(), Ct);
            Assert.True(Validate(path).Succeeded);

            // The SDK reads the file as plain JSON, so base64 in a file must not pass here and fail at the first send.
            await File.WriteAllTextAsync(path, Convert.ToBase64String(Encoding.UTF8.GetBytes(TestKeys.ServiceAccountJson())), Ct);
            Assert.True(Validate(path).Failed);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task A_key_file_that_cannot_be_read_stops_the_start()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to read a file that is open elsewhere.");
        var path = Path.Combine(Path.GetTempPath(), "hexta-push-locked-key-" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(path, TestKeys.ServiceAccountJson(), Ct);
        try
        {
            await using var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

            Assert.Contains("CredentialFile can't be read", Validate(path).FailureMessage, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task CheckOnStart_sends_one_validate_only_message_to_a_topic()
    {
        var client = new FakeFirebaseClient();

        await CheckAsync(client);

        var (message, dryRun) = Assert.Single(client.Singles);
        Assert.True(dryRun);
        Assert.NotNull(message.Topic);
    }

    [Fact]
    public async Task Without_CheckOnStart_nothing_is_sent_at_start_up()
    {
        var client = new FakeFirebaseClient();

        await CheckAsync(client, checkOnStart: false);

        Assert.Equal(0, client.CallCount);
    }

    [Fact]
    public async Task CheckOnStart_stops_the_start_when_firebase_refuses()
    {
        var client = new FakeFirebaseClient { Outcome = (_, _) => FirebaseSendOutcome.Failed(Failures.Platform(ErrorCode.PermissionDenied, 403)) };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => CheckAsync(client));

        Assert.Contains("AuthorizationFailed", error.Message, StringComparison.Ordinal);
        Assert.Contains("PushCampaigns:Firebase", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckOnStart_names_the_settings_when_the_credentials_cannot_be_loaded()
    {
        var cause = new InvalidOperationException("No default credentials.");
        var client = new FakeFirebaseClient { Outcome = (_, _) => throw cause };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => CheckAsync(client));

        Assert.Contains("PushCampaigns:Firebase", error.Message, StringComparison.Ordinal);
        Assert.Same(cause, error.InnerException);
    }

    [Fact]
    public async Task CheckOnStart_keeps_a_cancelled_start_a_cancellation()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var client = new FakeFirebaseClient { Outcome = (_, _) => throw new OperationCanceledException(cancelled.Token) };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CheckAsync(client, cancellationToken: cancelled.Token));
    }

    [Fact]
    public async Task CheckOnStart_finds_a_refused_key_with_the_real_sdk()
    {
        await using var provider = WithTokenServer(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}", new ListLoggerFactory(), checkOnStart: true);
        var check = Assert.Single(provider.GetServices<IHostedService>().OfType<IHostedLifecycleService>());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => check.StartingAsync(Ct));

        Assert.Contains("invalid_grant", error.Message, StringComparison.Ordinal);
    }

    private static ValidateOptionsResult Validate(string credentialFile) =>
        new FirebaseOptionsValidator([]).Validate(null, new FirebasePushOptions { CredentialFile = credentialFile });

    private static Task CheckAsync(FakeFirebaseClient client, bool checkOnStart = true, CancellationToken? cancellationToken = null) =>
        new FirebaseStartCheck(client, Options.Create(new FirebasePushOptions { CheckOnStart = checkOnStart })).StartingAsync(cancellationToken ?? Ct);

    private static ServiceProvider WithTokenServer(HttpStatusCode status, string body, ListLoggerFactory logs, bool checkOnStart = false)
    {
        using var rsa = RSA.Create(2048);
        var credential = new ServiceAccountCredential(
            new ServiceAccountCredential.Initializer("push-sender@demo-project.iam.gserviceaccount.com")
            {
                HttpClientFactory = new FakeTokenServer(status, body),
                DefaultExponentialBackOffPolicy = ExponentialBackOffPolicy.None, // no waits in the 503 case
            }.FromPrivateKey(rsa.ExportPkcs8PrivateKeyPem()));
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(logs);
        services.AddPushCampaigns(options => options.Retry.MaxRetries = 0).AddFirebase(options =>
        {
            options.Credential = credential.ToGoogleCredential();
            options.ProjectId = "demo-project";
            options.CheckOnStart = checkOnStart;
        });
        return services.BuildServiceProvider();
    }

    private sealed class FakeTokenServer(HttpStatusCode status, string body) : HttpClientFactory
    {
        protected override HttpMessageHandler CreateHandler(CreateHttpClientArgs args) => new Handler(status, body);

        private sealed class Handler(HttpStatusCode status, string body) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
