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

    [LoggerMessage(204, LogLevel.Warning, "Web Push: {Host} refused the VAPID authorization for all {Count} recipients of one call; subscriptions are kept. Check the PushCampaigns:WebPush keys and subject")]
    public static partial void AuthorizationRefusedForAll(ILogger logger, int count, string host);

    [LoggerMessage(205, LogLevel.Warning, "Web Push: {Host} answered {StatusCode} saying the VAPID token is invalid; subscriptions are kept. Check the PushCampaigns:WebPush keys and subject")]
    public static partial void JwtRejected(ILogger logger, string host, int statusCode);

    [LoggerMessage(206, LogLevel.Warning, "Web Push: {Host} refused {Count} subscriptions with 403 before this server's VAPID keys had worked there since start-up; they are kept. If the PushCampaigns:WebPush keys were changed, browsers that subscribed with the old keys can't receive messages until they subscribe again")]
    public static partial void RefusedBeforeKeysWorked(ILogger logger, string host, int count);
}
