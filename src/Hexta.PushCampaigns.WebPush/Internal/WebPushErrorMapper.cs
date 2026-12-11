namespace Hexta.PushCampaigns.WebPush.Internal;

/// <summary>
/// Maps push service responses to <see cref="PushError"/> (ADR 0012, decision 8). Messages are fixed library text;
/// the response body, which can echo the endpoint, is never put in results or logs (the provider only looks for "JWT"
/// in the first 1 KB of a 401/403 answer).
/// </summary>
internal static class WebPushErrorMapper
{
    /// <summary>A 429 without Retry-After waits a minute, as the Firebase provider does (ADR 0012, decision 8).</summary>
    public static readonly TimeSpan DefaultRateLimitRetryAfter = TimeSpan.FromSeconds(60);

    public static PushError FromStatus(int status, TimeSpan? retryAfter) => status switch
    {
        // RFC 8030 section 7.3: 404 and 410 mean the subscription has expired or the user unsubscribed.
        404 => Error(PushErrorCategory.TokenNotRegistered, "The browser subscription no longer exists.", "NotFound"),
        410 => Error(PushErrorCategory.TokenNotRegistered, "The browser subscription no longer exists.", "Gone"),

        // The message was refused; the subscription is fine, so it is kept.
        413 => Error(PushErrorCategory.ProviderRejected, "The push service refused the message as too large.", "PayloadTooLarge"),

        429 => Error(PushErrorCategory.RateLimited, "The push service is limiting how fast messages are sent.", "TooManyRequests",
            retryAfter ?? DefaultRateLimitRetryAfter),

        400 => Error(PushErrorCategory.ProviderRejected, "The push service rejected the request as invalid.", "BadRequest"),

        // 401: the VAPID authorization itself was refused.
        401 => AuthorizationRefused(401),

        // 403 for one subscription: it was made with a different VAPID public key, so it can never receive this
        // server's messages (like Firebase's SenderIdMismatch). The provider turns it back into AuthorizationRefused
        // when the answer names the JWT or when every recipient in the call was refused (ADR 0012, decision 8), and
        // into RefusedBeforeKeysWorked at a push service that hasn't accepted this server's keys since start-up.
        403 => Error(
            PushErrorCategory.TokenNotRegistered, "The browser subscription was made with a different VAPID key.", "Forbidden"),

        >= 500 and <= 599 => Error(
            PushErrorCategory.ProviderUnavailable, "The push service is temporarily unavailable.", $"Http{status}", retryAfter),

        >= 400 and <= 499 => Error(PushErrorCategory.ProviderRejected, "The push service rejected the request.", $"Http{status}"),

        _ => Error(PushErrorCategory.Unknown, "The push service returned an unexpected response.", $"Http{status}"),
    };

    /// <summary>This server's VAPID authorization was refused: wrong keys or an invalid token. Subscriptions are kept.</summary>
    public static PushError AuthorizationRefused(int status) => Error(
        PushErrorCategory.AuthenticationFailed,
        "The push service rejected the VAPID authorization.",
        status == 401 ? "Unauthorized" : "Forbidden");

    /// <summary>
    /// A 403 from a push service that hasn't yet accepted this server's VAPID keys: it may be our keys (for example
    /// after a key change), so the subscription is kept.
    /// </summary>
    public static PushError RefusedBeforeKeysWorked() => Error(
        PushErrorCategory.AuthenticationFailed,
        "The push service refused the message before this server's VAPID key had worked there; the subscription is kept.",
        "Forbidden");

    public static PushError InvalidSubscription() =>
        Error(PushErrorCategory.InvalidToken, "The token is not a valid Web Push subscription.", "InvalidSubscription");

    public static PushError EndpointNotAllowed() =>
        Error(PushErrorCategory.InvalidToken, "The subscription's endpoint is not an allowed push service.", "EndpointNotAllowed");

    public static PushError NetworkFailure() =>
        Error(PushErrorCategory.NetworkFailure, "The push service could not be reached.", "NetworkFailure");

    public static PushError Timeout() =>
        Error(PushErrorCategory.Timeout, "The push service did not answer in time.", "Timeout");

    private static PushError Error(PushErrorCategory category, string message, string providerCode, TimeSpan? retryAfter = null) =>
        new(category, message) { ProviderCode = providerCode, RetryAfter = retryAfter };
}
