namespace Hexta.PushCampaigns;

/// <summary>Options for sending. Validated when the application starts.</summary>
public sealed class PushCampaignsOptions
{
    /// <summary>The default configuration section name: "PushCampaigns".</summary>
    public const string SectionName = "PushCampaigns";

    /// <summary>Provider calls running at once within one SendAsync or SendBatchAsync call. 1 to 64; default 2.</summary>
    public int MaxConcurrency { get; set; } = 2;

    /// <summary>Device tokens per provider call, capped at the provider's own maximum. 1 to 10,000; default 250 (ADR 0010).</summary>
    public int ChunkSize { get; set; } = 250;

    /// <summary>The most tokens in one many-devices notification. 1 to 1,000,000; default 10,000.</summary>
    public int MaxDevicesPerSend { get; set; } = 10_000;

    /// <summary>The most notifications in one SendBatchAsync call. 1 to 100,000; default 1,000.</summary>
    public int MaxNotificationsPerBatch { get; set; } = 1_000;

    /// <summary>The time limit for one provider call. 100 ms to 10 minutes; default 120 seconds (ADR 0010).</summary>
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(120);

    /// <summary>Retry settings for temporary failures.</summary>
    public PushRetryOptions Retry { get; set; } = new();

    /// <summary>
    /// The provider (by <see cref="IPushNotificationProvider.Name"/>, ignoring case) that sends to topics, conditions and
    /// devices that name no provider. Required when more than one provider is registered; optional with one, where it
    /// must name that provider. Null by default (ADR 0015).
    /// </summary>
    public string? DefaultProvider { get; set; }
}

/// <summary>Retry settings for temporary failures (rate limiting, provider unavailable, network).</summary>
public sealed class PushRetryOptions
{
    /// <summary>Retries after the first attempt. 0 turns retrying off. 0 to 10; default 2.</summary>
    public int MaxRetries { get; set; } = 2;

    /// <summary>The first backoff step; it doubles on each retry, with random jitter. Default 1 second.</summary>
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The longest wait before a retry, up to 10 minutes; default 30 seconds. When a provider asks to wait longer
    /// (Retry-After), the library does not wait: the result says the error is retryable and when.
    /// </summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Retry attempts that timed out. Off by default, because the message may already have been delivered.</summary>
    public bool RetryOnTimeout { get; set; }
}
