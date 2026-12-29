using FirebaseAdmin.Messaging;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Firebase.Internal;

/// <summary>
/// Checks the key with Firebase before the application starts, when <see cref="FirebasePushOptions.CheckOnStart"/> is on.
/// A validate-only message to a topic needs everything a real one needs (a valid key, the project, permission to send),
/// and is never delivered.
/// </summary>
internal sealed class FirebaseStartCheck(IFirebaseMessagingClient client, IOptions<FirebasePushOptions> options) : IHostedLifecycleService
{
    // As for the picture stores: long enough for a slow start, short enough not to hold the application for minutes.
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(30);

    /// <summary>A message to send validate-only, to see whether the key works.</summary>
    public static Message CheckMessage() => new() { Topic = "hexta-push-check", Notification = new Notification { Title = "Check" } };

    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.CheckOnStart)
        {
            return;
        }

        using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limited.CancelAfter(CheckTimeout);
        FirebaseSendOutcome outcome;
        try
        {
            outcome = await client.SendAsync(CheckMessage(), dryRun: true, limited.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException error)
        {
            throw Failed("Firebase did not answer within 30 seconds.", error);
        }
#pragma warning disable CA1031 // Whatever kept the credentials from loading, the application needs to know which settings to look at.
        catch (Exception error)
#pragma warning restore CA1031
        {
            throw Failed("The credentials could not be loaded.", error);
        }

        if (outcome.Failure is { } failure)
        {
            throw Failed(FirebaseErrorMapper.Map(failure).ToString(), null);
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static InvalidOperationException Failed(string reason, Exception? error) => new(
        $"The start-up check of Firebase failed. {reason} Check the {FirebasePushOptions.SectionName} settings, or turn off CheckOnStart.", error);
}
