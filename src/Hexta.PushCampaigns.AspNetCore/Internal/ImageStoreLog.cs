using Hexta.PushCampaigns.Campaigns;
using Microsoft.Extensions.Logging;

namespace Hexta.PushCampaigns.AspNetCore.Internal;

/// <summary>Picture storage problems, for the people who run the server. The exception's message says what to correct.</summary>
internal static partial class ImageStoreLog
{
    [LoggerMessage(220, LogLevel.Error, "Picture storage failed ({Reason}): {Problem}")]
    public static partial void Failed(ILogger logger, PushImageStoreErrorReason reason, string problem, Exception error);

    [LoggerMessage(221, LogLevel.Warning, "Campaign {CampaignId} is shown without its picture address, because the picture storage failed ({Reason}): {Problem}")]
    public static partial void NoAddress(ILogger logger, Guid campaignId, PushImageStoreErrorReason reason, string problem, Exception error);
}
