using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Firebase.Internal;

/// <summary>
/// Sends through Firebase Cloud Messaging. The core has already validated, de-duplicated and chunked the notification;
/// this class maps it to a Firebase message, sends it and maps each outcome back.
/// </summary>
internal sealed class FirebasePushProvider(
    IFirebaseMessagingClient client,
    IOptions<FirebasePushOptions> options,
    TimeProvider timeProvider) : IPushNotificationProvider
{
    /// <summary>Firebase accepts at most 500 tokens in one multicast call.</summary>
    public const int MaxDevicesPerMulticast = 500;

    public string Name => "Firebase";

    public PushProviderCapabilities Capabilities =>
        PushProviderCapabilities.Devices | PushProviderCapabilities.DeviceLists |
        PushProviderCapabilities.Topics | PushProviderCapabilities.Conditions;

    public int MaxDevicesPerRequest => MaxDevicesPerMulticast;

    public async Task<IReadOnlyList<PushDelivery>> SendAsync(PushNotification notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var dryRun = options.Value.DryRun;
        var now = timeProvider.GetUtcNow();

        if (notification.Target is DeviceListTarget list)
        {
            if (list.Tokens.Count > MaxDevicesPerMulticast)
            {
                throw new ArgumentException($"Firebase accepts at most {MaxDevicesPerMulticast} tokens per call.", nameof(notification));
            }

            var outcomes = await client
                .SendMulticastAsync(FirebaseMessageMapper.ToMulticast(notification, now), dryRun, cancellationToken)
                .ConfigureAwait(false);

            // The SDK turns a cancellation inside a multicast into per-token "Unknown" failures. Report it as
            // cancellation instead, so the caller (or the core's per-attempt timeout) sees what really happened.
            cancellationToken.ThrowIfCancellationRequested();

            if (outcomes.Count != list.Tokens.Count)
            {
                throw new InvalidOperationException(
                    $"Firebase returned {outcomes.Count} responses for {list.Tokens.Count} tokens.");
            }

            var deliveries = new PushDelivery[outcomes.Count];
            for (var index = 0; index < outcomes.Count; index++)
            {
                deliveries[index] = ToDelivery(list.Tokens[index], outcomes[index]);
            }

            return deliveries;
        }

        var recipient = notification.Target switch
        {
            DeviceTarget device => device.Token,
            TopicTarget topic => topic.Name,
            ConditionTarget condition => condition.Expression,
            _ => throw new NotSupportedException($"The Firebase provider can't send to a {notification.Target} target."),
        };

        var outcome = await client
            .SendAsync(FirebaseMessageMapper.ToMessage(notification, now), dryRun, cancellationToken)
            .ConfigureAwait(false);
        return [ToDelivery(recipient, outcome)];
    }

    private static PushDelivery ToDelivery(string recipient, FirebaseSendOutcome outcome) => outcome.Failure is { } failure
        ? PushDelivery.Failure(recipient, FirebaseErrorMapper.Map(failure))
        : PushDelivery.Success(recipient, outcome.MessageId);
}
