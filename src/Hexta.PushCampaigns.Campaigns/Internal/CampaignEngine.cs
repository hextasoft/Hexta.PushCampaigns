using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>The configuration-derived helpers, built once from the validated options.</summary>
internal sealed class CampaignEngine
{
    // Read when sending, not here: the delivery options fail validation when no provider is registered, and the
    // editor services work without one.
    private readonly IOptions<PushCampaignsOptions>? _deliveryOptions;

    public CampaignEngine(IOptions<CampaignOptions> options, IOptions<PushCampaignsOptions>? deliveryOptions = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Reading Value runs the validator, so invalid configuration fails here with every problem listed.
        Options = options.Value;
        Languages = new LanguageChooser(Options);
        Rules = new CampaignRules(Options, Languages);
        QuietHours = new QuietHours(Options);
        OpenTokens = new OpenTokens(Options);
        Messages = new CampaignMessages(Options, Languages, OpenTokens);
        _deliveryOptions = deliveryOptions;
    }

    public CampaignOptions Options { get; }

    public LanguageChooser Languages { get; }

    public CampaignRules Rules { get; }

    public QuietHours QuietHours { get; }

    public OpenTokens OpenTokens { get; }

    public CampaignMessages Messages { get; }

    /// <summary>The delivery service's batch limit: campaign notifications are sent in batches no larger.</summary>
    public int MaxNotificationsPerBatch =>
        Math.Max(1, _deliveryOptions?.Value.MaxNotificationsPerBatch ?? new PushCampaignsOptions().MaxNotificationsPerBatch);

    public TimeSpan Lease => TimeSpan.FromSeconds(Options.Dispatcher.LeaseSeconds);

    /// <summary>
    /// The campaign with each picture key turned into an address by the application's picture store (once per send,
    /// so signed addresses are fresh). Without a store, keys are left and the https addresses are used.
    /// </summary>
    public static async Task<PushCampaign> ResolveImagesAsync(PushCampaign campaign, IPushImageStore? images, CancellationToken cancellationToken)
    {
        if (images is null || campaign.Contents.All(x => x.ImageKey is null && x.DarkImageKey is null))
        {
            return campaign;
        }

        var urls = new Dictionary<string, Uri>(StringComparer.Ordinal);
        async Task<Uri?> UrlAsync(string? key, Uri? fallback)
        {
            if (key is null)
            {
                return fallback;
            }

            if (!urls.TryGetValue(key, out var url))
            {
                url = await images.GetUrlAsync(key, cancellationToken).ConfigureAwait(false);
                if (!url.IsAbsoluteUri || url.Scheme != Uri.UriSchemeHttps)
                {
                    throw new InvalidOperationException("The picture store must give https addresses.");
                }

                urls[key] = url;
            }

            return url;
        }

        var contents = new List<CampaignContent>(campaign.Contents.Count);
        foreach (var content in campaign.Contents)
        {
            contents.Add(content with
            {
                ImageUrl = await UrlAsync(content.ImageKey, content.ImageUrl).ConfigureAwait(false),
                DarkImageUrl = await UrlAsync(content.DarkImageKey, content.DarkImageUrl).ConfigureAwait(false),
            });
        }

        return campaign with { Contents = contents };
    }

    public AudiencePlanner Planner(IPushCampaignStore store, TimeProvider time) =>
        new(Options, Rules, Languages, store, time, QuietHours);
}

/// <summary>The package's log messages: ids and counts only, never tokens, text or recipient ids.</summary>
internal static partial class CampaignLog
{
    [LoggerMessage(101, LogLevel.Information,
        "Campaign {CampaignId} sent: {Sent} sent, {Failed} failed, {Skipped} skipped, {Devices} devices")]
    public static partial void CampaignSent(ILogger logger, Guid campaignId, int sent, int failed, int skipped, int devices);

    [LoggerMessage(102, LogLevel.Information, "Campaign {CampaignId} continues at {NotBefore}: {Count} recipients are in their quiet hours")]
    public static partial void CampaignDeferred(ILogger logger, Guid campaignId, int count, DateTimeOffset notBefore);

    [LoggerMessage(103, LogLevel.Warning, "Campaign {CampaignId} cancelled: {SenderKind} campaigns are turned off")]
    public static partial void SenderTurnedOff(ILogger logger, Guid campaignId, PushSenderKind senderKind);

    [LoggerMessage(104, LogLevel.Debug, "Campaign {CampaignId} was taken by another dispatcher")]
    public static partial void CampaignTaken(ILogger logger, Guid campaignId);

    [LoggerMessage(105, LogLevel.Warning,
        "Campaign {CampaignId} resumed after its dispatcher stopped: {Done} recipients already have a result")]
    public static partial void CampaignResumed(ILogger logger, Guid campaignId, int done);

    [LoggerMessage(106, LogLevel.Information,
        "Campaign {CampaignId} stopped after a chunk: it was cancelled or another dispatcher took it")]
    public static partial void CampaignStopped(ILogger logger, Guid campaignId);

    [LoggerMessage(107, LogLevel.Warning,
        "Campaign {CampaignId}: {Count} recipients failed for a passing reason and are tried again at {NotBefore}")]
    public static partial void RecipientsRetried(ILogger logger, Guid campaignId, int count, DateTimeOffset notBefore);

    [LoggerMessage(108, LogLevel.Error,
        "Campaign {CampaignId} could not be sent ({ErrorType}); it is tried again when its lease of {LeaseSeconds} seconds ends. Other campaigns go ahead")]
    public static partial void CampaignFailed(ILogger logger, Guid campaignId, string errorType, int leaseSeconds);

    [LoggerMessage(109, LogLevel.Warning,
        "Campaign {CampaignId}: the picture store could not give the picture's address; the campaign is tried again at {NotBefore}")]
    public static partial void PictureRetried(ILogger logger, Exception error, Guid campaignId, DateTimeOffset notBefore);

    [LoggerMessage(110, LogLevel.Error,
        "Campaign {CampaignId}: the picture store still could not give the picture's address after the retry time (Dispatcher:RetryMinutes); {Count} recipients are recorded as failed and the campaign is finished")]
    public static partial void PictureFailed(ILogger logger, Exception error, Guid campaignId, int count);
}
