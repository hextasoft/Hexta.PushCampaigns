using Microsoft.Extensions.Logging;

namespace Hexta.PushCampaigns.Internal;

/// <summary>
/// The library's log messages. They carry provider names, target kinds, counts and timings only: never device tokens,
/// topic names, conditions, titles, bodies or data.
/// </summary>
internal static partial class Log
{
    [LoggerMessage(1, LogLevel.Debug,
        "Push sent through {Provider} to {TargetKind}: {Recipients} recipients, {Succeeded} succeeded, {Failed} failed in {ElapsedMs} ms")]
    public static partial void SendCompleted(
        ILogger logger, string provider, string targetKind, int recipients, int succeeded, int failed, long elapsedMs);

    [LoggerMessage(2, LogLevel.Warning,
        "Push through {Provider} to {TargetKind} had failures: {Failed} of {Recipients} recipients failed ({Categories})")]
    public static partial void SendHadFailures(
        ILogger logger, string provider, string targetKind, int failed, int recipients, string categories);

    [LoggerMessage(3, LogLevel.Debug, "Push to {TargetKind} rejected before sending: {Category}")]
    public static partial void SendRejected(ILogger logger, string targetKind, PushErrorCategory category);

    [LoggerMessage(4, LogLevel.Information,
        "Push batch through {Provider}: {Notifications} notifications, {Succeeded} succeeded, {Failed} failed in {ElapsedMs} ms")]
    public static partial void BatchCompleted(
        ILogger logger, string provider, int notifications, int succeeded, int failed, long elapsedMs);

    [LoggerMessage(5, LogLevel.Debug,
        "Retrying {Recipients} recipients through {Provider} (retry {Retry} of {MaxRetries}) after {DelayMs} ms")]
    public static partial void RetryScheduled(
        ILogger logger, int recipients, string provider, int retry, int maxRetries, long delayMs);

    [LoggerMessage(6, LogLevel.Debug,
        "Not retrying {Recipients} recipients in-process: {Provider} asked to wait {RetryAfterMs} ms, longer than MaxRetryDelay")]
    public static partial void RetryAfterTooLong(ILogger logger, int recipients, string provider, long retryAfterMs);

    [LoggerMessage(7, LogLevel.Debug, "Provider call to {Provider} timed out after {TimeoutMs} ms")]
    public static partial void AttemptTimedOut(ILogger logger, string provider, long timeoutMs);

    [LoggerMessage(8, LogLevel.Debug,
        "{Recipients} recipients for {Provider} rejected before sending: {Category}")]
    public static partial void RecipientsRejected(ILogger logger, int recipients, string provider, PushErrorCategory category);
}
