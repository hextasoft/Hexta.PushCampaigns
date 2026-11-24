namespace Hexta.PushCampaigns;

/// <summary>
/// What went wrong with a send, in provider-neutral terms. The message is safe to show and to log: it never contains
/// tokens, credentials or notification content.
/// </summary>
public sealed class PushError
{
    /// <summary>Creates an error. <see cref="IsRetryable"/> starts with the category's default.</summary>
    /// <param name="category">The kind of failure.</param>
    /// <param name="message">A short, safe description.</param>
    /// <exception cref="ArgumentException"><paramref name="message"/> is null, empty or white space.</exception>
    public PushError(PushErrorCategory category, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        Category = category;
        Message = message;
        IsRetryable = IsRetryableByDefault(category);
    }

    /// <summary>The kind of failure.</summary>
    public PushErrorCategory Category { get; }

    /// <summary>A short, safe description chosen by the library or the provider.</summary>
    public string Message { get; }

    /// <summary>The provider's own error code, for example "Unregistered", for diagnostics.</summary>
    public string? ProviderCode { get; init; }

    /// <summary>
    /// Whether sending the same message again later may succeed. Defaults from the category: true for
    /// <see cref="PushErrorCategory.RateLimited"/>, <see cref="PushErrorCategory.ProviderUnavailable"/>,
    /// <see cref="PushErrorCategory.NetworkFailure"/> and <see cref="PushErrorCategory.Timeout"/>.
    /// </summary>
    public bool IsRetryable { get; init; }

    /// <summary>How long the provider asked to wait before trying again, if it said.</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>
    /// True when the provider or its SDK already retried this failure. The library then does not retry it again,
    /// so requests are not multiplied.
    /// </summary>
    public bool ProviderRetried { get; init; }

    /// <summary>Returns the category, provider code and message.</summary>
    public override string ToString() =>
        ProviderCode is null ? $"{Category}: {Message}" : $"{Category} ({ProviderCode}): {Message}";

    internal static bool IsRetryableByDefault(PushErrorCategory category) => category is
        PushErrorCategory.RateLimited or
        PushErrorCategory.ProviderUnavailable or
        PushErrorCategory.NetworkFailure or
        PushErrorCategory.Timeout;
}

/// <summary>Kinds of send failure. New values may be added in minor versions; treat unknown values like <see cref="Unknown"/>.</summary>
public enum PushErrorCategory
{
    /// <summary>A failure the provider could not classify.</summary>
    Unknown = 0,

    /// <summary>The notification is not valid (missing content, bad URI, payload too large, reserved data key…). Nothing was sent.</summary>
    InvalidRequest,

    /// <summary>The provider cannot send to this kind of target. Nothing was sent.</summary>
    NotSupported,

    /// <summary>The provider rejected the credentials.</summary>
    AuthenticationFailed,

    /// <summary>The credentials are valid but lack permission.</summary>
    AuthorizationFailed,

    /// <summary>The device token is empty or malformed. Not flagged for removal: it may come from a bug in the caller.</summary>
    InvalidToken,

    /// <summary>The device token is no longer registered (app uninstalled, token expired, or issued for another project). Delete it.</summary>
    TokenNotRegistered,

    /// <summary>The provider is throttling requests. Retry after <see cref="PushError.RetryAfter"/>.</summary>
    RateLimited,

    /// <summary>The provider is temporarily unavailable or had an internal error.</summary>
    ProviderUnavailable,

    /// <summary>The provider could not be reached.</summary>
    NetworkFailure,

    /// <summary>The provider did not answer in time. The message may still have been delivered.</summary>
    Timeout,

    /// <summary>The provider rejected the message for this recipient. Retrying unchanged will not help.</summary>
    ProviderRejected,
}
