using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2.Responses;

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
/// <param name="TokenError">
/// Set when Google gave no access token for the credentials, so the message never reached Firebase: Google's own code,
/// such as "invalid_grant". <paramref name="HttpStatus"/> is then the token server's.
/// </param>
internal sealed record FirebaseFailure(
    MessagingErrorCode? MessagingCode,
    ErrorCode PlatformCode,
    int? HttpStatus,
    TimeSpan? RetryAfter,
    bool IsTransportFailure,
    string? TokenError = null)
{
    private const string UnknownTokenError = "TokenRequestRefused";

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

    /// <summary>Google refused to give an access token, or its token server failed.</summary>
    public static FirebaseFailure From(TokenResponseException exception)
    {
        // Only a short OAuth code is kept: when the answer isn't OAuth's, the SDK puts the server's text in this field.
        var code = exception.Error?.Error;
        var isCode = code is { Length: > 0 and <= 40 } && code.All(x => char.IsAsciiLetterLower(x) || x == '_');
        return new FirebaseFailure(
            null, ErrorCode.Unknown, (int?)exception.StatusCode, null, IsTransportFailure: false, isCode ? code : UnknownTokenError);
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
        catch (TokenResponseException exception)
        {
            return FirebaseSendOutcome.Failed(FirebaseFailure.From(exception));
        }
    }

    public async Task<IReadOnlyList<FirebaseSendOutcome>> SendMulticastAsync(
        MulticastMessage message, bool dryRun, CancellationToken cancellationToken)
    {
        var messaging = await holder.GetMessagingAsync(cancellationToken).ConfigureAwait(false);
        var response = await messaging.SendEachForMulticastAsync(message, dryRun, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        var refused = response.Responses.Any(x => !x.IsSuccess && HasNoCause(x.Exception))
            ? await FindTokenErrorAsync(messaging, cancellationToken).ConfigureAwait(false)
            : null;
        return response.Responses
            .Select(x => x.IsSuccess
                ? FirebaseSendOutcome.Success(x.MessageId)
                : FirebaseSendOutcome.Failed(refused is not null && HasNoCause(x.Exception) ? refused : FirebaseFailure.From(x.Exception, now)))
            .ToList();
    }

    /// <summary>
    /// In a multicast the SDK replaces an exception that isn't Firebase's own with an "Unknown" one that has no cause,
    /// only its text. A refused key ends there.
    /// </summary>
    private static bool HasNoCause(FirebaseMessagingException exception) => exception is
    {
        ErrorCode: ErrorCode.Unknown, MessagingErrorCode: null, HttpResponse: null, InnerException: null,
    };

    /// <summary>
    /// Asks again with one validate-only message, which is never delivered: a single send throws the real exception.
    /// Null when the credentials are not the problem.
    /// </summary>
    private static async Task<FirebaseFailure?> FindTokenErrorAsync(FirebaseMessaging messaging, CancellationToken cancellationToken)
    {
        // A cancelled multicast looks the same; the provider reports it as a cancellation.
        if (cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        try
        {
            await messaging.SendAsync(FirebaseStartCheck.CheckMessage(), dryRun: true, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (TokenResponseException exception)
        {
            return FirebaseFailure.From(exception);
        }
#pragma warning disable CA1031 // Only looking for a cause: any other error leaves the first answer as it was.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }
}
