using Microsoft.Extensions.Logging;

namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>
/// Sends due campaigns in chunks of recipients, each on their own clock: people inside their quiet hours (in their
/// time zone) are held, and the campaign goes back to the schedule until the earliest of their windows ends. Each
/// campaign is held with a lease renewed after every chunk, and each chunk's results are recorded as soon as it is
/// sent, so a run that stops half-way (a restart, a crash) is resumed by a later run after the lease expires,
/// sending only to recipients with no recorded result. Only the chunk in flight when a run stops can be sent twice.
/// </summary>
internal sealed class PushCampaignDispatcher : IPushCampaignDispatcher
{
    private readonly CampaignEngine _engine;
    private readonly IPushCampaignStore _store;
    private readonly IPushAudienceSource _source;
    private readonly IPushNotificationService _push;
    private readonly TimeProvider _time;
    private readonly ILogger<PushCampaignDispatcher> _logger;
    private readonly IPushImageStore? _images;

    public PushCampaignDispatcher(
        CampaignEngine engine,
        IPushCampaignStore store,
        IPushAudienceSource source,
        IPushNotificationService push,
        TimeProvider time,
        ILogger<PushCampaignDispatcher> logger,
        IPushImageStore? images = null)
    {
        _engine = engine;
        _store = store;
        _source = source;
        _push = push;
        _time = time;
        _logger = logger;
        _images = images;
    }

    public async Task<DispatchReport> DispatchDueAsync(CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow();
        var due = await _store.GetDueCampaignsAsync(now, cancellationToken).ConfigureAwait(false);
        var sent = new List<(Guid, CampaignSummary)>();
        var deferred = new List<(Guid, DateTimeOffset)>();

        foreach (var campaign in due)
        {
            var leaseId = Guid.NewGuid();
            var leaseStart = _time.GetUtcNow();
            if (!await _store.TryLeaseAsync(campaign.Id, leaseId, leaseStart, leaseStart + _engine.Lease, cancellationToken).ConfigureAwait(false))
            {
                CampaignLog.CampaignTaken(_logger, campaign.Id);
                continue;
            }

            if (!_engine.Options.Senders.For(campaign.Sender.Kind).Enabled)
            {
                await _store.TryChangeStatusAsync(campaign.Id, CampaignStatus.Sending, CampaignStatus.Cancelled, cancellationToken).ConfigureAwait(false);
                CampaignLog.SenderTurnedOff(_logger, campaign.Id, campaign.Sender.Kind);
                continue;
            }

            var outcome = await SendAsync(campaign, leaseId, cancellationToken).ConfigureAwait(false);
            if (outcome.Summary is { } summary)
            {
                sent.Add((campaign.Id, summary));
            }
            else if (outcome.HeldUntil is { } until)
            {
                deferred.Add((campaign.Id, until));
            }
        }

        return new DispatchReport(sent, deferred);
    }

    public Task<int> ArchiveOldResultsAsync(CancellationToken cancellationToken = default) =>
        _store.ArchiveResultsAsync(_time.GetUtcNow().AddDays(-_engine.Options.Retention.ResultsDays), cancellationToken);

    /// <summary>
    /// Sends a campaign this run holds. Summary when it finished; the time it waits for when some recipients are in
    /// their quiet hours; neither when it was cancelled or taken part-way.
    /// </summary>
    private async Task<(CampaignSummary? Summary, DateTimeOffset? HeldUntil)> SendAsync(PushCampaign campaign, Guid leaseId, CancellationToken cancellationToken)
    {
        var earlier = await _store.GetResultsAsync(campaign.Id, cancellationToken).ConfigureAwait(false);
        var done = earlier.Select(x => x.RecipientId).ToHashSet(StringComparer.Ordinal);
        if (done.Count > 0)
        {
            CampaignLog.CampaignResumed(_logger, campaign.Id, done.Count);
        }

        var plan = await _engine.Planner(_store, _time)
            .PlanAsync(_source, campaign.Sender, campaign.Audience, campaign.Devices, done, cancellationToken)
            .ConfigureAwait(false);
        await _store.SetTargetedAsync(campaign.Id, done.Count + plan.Targets.Count + plan.Skipped.Count, cancellationToken).ConfigureAwait(false);

        var at = _time.GetUtcNow();
        if (plan.Skipped.Count > 0)
        {
            await _store.AddResultsAsync(
                [.. plan.Skipped.Select(x => new CampaignRecipientResult(campaign.Id, x.RecipientId, RecipientOutcome.Skipped, x.Reason, null, at))],
                cancellationToken).ConfigureAwait(false);
        }

        // People inside their quiet hours wait; nobody is dropped for it.
        var ready = new List<PlannedRecipient>();
        DateTimeOffset? heldUntil = null;
        foreach (var target in plan.Targets)
        {
            var zone = target.Zone ?? _engine.QuietHours.DefaultZone;
            if (_engine.QuietHours.IsQuiet(at, zone))
            {
                var next = _engine.QuietHours.NextAllowed(at, zone);
                heldUntil = heldUntil is null || next < heldUntil ? next : heldUntil;
            }
            else
            {
                ready.Add(target);
            }
        }

        var scope = AudienceScope.For(campaign.Sender);
        var withImages = await CampaignEngine.ResolveImagesAsync(campaign, _images, cancellationToken).ConfigureAwait(false);
        foreach (var chunk in ready.Chunk(_engine.Options.SendChunkSize))
        {
            // Stop at once when the campaign was cancelled or another run took it over.
            if (!await _store.RenewLeaseAsync(campaign.Id, leaseId, _time.GetUtcNow() + _engine.Lease, cancellationToken).ConfigureAwait(false))
            {
                CampaignLog.CampaignStopped(_logger, campaign.Id);
                return (null, null);
            }

            var results = await SendChunkAsync(withImages, scope, chunk, cancellationToken).ConfigureAwait(false);
            await _store.AddResultsAsync(results, cancellationToken).ConfigureAwait(false);
        }

        if (heldUntil is { } until)
        {
            if (await _store.ReleaseLeaseAsync(campaign.Id, leaseId, until, cancellationToken).ConfigureAwait(false))
            {
                CampaignLog.CampaignsDeferred(_logger, plan.Targets.Count - ready.Count, until);
                return (null, until);
            }

            CampaignLog.CampaignStopped(_logger, campaign.Id);
            return (null, null);
        }

        if (!await _store.CompleteSendAsync(campaign.Id, leaseId, _time.GetUtcNow(), cancellationToken).ConfigureAwait(false))
        {
            CampaignLog.CampaignStopped(_logger, campaign.Id);
            return (null, null);
        }

        var all = await _store.GetResultsAsync(campaign.Id, cancellationToken).ConfigureAwait(false);
        var summary = PushCampaignService.Summarise(all, []);
        CampaignLog.CampaignSent(_logger, campaign.Id, summary.Sent, summary.Failed, summary.Skipped.Values.Sum(), plan.DeviceCount);
        return (summary, null);
    }

