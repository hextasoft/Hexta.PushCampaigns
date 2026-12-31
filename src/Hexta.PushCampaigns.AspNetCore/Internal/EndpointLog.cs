using Hexta.PushCampaigns.Campaigns;
using Microsoft.Extensions.Logging;

namespace Hexta.PushCampaigns.AspNetCore.Internal;

/// <summary>Set-up problems of the endpoints, for the people who run the server.</summary>
internal static partial class EndpointLog
{
    [LoggerMessage(230, LogLevel.Error,
        "{SenderKind} campaigns need the authorization policy \"{Policy}\" (PushCampaigns:Campaigns:Senders:<kind>:Policy), and the application has none of that name. Add it with services.AddAuthorization(x => x.AddPolicy(...)), or turn these campaigns off (Senders:<kind>:Enabled false). The editor answers 403 until then")]
    public static partial void PolicyMissing(ILogger logger, PushSenderKind senderKind, string policy);
}
