using Microsoft.Extensions.Logging;

namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>
/// Sends due campaigns outside quiet hours, in chunks of recipients. Each campaign is held with a lease that is
/// renewed after every chunk, and each chunk's results are recorded as soon as it is sent, so a run that stops
/// half-way (a restart, a crash) is resumed by a later run after the lease expires, sending only to recipients with no
/// recorded result. Only the chunk in flight when a run stops can be sent twice.
/// </summary>
internal sealed class PushCampaignDispatcher : IPushCampaignDispatcher
{
    private readonly CampaignEngine _engine;
    private readonly IPushCampaignStore _store;
    private readonly IPushAudienceSource _source;
    private readonly IPushNotificationService _push;
    private readonly TimeProvider _time;
    private readonly ILogger<PushCampaignDispatcher> _logger;

    public PushCampaignDispatcher(
        CampaignEngine engine,
        IPushCampaignStore store,
        IPushAudienceSource source,
        IPushNotificationService push,
        TimeProvider time,
        ILogger<PushCampaignDispatcher> logger)
    {
        _engine = engine;
        _store = store;
        _source = source;
        _push = push;
        _time = time;
        _logger = logger;
    }

    public async Task<DispatchReport> DispatchDueAsync(CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow();
        var due = await _store.GetDueCampaignsAsync(now, cancellationToken).ConfigureAwait(false);
        var sent = new List<(Guid, CampaignSummary)>();
        var deferred = new List<(Guid, DateTimeOffset)>();
        if (due.Count == 0)
        {
            return new DispatchReport(sent, deferred);
        }

        if (_engine.QuietHours.IsQuiet(now))
        {
            var notBefore = _engine.QuietHours.NextAllowed(now);
            foreach (var campaign in due)
            {
                // A half-sent campaign keeps its expired lease and is picked up again after the window.
                if (campaign.Status == CampaignStatus.Scheduled)
                {
                    await _store.TryDeferAsync(campaign.Id, notBefore, cancellationToken).ConfigureAwait(false);
                }

                deferred.Add((campaign.Id, notBefore));
            }

            CampaignLog.CampaignsDeferred(_logger, due.Count, notBefore);
            return new DispatchReport(sent, deferred);
        }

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

            if (await SendAsync(campaign, leaseId, cancellationToken).ConfigureAwait(false) is { } summary)
            {
                sent.Add((campaign.Id, summary));
            }
        }

        return new DispatchReport(sent, deferred);
    }

    /// <summary>Sends a campaign this run holds; null when it was cancelled or taken part-way.</summary>
    private async Task<CampaignSummary?> SendAsync(PushCampaign campaign, Guid leaseId, CancellationToken cancellationToken)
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

        var at = _time.GetUtcNow();
        if (plan.Skipped.Count > 0)
        {
            await _store.AddResultsAsync(
                [.. plan.Skipped.Select(x => new CampaignRecipientResult(campaign.Id, x.RecipientId, RecipientOutcome.Skipped, x.Reason, null, at))],
                cancellationToken).ConfigureAwait(false);
        }

        var scope = AudienceScope.For(campaign.Sender);
        foreach (var chunk in plan.Targets.Chunk(_engine.Options.SendChunkSize))
        {
            // Stop at once when the campaign was cancelled or another run took it over.
            if (!await _store.RenewLeaseAsync(campaign.Id, leaseId, _time.GetUtcNow() + _engine.Lease, cancellationToken).ConfigureAwait(false))
            {
                CampaignLog.CampaignStopped(_logger, campaign.Id);
                return null;
            }

            var results = await SendChunkAsync(campaign, scope, chunk, cancellationToken).ConfigureAwait(false);
            await _store.AddResultsAsync(results, cancellationToken).ConfigureAwait(false);
        }

        var sentAt = _time.GetUtcNow();
        if (!await _store.CompleteSendAsync(campaign.Id, leaseId, sentAt, cancellationToken).ConfigureAwait(false))
        {
            CampaignLog.CampaignStopped(_logger, campaign.Id);
            return null;
        }

        var all = await _store.GetResultsAsync(campaign.Id, cancellationToken).ConfigureAwait(false);
        var summary = PushCampaignService.Summarise(all, []);
        CampaignLog.CampaignSent(_logger, campaign.Id, summary.Sent, summary.Failed, summary.Skipped.Values.Sum(), plan.DeviceCount);
        return summary;
    }

    private async Task<List<CampaignRecipientResult>> SendChunkAsync(
        PushCampaign campaign,
        AudienceScope scope,
        PlannedRecipient[] chunk,
        CancellationToken cancellationToken)
    {
        var messages = _engine.Messages.Build(campaign, chunk, _time.GetUtcNow()).ToList();
        var succeeded = new HashSet<string>(StringComparer.Ordinal);
        var firstError = new Dictionary<string, string>(StringComparer.Ordinal);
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
                    firstError.TryAdd(message.RecipientId, Describe(result.Error));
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
                        firstError.TryAdd(message.RecipientId, Describe(delivery.Error));
                        (delivery.ShouldRemoveToken ? deadTokens : failedTokens).Add(delivery.Recipient);
                    }
                }
            }
        }

        foreach (var token in deadTokens)
        {
            await _store.RemoveDeviceAsync(scope, token, cancellationToken).ConfigureAwait(false);
        }

        if (okTokens.Count > 0 || failedTokens.Count > 0)
        {
            await _store.RecordDeviceOutcomesAsync(scope, okTokens, failedTokens, cancellationToken).ConfigureAwait(false);
        }

        var at = _time.GetUtcNow();
        return
        [
            .. chunk.Select(target =>
            {
                var language = _engine.Languages.ContentFor(campaign.Contents, target.Devices[0].Language).Language;
                IReadOnlyList<PushDeviceKind> kinds = [.. target.Devices.Select(x => x.Device.Kind).Distinct().Order()];
                return succeeded.Contains(target.RecipientId)
                    ? new CampaignRecipientResult(campaign.Id, target.RecipientId, RecipientOutcome.Sent, null, null, at, language, kinds)
                    : new CampaignRecipientResult(
                        campaign.Id,
                        target.RecipientId,
                        RecipientOutcome.Failed,
                        null,
                        firstError.GetValueOrDefault(target.RecipientId, "No delivery was reported."),
                        at,
                        language,
                        kinds);
            }),
        ];
    }

    private static string Describe(PushError? error) =>
        error is null ? "Unknown error." : $"{error.Category}: {error.Message}";
}
