using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hexta.PushCampaigns.Firebase.Tests;

/// <summary>
/// Talks to real Firebase, in validate-only (dry run) mode: Firebase checks the messages and the credentials, but
/// no device receives anything. Skipped unless these environment variables are set:
/// <list type="bullet">
/// <item>HEXTA_PUSH_FIREBASE_CREDENTIAL_FILE: path of a service-account key file for a test Firebase project.</item>
/// <item>HEXTA_PUSH_FIREBASE_TEST_TOKEN (optional): a registration token from a test device of that project.</item>
/// </list>
/// Never point these at a production project's users: even with dry run, use a test project.
/// </summary>
public sealed class FirebaseIntegrationTests
{
    private const string CredentialFileVariable = "HEXTA_PUSH_FIREBASE_CREDENTIAL_FILE";
    private const string TestTokenVariable = "HEXTA_PUSH_FIREBASE_TEST_TOKEN";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IPushNotificationService CreateService(string credentialFile)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddPushCampaigns().AddFirebase(options =>
        {
            options.CredentialFile = credentialFile;
            options.DryRun = true; // never deliver from a test
        });
        return services.BuildServiceProvider().GetRequiredService<IPushNotificationService>();
    }

    [Fact]
    public async Task Dry_run_topic_send_is_accepted_by_firebase()
    {
        var credentialFile = Environment.GetEnvironmentVariable(CredentialFileVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(credentialFile), $"Set {CredentialFileVariable} to run tests against real Firebase.");

        var result = await CreateService(credentialFile!).SendAsync(
            PushNotification.ToTopic("hexta-push-dry-run", "Dry run", "Validate-only message from the integration tests"), Ct);

        Assert.True(result.Succeeded, result.Error?.ToString());
        Assert.False(string.IsNullOrEmpty(result.Deliveries[0].MessageId));
    }

    [Fact]
    public async Task Dry_run_device_send_reports_a_made_up_token_as_rejected_or_unregistered()
    {
        var credentialFile = Environment.GetEnvironmentVariable(CredentialFileVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(credentialFile), $"Set {CredentialFileVariable} to run tests against real Firebase.");
        var realToken = Environment.GetEnvironmentVariable(TestTokenVariable);

        var tokens = string.IsNullOrWhiteSpace(realToken) ? ["made-up-token-for-dry-run"] : new[] { realToken, "made-up-token-for-dry-run" };
        var result = await CreateService(credentialFile!).SendAsync(PushNotification.ToDevices(tokens, "Dry run"), Ct);

        var madeUp = result.Deliveries[^1];
        Assert.False(madeUp.Succeeded);
        Assert.Contains(madeUp.Error!.Category, new[] { PushErrorCategory.ProviderRejected, PushErrorCategory.TokenNotRegistered });
        if (!string.IsNullOrWhiteSpace(realToken))
        {
            Assert.True(result.Deliveries[0].Succeeded, result.Deliveries[0].Error?.ToString());
        }
    }
}
