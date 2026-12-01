using Microsoft.Extensions.Logging;

namespace Hexta.PushCampaigns.WebPush.Internal;

/// <summary>
/// Web Push provider log messages. Never keys, subscriptions (endpoint paths identify a browser) or message content;
/// only the push service host, which is shared by millions of browsers. Per-recipient messages are Trace only.
/// </summary>
internal static partial class WebPushLog
{
    [LoggerMessage(201, LogLevel.Trace, "Web Push request to {Host} returned {StatusCode}")]
    public static partial void Response(ILogger logger, string host, int statusCode);

    [LoggerMessage(202, LogLevel.Trace, "Web Push request to {Host} failed ({ExceptionType})")]
    public static partial void TransportFailure(ILogger logger, string host, string exceptionType);

    [LoggerMessage(203, LogLevel.Trace, "Web Push subscription not sent: {Reason}")]
    public static partial void SubscriptionSkipped(ILogger logger, string reason);
}
