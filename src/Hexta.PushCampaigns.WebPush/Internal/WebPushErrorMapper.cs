namespace Hexta.PushCampaigns.WebPush.Internal;

/// <summary>
/// Maps push service responses to <see cref="PushError"/> (ADR 0012, decision 8). Messages are fixed library text;
/// the response body, which can echo the endpoint, is never read.
/// </summary>
internal static class WebPushErrorMapper
{
    public static PushError FromStatus(int status, TimeSpan? retryAfter) => status switch
    {
        // RFC 8030 section 7.3: 404 and 410 mean the subscription has expired or the user unsubscribed.
        404 => Error(PushErrorCategory.TokenNotRegistered, "The browser subscription no longer exists.", "NotFound"),
        410 => Error(PushErrorCategory.TokenNotRegistered, "The browser subscription no longer exists.", "Gone"),

        // The message was refused; the subscription is fine, so it is kept.
        413 => Error(PushErrorCategory.ProviderRejected, "The push service refused the message as too large.", "PayloadTooLarge"),

        429 => Error(PushErrorCategory.RateLimited, "The push service is limiting how fast messages are sent.", "TooManyRequests", retryAfter),

        400 => Error(PushErrorCategory.ProviderRejected, "The push service rejected the request as invalid.", "BadRequest"),

        // VAPID refused: wrong keys, or the subscription was created with a different public key.
        401 => Error(PushErrorCategory.AuthenticationFailed, "The push service rejected the VAPID authorization.", "Unauthorized"),
        403 => Error(PushErrorCategory.AuthenticationFailed, "The push service rejected the VAPID authorization.", "Forbidden"),

        >= 500 and <= 599 => Error(
            PushErrorCategory.ProviderUnavailable, "The push service is temporarily unavailable.", $"Http{status}", retryAfter),

        >= 400 and <= 499 => Error(PushErrorCategory.ProviderRejected, "The push service rejected the request.", $"Http{status}"),

        _ => Error(PushErrorCategory.Unknown, "The push service returned an unexpected response.", $"Http{status}"),
    };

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
