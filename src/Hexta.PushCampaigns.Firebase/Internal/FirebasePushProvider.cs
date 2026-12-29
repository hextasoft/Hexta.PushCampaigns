using FirebaseAdmin.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Firebase.Internal;

/// <summary>
/// Sends through Firebase Cloud Messaging. The core has already validated, de-duplicated and chunked the notification;
/// this class maps it to a Firebase message, sends it and maps each outcome back.
/// </summary>
internal sealed class FirebasePushProvider(
    IFirebaseMessagingClient client,
    IOptions<FirebasePushOptions> options,
    TimeProvider timeProvider,
    ILoggerFactory loggerFactory) : IPushNotificationProvider
{
    private readonly ILogger _logger = loggerFactory.CreateLogger("Hexta.PushCampaigns.Firebase");

    // Whether a device got a push with this key since the process started. Before that, "another project" may be about
    // our key and not the device, so the device is kept (ADR 0020). Campaigns send one person per call, so looking at
    // the other devices of the same call isn't enough.
    private volatile bool _keyReachedADevice;
    private int _keptWarningLogged;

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

            NoteOutcomes(outcomes, toDevices: true);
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

        // A topic belongs to the key's own project, so a push to one says nothing about the devices.
        NoteOutcomes([outcome], toDevices: notification.Target is DeviceTarget);
        return [ToDelivery(recipient, outcome)];
    }

    /// <summary>Remembers that the key reached a device, before any failure of the same call is mapped; logs a refused key once per call.</summary>
    private void NoteOutcomes(IReadOnlyList<FirebaseSendOutcome> outcomes, bool toDevices)
    {
        if (toDevices && !_keyReachedADevice && outcomes.Any(x => x.Failure is null))
        {
            _keyReachedADevice = true;
        }

        if (outcomes.FirstOrDefault(x => x.Failure is { } failure && FirebaseErrorMapper.IsKeyRefused(failure)) is { } refused)
        {
            FirebaseLog.KeyRefused(_logger, refused.Failure!.TokenError!);
        }
    }

    private PushDelivery ToDelivery(string recipient, FirebaseSendOutcome outcome)
    {
        if (outcome.Failure is not { } failure)
        {
            return PushDelivery.Success(recipient, outcome.MessageId);
        }

        if (failure.MessagingCode != MessagingErrorCode.SenderIdMismatch || _keyReachedADevice)
        {
            return PushDelivery.Failure(recipient, FirebaseErrorMapper.Map(failure));
        }

        // Once: a campaign to a whole audience would log it for every person.
        if (Interlocked.Exchange(ref _keptWarningLogged, 1) == 0)
        {
            FirebaseLog.DevicesOfAnotherProjectKept(_logger);
        }

        return PushDelivery.Failure(recipient, FirebaseErrorMapper.OtherProjectBeforeKeyWorked());
    }
}
