using FirebaseAdmin;
using FirebaseAdmin.Messaging;

namespace Hexta.PushCampaigns.Firebase.Internal;

/// <summary>
/// The only place the provider calls the Firebase Admin SDK. Returns library-level outcomes, so the provider's mapping
/// and error handling can be tested with a fake (the SDK's exception and response types have no public constructors).
/// </summary>
internal interface IFirebaseMessagingClient
{
    /// <summary>Sends one message (device, topic or condition). Firebase errors come back as a failed outcome.</summary>
    Task<FirebaseSendOutcome> SendAsync(Message message, bool dryRun, CancellationToken cancellationToken);

    /// <summary>Sends one message to up to 500 tokens. One outcome per token, in order.</summary>
    Task<IReadOnlyList<FirebaseSendOutcome>> SendMulticastAsync(
        MulticastMessage message, bool dryRun, CancellationToken cancellationToken);
}

/// <summary>What Firebase answered for one recipient: a message id, or a failure.</summary>
internal sealed record FirebaseSendOutcome(string? MessageId, FirebaseFailure? Failure)
{
    public static FirebaseSendOutcome Success(string messageId) => new(messageId, null);

    public static FirebaseSendOutcome Failed(FirebaseFailure failure) => new(null, failure);
}

/// <summary>
/// A Firebase error reduced to the facts the mapping needs. Deliberately holds no exception message: Firebase messages
/// can echo the device token.
/// </summary>
/// <param name="MessagingCode">The FCM-specific code, when Firebase gave one.</param>
/// <param name="PlatformCode">The general Google API error code.</param>
/// <param name="HttpStatus">The HTTP status, when there was an HTTP response.</param>
/// <param name="RetryAfter">The wait Firebase asked for (Retry-After header), if any.</param>
/// <param name="IsTransportFailure">True when no HTTP response arrived (connection failed or timed out).</param>
internal sealed record FirebaseFailure(
    MessagingErrorCode? MessagingCode,
    ErrorCode PlatformCode,
    int? HttpStatus,
    TimeSpan? RetryAfter,
    bool IsTransportFailure)
{
    public static FirebaseFailure From(FirebaseMessagingException exception, DateTimeOffset now)
    {
        var response = exception.HttpResponse;
        TimeSpan? retryAfter = null;
        if (response?.Headers.RetryAfter is { } header)
        {
            retryAfter = header.Delta ?? (header.Date is { } date ? date - now : null);
            if (retryAfter < TimeSpan.Zero)
            {
                retryAfter = TimeSpan.Zero;
            }
        }

        return new FirebaseFailure(
            exception.MessagingErrorCode,
            exception.ErrorCode,
            response is null ? null : (int)response.StatusCode,
            retryAfter,
            IsTransportFailure: response is null && exception.InnerException is HttpRequestException);
    }
}

/// <summary>The real <see cref="IFirebaseMessagingClient"/>: calls FirebaseMessaging from the container's Firebase app.</summary>
internal sealed class FirebaseMessagingClient(FirebaseClientHolder holder, TimeProvider timeProvider) : IFirebaseMessagingClient
{
    public async Task<FirebaseSendOutcome> SendAsync(Message message, bool dryRun, CancellationToken cancellationToken)
    {
        var messaging = await holder.GetMessagingAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var messageId = await messaging.SendAsync(message, dryRun, cancellationToken).ConfigureAwait(false);
            return FirebaseSendOutcome.Success(messageId);
        }
        catch (FirebaseMessagingException exception)
        {
            return FirebaseSendOutcome.Failed(FirebaseFailure.From(exception, timeProvider.GetUtcNow()));
        }
    }

    public async Task<IReadOnlyList<FirebaseSendOutcome>> SendMulticastAsync(
        MulticastMessage message, bool dryRun, CancellationToken cancellationToken)
    {
        var messaging = await holder.GetMessagingAsync(cancellationToken).ConfigureAwait(false);
        var response = await messaging.SendEachForMulticastAsync(message, dryRun, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        return response.Responses
            .Select(x => x.IsSuccess
                ? FirebaseSendOutcome.Success(x.MessageId)
                : FirebaseSendOutcome.Failed(FirebaseFailure.From(x.Exception, now)))
            .ToList();
    }
}
