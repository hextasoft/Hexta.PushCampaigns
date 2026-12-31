using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;

namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>
/// Sends due campaigns in chunks of recipients, each on their own clock: people inside their quiet hours (in their
/// time zone) are held, and the campaign goes back to the schedule until the earliest of their windows ends. Each
/// campaign is held with a lease renewed after every chunk, and each chunk's results are recorded as soon as it is
/// sent, so a run that stops half-way (a restart, a crash) is resumed by a later run after the lease expires,
/// sending only to recipients with no recorded result. Only the chunk in flight when a run stops can be sent twice.
/// People whose push failed for a passing reason get no result yet, so a later run tries them again (ADR 0019).
/// </summary>
internal sealed class PushCampaignDispatcher : IPushCampaignDispatcher
{
    /// <summary>The shortest wait before people are tried again: each try plans the whole audience once more.</summary>
    internal static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);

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
        var errors = new List<Exception>();

        foreach (var campaign in due)
        {
            try
            {
                var outcome = await LeaseAndSendAsync(campaign, cancellationToken).ConfigureAwait(false);
                if (outcome.Summary is { } summary)
                {
                    sent.Add((campaign.Id, summary));
                }
                else if (outcome.HeldUntil is { } until)
                {
                    deferred.Add((campaign.Id, until));
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
#pragma warning disable CA1031 // One campaign's error must not hold up the others; it is thrown after them.
            catch (Exception error)
#pragma warning restore CA1031
            {
                CampaignLog.CampaignFailed(_logger, campaign.Id, error.GetType().Name, _engine.Options.Dispatcher.LeaseSeconds);
                errors.Add(error);
            }
        }

        if (errors.Count == 1)
        {
            ExceptionDispatchInfo.Throw(errors[0]);
        }

        return errors.Count == 0
            ? new DispatchReport(sent, deferred)
            : throw new AggregateException("Several campaigns could not be sent.", errors);
    }

    private async Task<(CampaignSummary? Summary, DateTimeOffset? HeldUntil)> LeaseAndSendAsync(PushCampaign campaign, CancellationToken cancellationToken)
    {
        var leaseId = Guid.NewGuid();
        var leaseStart = _time.GetUtcNow();
        if (!await _store.TryLeaseAsync(campaign.Id, leaseId, leaseStart, leaseStart + _engine.Lease, cancellationToken).ConfigureAwait(false))
        {
            CampaignLog.CampaignTaken(_logger, campaign.Id);
            return (null, null);
        }

        if (!_engine.Options.Senders.For(campaign.Sender.Kind).Enabled)
        {
            await _store.TryChangeStatusAsync(campaign.Id, CampaignStatus.Sending, CampaignStatus.Cancelled, cancellationToken).ConfigureAwait(false);
            CampaignLog.SenderTurnedOff(_logger, campaign.Id, campaign.Sender.Kind);
            return (null, null);
        }

        return await SendAsync(campaign, leaseId, cancellationToken).ConfigureAwait(false);
    }

    public Task<int> ArchiveOldResultsAsync(CancellationToken cancellationToken = default) =>
        _store.ArchiveResultsAsync(_time.GetUtcNow().AddDays(-_engine.Options.Retention.ResultsDays), cancellationToken);

    /// <summary>
    /// Sends a campaign this run holds. Summary when it finished; the time it waits for when some recipients are in
    /// their quiet hours or are tried again; neither when it was cancelled or taken part-way.
    /// </summary>
    private async Task<(CampaignSummary? Summary, DateTimeOffset? HeldUntil)> SendAsync(PushCampaign campaign, Guid leaseId, CancellationToken cancellationToken)
    {
        var earlier = await _store.GetResultsAsync(campaign.Id, cancellationToken).ConfigureAwait(false);
        var done = earlier.Select(x => x.RecipientId).ToHashSet(StringComparer.Ordinal);
        if (campaign.Status == CampaignStatus.Sending)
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
        var retried = 0;
        DateTimeOffset? retryAt = null;
        var withImages = campaign;
        if (ready.Count > 0)
        {
            try
            {
                withImages = await CampaignEngine.ResolveImagesAsync(campaign, _images, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
#pragma warning disable CA1031 // Any picture store failure holds the campaign, then fails it; it never loops forever.
            catch (Exception error)
#pragma warning restore CA1031
            {
                return await PictureFailedAsync(campaign, leaseId, plan, error, cancellationToken).ConfigureAwait(false);
            }
        }

        foreach (var chunk in ready.Chunk(_engine.Options.SendChunkSize))
        {
            // Stop at once when the campaign was cancelled or another run took it over.
            if (!await _store.RenewLeaseAsync(campaign.Id, leaseId, _time.GetUtcNow() + _engine.Lease, cancellationToken).ConfigureAwait(false))
            {
                CampaignLog.CampaignStopped(_logger, campaign.Id);
                return (null, null);
            }

            var (results, waits) = await SendChunkAsync(withImages, scope, chunk, at, cancellationToken).ConfigureAwait(false);
            if (results.Count > 0)
            {
                await _store.AddResultsAsync(results, cancellationToken).ConfigureAwait(false);
            }

            if (waits.Count > 0)
            {
                retried += waits.Count;
                var next = _time.GetUtcNow() + waits.Max();
                retryAt = retryAt is null || next > retryAt ? next : retryAt;
            }
        }

        // The whole campaign continues at one time. People to try again decide it, so a provider that asked for a pause
        // gets it; quiet hours that end a little earlier wait with them.
        if ((retryAt ?? heldUntil) is { } until)
        {
            if (await _store.ReleaseLeaseAsync(campaign.Id, leaseId, until, cancellationToken).ConfigureAwait(false))
            {
                if (retried > 0)
                {
                    CampaignLog.RecipientsRetried(_logger, campaign.Id, retried, until);
                }

                if (heldUntil is not null)
                {
                    CampaignLog.CampaignDeferred(_logger, campaign.Id, plan.Targets.Count - ready.Count, until);
                }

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

    /// <summary>
    /// The picture store could not give a picture's address. Within the retry time (Dispatcher:RetryMinutes, counted
    /// from when the campaign was due; a first run always gets one more try) the campaign waits and is tried again;
    /// after it, everyone still to send to is recorded as failed with the reason, and the campaign is finished, so it
    /// never stays "sending" and is never tried at every lease.
    /// </summary>
    private async Task<(CampaignSummary? Summary, DateTimeOffset? HeldUntil)> PictureFailedAsync(
        PushCampaign campaign,
        Guid leaseId,
        AudiencePlan plan,
        Exception error,
        CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        var window = TimeSpan.FromMinutes(_engine.Options.Dispatcher.RetryMinutes);
        var wait = window < RetryDelay ? window : RetryDelay;
        var due = _engine.QuietHours.NextAllowed(campaign.ScheduledFor ?? campaign.CreatedAt, _engine.QuietHours.DefaultZone);
        if (window > TimeSpan.Zero && (campaign.NotBefore is null || now + wait <= due + window))
        {
            var until = now + wait;
            if (await _store.ReleaseLeaseAsync(campaign.Id, leaseId, until, cancellationToken).ConfigureAwait(false))
            {
                CampaignLog.PictureRetried(_logger, error, campaign.Id, until);
                return (null, until);
            }

            CampaignLog.CampaignStopped(_logger, campaign.Id);
            return (null, null);
        }

        var cause = error is PushImageStoreException store ? store.Reason.ToString() : error.GetType().Name;
        var reason = $"{PushErrorCategory.Unknown}: The picture could not be prepared ({cause}). Check the picture store.";
        var at = _time.GetUtcNow();
        if (plan.Targets.Count > 0)
        {
            await _store.AddResultsAsync(
                [
                    .. plan.Targets.Select(target => new CampaignRecipientResult(
                        campaign.Id,
                        target.RecipientId,
                        RecipientOutcome.Failed,
                        null,
                        reason,
                        at,
                        _engine.Languages.ContentFor(campaign.Contents, target.Devices[0].Language).Language,
                        [.. target.Devices.Select(x => x.Device.Kind).Distinct().Order()],
                        PushErrorCategory.Unknown)),
                ],
                cancellationToken).ConfigureAwait(false);
        }

        if (!await _store.CompleteSendAsync(campaign.Id, leaseId, at, cancellationToken).ConfigureAwait(false))
        {
            CampaignLog.CampaignStopped(_logger, campaign.Id);
            return (null, null);
        }

        CampaignLog.PictureFailed(_logger, error, campaign.Id, plan.Targets.Count);
        var all = await _store.GetResultsAsync(campaign.Id, cancellationToken).ConfigureAwait(false);
        return (PushCampaignService.Summarise(all, []), null);
    }

    /// <summary>
    /// How long to wait before trying a person again, or null when their failure is final. The time limit counts from
    /// when the campaign could first go to them, which needs nothing stored: its scheduled time, or the end of their
    /// quiet hours after it. A campaign on its first run (no NotBefore) always gets at least one more try, however late
    /// it started.
    /// </summary>
    private TimeSpan? RetryWait(PushCampaign campaign, PlannedRecipient target, IReadOnlyList<PushError> errors, DateTimeOffset runStart)
    {
        var window = TimeSpan.FromMinutes(_engine.Options.Dispatcher.RetryMinutes);

        // A device that timed out may have the push already: sending again could show it twice.
        if (window <= TimeSpan.Zero
            || !errors.Any(x => x.IsRetryable)
            || errors.Any(x => x.Category == PushErrorCategory.Timeout))
        {
            return null;
        }

        var wait = errors.Where(x => x.IsRetryable).Max(x => x.RetryAfter ?? TimeSpan.Zero);
        var shortest = window < RetryDelay ? window : RetryDelay;
        wait = wait > shortest ? wait : shortest;
        if (wait > window)
        {
            return null;
        }

        if (campaign.NotBefore is null)
        {
            return wait;
        }

        var first = _engine.QuietHours.NextAllowed(campaign.ScheduledFor ?? campaign.CreatedAt, target.Zone ?? _engine.QuietHours.DefaultZone);
        return runStart + wait <= first + window ? wait : null;
    }

    /// <summary>Sends to a chunk: the results to record, and a wait for each person to try again (who gets no result yet).</summary>
    private async Task<(List<CampaignRecipientResult> Results, List<TimeSpan> Waits)> SendChunkAsync(
        PushCampaign campaign,
        AudienceScope scope,
        PlannedRecipient[] chunk,
        DateTimeOffset runStart,
        CancellationToken cancellationToken)
    {
        var messages = _engine.Messages.Build(campaign, chunk, _time.GetUtcNow()).ToList();
        var succeeded = new HashSet<string>(StringComparer.Ordinal);
        var errors = new Dictionary<string, List<PushError>>(StringComparer.Ordinal);
        var okTokens = new List<string>();
        var failed = new List<(string RecipientId, string Token)>();
        var deadTokens = new List<string>();

        void AddError(string recipientId, PushError? error)
        {
            if (error is null)
            {
                return;
            }

            if (!errors.TryGetValue(recipientId, out var list))
            {
                errors[recipientId] = list = [];
            }

            list.Add(error);
        }

        foreach (var slice in messages.Chunk(_engine.MaxNotificationsPerBatch))
        {
            var batch = await _push.SendBatchAsync([.. slice.Select(x => x.Notification)], cancellationToken).ConfigureAwait(false);
            for (var index = 0; index < slice.Length; index++)
            {
                var message = slice[index];
                var result = batch.Results[index];
                if (result.Deliveries.Count == 0)
                {
                    AddError(message.RecipientId, result.Error);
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
                        AddError(message.RecipientId, delivery.Error);

                        // Not registered: the app was removed or the token replaced; the device stops getting
                        // campaigns (kept, marked inactive, until it registers again). Passing problems (rate limits,
                        // provider outages, timeouts) don't count against the device.
                        if (delivery.ShouldRemoveToken)
                        {
                            deadTokens.Add(delivery.Recipient);
                        }
                        else if (delivery.Error is { IsRetryable: false })
                        {
                            failed.Add((message.RecipientId, delivery.Recipient));
                        }
                    }
                }
            }
        }

        var waits = new Dictionary<string, TimeSpan>(StringComparer.Ordinal);
        foreach (var target in chunk)
        {
            if (!succeeded.Contains(target.RecipientId)
                && errors.TryGetValue(target.RecipientId, out var list)
                && RetryWait(campaign, target, list, runStart) is { } wait)
            {
                waits[target.RecipientId] = wait;
            }
        }

        // A person's other devices are tried again with them, so their failures count once, at the last try.
        var failedTokens = failed.Where(x => !waits.ContainsKey(x.RecipientId)).Select(x => x.Token).ToList();
        if (okTokens.Count > 0 || failedTokens.Count > 0 || deadTokens.Count > 0)
        {
            await _store.RecordDeviceOutcomesAsync(scope, okTokens, failedTokens, deadTokens, cancellationToken).ConfigureAwait(false);
        }

        var at = _time.GetUtcNow();
        List<CampaignRecipientResult> results =
        [
            .. chunk.Where(x => !waits.ContainsKey(x.RecipientId)).Select(target =>
            {
                var language = _engine.Languages.ContentFor(campaign.Contents, target.Devices[0].Language).Language;
                IReadOnlyList<PushDeviceKind> kinds = [.. target.Devices.Select(x => x.Device.Kind).Distinct().Order()];
                if (succeeded.Contains(target.RecipientId))
                {
                    return new CampaignRecipientResult(campaign.Id, target.RecipientId, RecipientOutcome.Sent, null, null, at, language, kinds);
                }

                var error = errors.GetValueOrDefault(target.RecipientId)?[0];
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
        return (results, [.. waits.Values]);
    }
}
