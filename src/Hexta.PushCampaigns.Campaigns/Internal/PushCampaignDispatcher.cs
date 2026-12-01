using Microsoft.Extensions.Logging;

namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>Sends due campaigns, outside quiet hours, and records a result for every person considered.</summary>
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
                await _store.SaveCampaignAsync(campaign with { NotBefore = notBefore }, cancellationToken).ConfigureAwait(false);
                deferred.Add((campaign.Id, notBefore));
            }

            CampaignLog.CampaignsDeferred(_logger, due.Count, notBefore);
            return new DispatchReport(sent, deferred);
        }

        foreach (var campaign in due)
        {
            if (!await _store.TryChangeStatusAsync(campaign.Id, CampaignStatus.Scheduled, CampaignStatus.Sending, cancellationToken).ConfigureAwait(false))
            {
                CampaignLog.CampaignTaken(_logger, campaign.Id);
                continue;
            }

            if (!_engine.Options.Senders.For(campaign.Sender.Kind).Enabled)
            {
                await _store.SaveCampaignAsync(campaign with { Status = CampaignStatus.Cancelled }, cancellationToken).ConfigureAwait(false);
                CampaignLog.SenderTurnedOff(_logger, campaign.Id, campaign.Sender.Kind);
                continue;
            }

            sent.Add((campaign.Id, await SendAsync(campaign, cancellationToken).ConfigureAwait(false)));
        }

        return new DispatchReport(sent, deferred);
    }

    private async Task<CampaignSummary> SendAsync(PushCampaign campaign, CancellationToken cancellationToken)
    {
        var plan = await _engine.Planner(_store, _time)
            .PlanAsync(_source, campaign.Sender, campaign.Audience, cancellationToken)
            .ConfigureAwait(false);

        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var target in plan.Targets)
        {
            foreach (var device in target.Devices)
            {
                owners[device.Device.Token] = target.RecipientId;
            }
        }

        var succeeded = new HashSet<string>(StringComparer.Ordinal);
        var firstError = new Dictionary<string, string>(StringComparer.Ordinal);
        var scope = AudienceScope.For(campaign.Sender);
        var allDevices = plan.Targets.SelectMany(x => x.Devices);
        foreach (var (devices, notification) in _engine.Messages.Build(campaign, allDevices))
        {
            var result = await _push.SendAsync(notification, cancellationToken).ConfigureAwait(false);
            if (result.Deliveries.Count == 0)
            {
                var error = Describe(result.Error);
                foreach (var device in devices)
                {
                    firstError.TryAdd(device.Device.RecipientId, error);
                }

                continue;
            }

            foreach (var delivery in result.Deliveries)
            {
                if (!owners.TryGetValue(delivery.Recipient, out var recipientId))
                {
                    continue;
                }

                if (delivery.Succeeded)
                {
                    succeeded.Add(recipientId);
                }
                else
                {
                    firstError.TryAdd(recipientId, Describe(delivery.Error));
                    if (delivery.ShouldRemoveToken)
                    {
                        await _store.RemoveDeviceAsync(scope, delivery.Recipient, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }

        var at = _time.GetUtcNow();
        var results = new List<CampaignRecipientResult>(plan.Targets.Count + plan.Skipped.Count);
        foreach (var target in plan.Targets)
        {
            results.Add(succeeded.Contains(target.RecipientId)
                ? new CampaignRecipientResult(campaign.Id, target.RecipientId, RecipientOutcome.Sent, null, null, at)
                : new CampaignRecipientResult(
                    campaign.Id,
                    target.RecipientId,
                    RecipientOutcome.Failed,
                    null,
                    firstError.GetValueOrDefault(target.RecipientId, "No delivery was reported."),
                    at));
        }

        foreach (var (recipientId, reason) in plan.Skipped)
        {
            results.Add(new CampaignRecipientResult(campaign.Id, recipientId, RecipientOutcome.Skipped, reason, null, at));
        }

        await _store.AddResultsAsync(results, cancellationToken).ConfigureAwait(false);
        await _store.SaveCampaignAsync(campaign with { Status = CampaignStatus.Sent, SentAt = at }, cancellationToken).ConfigureAwait(false);

        var summary = PushCampaignService.Summarise(results, []);
        CampaignLog.CampaignSent(_logger, campaign.Id, summary.Sent, summary.Failed, plan.Skipped.Count, plan.DeviceCount);
        return summary;
    }

    private static string Describe(PushError? error) =>
        error is null ? "Unknown error." : $"{error.Category}: {error.Message}";
}