    private async Task<List<CampaignRecipientResult>> SendChunkAsync(
        PushCampaign campaign,
        AudienceScope scope,
        PlannedRecipient[] chunk,
        CancellationToken cancellationToken)
    {
        var messages = _engine.Messages.Build(campaign, chunk, _time.GetUtcNow()).ToList();
        var succeeded = new HashSet<string>(StringComparer.Ordinal);
        var firstError = new Dictionary<string, PushError?>(StringComparer.Ordinal);
        var okTokens = new List<string>();
        var failedTokens = new List<string>();
        var deadTokens = new List<string>();

        foreach (var slice in messages.Chunk(_engine.MaxNotificationsPerBatch))
        {
            var batch = await _push.SendBatchAsync([.. slice.Select(x => x.Notification)], cancellationToken).ConfigureAwait(false);
            for (var index = 0; index < slice.Length; index++)
            {
                var message = slice[index];
                var result = batch.Results[index];
                if (result.Deliveries.Count == 0)
                {
                    firstError.TryAdd(message.RecipientId, result.Error);
                    continue;
                }

                foreach (var delivery in result.Deliveries)
                {
                    if (delivery.Succeeded)
                    {
                        succeeded.Add(message.RecipientId);
                        okTokens.Add(delivery.Recipient);
                    }
                    else
                    {
                        firstError.TryAdd(message.RecipientId, delivery.Error);

                        // Not registered: the app was removed or the token replaced; the device stops getting
                        // campaigns (kept, marked inactive, until it registers again). Passing problems (rate limits,
                        // provider outages, timeouts) don't count against the device.
                        if (delivery.ShouldRemoveToken)
                        {
                            deadTokens.Add(delivery.Recipient);
                        }
                        else if (delivery.Error is { IsRetryable: false })
                        {
                            failedTokens.Add(delivery.Recipient);
                        }
                    }
                }
            }
        }

        if (okTokens.Count > 0 || failedTokens.Count > 0 || deadTokens.Count > 0)
        {
            await _store.RecordDeviceOutcomesAsync(scope, okTokens, failedTokens, deadTokens, cancellationToken).ConfigureAwait(false);
        }

        var at = _time.GetUtcNow();
        return
        [
            .. chunk.Select(target =>
            {
                var language = _engine.Languages.ContentFor(campaign.Contents, target.Devices[0].Language).Language;
                IReadOnlyList<PushDeviceKind> kinds = [.. target.Devices.Select(x => x.Device.Kind).Distinct().Order()];
                if (succeeded.Contains(target.RecipientId))
                {
                    return new CampaignRecipientResult(campaign.Id, target.RecipientId, RecipientOutcome.Sent, null, null, at, language, kinds);
                }

                var error = firstError.GetValueOrDefault(target.RecipientId);
                return new CampaignRecipientResult(
                    campaign.Id,
                    target.RecipientId,
                    RecipientOutcome.Failed,
                    null,
                    error is null ? "No delivery was reported." : $"{error.Category}: {error.Message}",
                    at,
                    language,
                    kinds,
                    error?.Category ?? PushErrorCategory.Unknown);
            }),
        ];
    }
}
