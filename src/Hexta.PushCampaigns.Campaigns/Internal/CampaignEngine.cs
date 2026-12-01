using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>The configuration-derived helpers, built once from the validated options.</summary>
internal sealed class CampaignEngine
{
    public CampaignEngine(IOptions<CampaignOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Reading Value runs the validator, so invalid configuration fails here with every problem listed.
        Options = options.Value;
        Languages = new LanguageChooser(Options);
        Rules = new CampaignRules(Options, Languages);
        QuietHours = new QuietHours(Options);
        Messages = new CampaignMessages(Options, Languages);
    }

    public CampaignOptions Options { get; }

    public LanguageChooser Languages { get; }

    public CampaignRules Rules { get; }

    public QuietHours QuietHours { get; }

    public CampaignMessages Messages { get; }

    public AudiencePlanner Planner(IPushCampaignStore store, TimeProvider time) =>
        new(Options, Rules, Languages, store, time);
}

/// <summary>The package's log messages: ids and counts only, never tokens, text or recipient ids.</summary>
internal static partial class CampaignLog
{
    [LoggerMessage(101, LogLevel.Information,
        "Campaign {CampaignId} sent: {Sent} sent, {Failed} failed, {Skipped} skipped, {Devices} devices")]
    public static partial void CampaignSent(ILogger logger, Guid campaignId, int sent, int failed, int skipped, int devices);

    [LoggerMessage(102, LogLevel.Information, "{Count} due campaigns held by quiet hours until {NotBefore}")]
    public static partial void CampaignsDeferred(ILogger logger, int count, DateTimeOffset notBefore);

    [LoggerMessage(103, LogLevel.Warning, "Campaign {CampaignId} cancelled: {SenderKind} campaigns are turned off")]
    public static partial void SenderTurnedOff(ILogger logger, Guid campaignId, PushSenderKind senderKind);

    [LoggerMessage(104, LogLevel.Debug, "Campaign {CampaignId} was taken by another dispatcher")]
    public static partial void CampaignTaken(ILogger logger, Guid campaignId);
}
