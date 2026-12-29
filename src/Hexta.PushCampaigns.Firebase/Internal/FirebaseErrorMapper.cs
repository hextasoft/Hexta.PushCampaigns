using FirebaseAdmin;
using FirebaseAdmin.Messaging;

namespace Hexta.PushCampaigns.Firebase.Internal;

/// <summary>
/// Maps Firebase errors to <see cref="PushError"/>. See docs/architecture.md section 6 and ADR 0009.
/// Messages are fixed library text: never Firebase's own message, which can contain the token.
/// </summary>
internal static class FirebaseErrorMapper
{
    /// <summary>FCM asks for at least one minute before retrying a QUOTA_EXCEEDED (429) without a Retry-After header.</summary>
    public static readonly TimeSpan DefaultQuotaRetryAfter = TimeSpan.FromSeconds(60);

    public static PushError Map(FirebaseFailure failure) =>
        MapTokenError(failure) ?? MapMessagingCode(failure) ?? (failure.IsTransportFailure ? MapTransport(failure) : MapPlatformCode(failure));

    /// <summary>
    /// A device of another project, before any device got a push with this key: the key may be the wrong one, so the
    /// device is kept (ADR 0020).
    /// </summary>
    public static PushError OtherProjectBeforeKeyWorked() => Error(
        PushErrorCategory.AuthenticationFailed,
        "The device token belongs to a different Firebase project than the server's key. The device is kept, because the key may be the wrong one.",
        "SenderIdMismatch");

    /// <summary>True when Google refused the credentials, and not when its token server had a passing problem.</summary>
    public static bool IsKeyRefused(FirebaseFailure failure) =>
        failure is { TokenError: not null, HttpStatus: not (408 or 429 or >= 500) };

    private static PushError? MapTokenError(FirebaseFailure failure) => failure.TokenError is not { } code
        ? null
        : IsKeyRefused(failure)
            ? Error(
                PushErrorCategory.AuthenticationFailed,
                "Google refused the Firebase key. It may be deleted or disabled, or the server's clock may be wrong.",
                code)
            : Error(PushErrorCategory.ProviderUnavailable, "Google's sign-in service is temporarily unavailable.", code);

    private static PushError? MapMessagingCode(FirebaseFailure failure) => failure.MessagingCode switch
    {
        MessagingErrorCode.Unregistered => Error(
            PushErrorCategory.TokenNotRegistered, "The device token is no longer registered.", "Unregistered"),

        // The token was issued for another Firebase project: it can never receive this project's messages (ADR 0009).
        MessagingErrorCode.SenderIdMismatch => Error(
            PushErrorCategory.TokenNotRegistered, "The device token belongs to a different Firebase project.", "SenderIdMismatch"),

        // FCM uses INVALID_ARGUMENT for bad tokens and bad payloads alike; the token is kept (ADR 0008, decision 5).
        MessagingErrorCode.InvalidArgument => Error(
            PushErrorCategory.ProviderRejected, "Firebase rejected the message as invalid.", "InvalidArgument"),

        MessagingErrorCode.QuotaExceeded => Error(
            PushErrorCategory.RateLimited, "Firebase sending quota exceeded.", "QuotaExceeded",
            retryAfter: failure.RetryAfter ?? DefaultQuotaRetryAfter),

        // HTTP 503: the Firebase SDK has already retried it (up to 4 times), so the library must not retry again.
        MessagingErrorCode.Unavailable => Error(
            PushErrorCategory.ProviderUnavailable, "Firebase is temporarily unavailable.", "Unavailable",
            retryAfter: failure.RetryAfter, providerRetried: true),

        // HTTP 500: the Firebase SDK does not retry it, so the library may.
        MessagingErrorCode.Internal => Error(
            PushErrorCategory.ProviderUnavailable, "Firebase had an internal error.", "Internal",
            retryAfter: failure.RetryAfter),

        MessagingErrorCode.ThirdPartyAuthError => Error(
            PushErrorCategory.AuthenticationFailed,
            "The APNs certificate or web push key in the Firebase project is missing or invalid.",
            "ThirdPartyAuthError"),

        _ => null,
    };

    /// <summary>No HTTP response arrived. The Firebase SDK retries these itself before giving up.</summary>
    private static PushError MapTransport(FirebaseFailure failure) => failure.PlatformCode == ErrorCode.DeadlineExceeded
        ? Error(PushErrorCategory.Timeout, "The connection to Firebase timed out.", "DeadlineExceeded", providerRetried: true)
        : Error(PushErrorCategory.NetworkFailure, "Firebase could not be reached.", failure.PlatformCode.ToString(), providerRetried: true);

    private static PushError MapPlatformCode(FirebaseFailure failure)
    {
        var code = failure.PlatformCode.ToString();
        return failure.PlatformCode switch
        {
            ErrorCode.InvalidArgument or ErrorCode.FailedPrecondition or ErrorCode.OutOfRange or
                ErrorCode.NotFound or ErrorCode.Conflict or ErrorCode.AlreadyExists =>
                Error(PushErrorCategory.ProviderRejected, "Firebase rejected the request.", code),
            ErrorCode.Unauthenticated =>
                Error(PushErrorCategory.AuthenticationFailed, "Firebase rejected the credentials.", code),
            ErrorCode.PermissionDenied =>
                Error(PushErrorCategory.AuthorizationFailed, "The credentials lack permission to send with Firebase Cloud Messaging.", code),
            ErrorCode.ResourceExhausted =>
                Error(PushErrorCategory.RateLimited, "Firebase sending quota exceeded.", code,
                    retryAfter: failure.RetryAfter ?? DefaultQuotaRetryAfter),
            ErrorCode.Unavailable =>
                Error(PushErrorCategory.ProviderUnavailable, "Firebase is temporarily unavailable.", code,
                    retryAfter: failure.RetryAfter, providerRetried: failure.HttpStatus == 503),
            ErrorCode.Internal or ErrorCode.DataLoss or ErrorCode.Aborted =>
                Error(PushErrorCategory.ProviderUnavailable, "Firebase had an internal error.", code,
                    retryAfter: failure.RetryAfter),
            ErrorCode.DeadlineExceeded =>
                Error(PushErrorCategory.Timeout, "Firebase did not answer in time.", code),
            _ => Error(PushErrorCategory.Unknown, "Firebase returned an unexpected error.", code),
        };
    }

    private static PushError Error(
        PushErrorCategory category,
        string message,
        string providerCode,
        TimeSpan? retryAfter = null,
        bool providerRetried = false) =>
        new(category, message) { ProviderCode = providerCode, RetryAfter = retryAfter, ProviderRetried = providerRetried };
}
