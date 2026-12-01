namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>Writes, schedules, test-sends and summarises campaigns.</summary>
internal sealed class PushCampaignService : IPushCampaignService
{
    private readonly CampaignEngine _engine;
    private readonly IPushCampaignStore _store;
    private readonly IPushAudienceSource _source;
    private readonly IPushNotificationService _push;
    private readonly TimeProvider _time;

    public PushCampaignService(
        CampaignEngine engine,
        IPushCampaignStore store,
        IPushAudienceSource source,
        IPushNotificationService push,
        TimeProvider time)
    {
        _engine = engine;
        _store = store;
        _source = source;
        _push = push;
        _time = time;
    }

    public async Task<AudienceEstimate> EstimateAsync(PushSender sender, IReadOnlyList<AudienceCondition> audience, CancellationToken cancellationToken = default)
    {
        _engine.Rules.EnsureSenderAllowed(sender);
        audience ??= [];
        ThrowIfAny(_engine.Rules.CheckAudience(sender, audience));
        var plan = await _engine.Planner(_store, _time).PlanAsync(_source, sender, audience, cancellationToken).ConfigureAwait(false);
        return new AudienceEstimate(plan.Targets.Count, plan.DeviceCount);
    }

    public async Task<PushCampaign> CreateDraftAsync(PushSender sender, string name, IReadOnlyList<CampaignContent> contents, IReadOnlyList<AudienceCondition> audience, CancellationToken cancellationToken = default)
    {
        _engine.Rules.EnsureSenderAllowed(sender);
        audience ??= [];
        Validate(sender, name, contents, audience);
        var campaign = new PushCampaign
        {
            Id = Guid.NewGuid(),
            Sender = sender with { UserId = null },
            Name = name.Trim(),
            Contents = [.. contents],
            Audience = [.. audience],
            CreatedAt = _time.GetUtcNow(),
        };
        await _store.SaveCampaignAsync(campaign, cancellationToken).ConfigureAwait(false);
        return campaign;
    }

    public async Task<PushCampaign> UpdateDraftAsync(PushSender sender, Guid id, string name, IReadOnlyList<CampaignContent> contents, IReadOnlyList<AudienceCondition> audience, CancellationToken cancellationToken = default)
    {
        _engine.Rules.EnsureSenderAllowed(sender);
        audience ??= [];
        var campaign = await GetOwnedAsync(sender, id, cancellationToken).ConfigureAwait(false);
        if (campaign.Status != CampaignStatus.Draft)
        {
            throw new CampaignValidationException("Only a draft can be changed. Cancel and copy it instead.");
        }

        Validate(sender, name, contents, audience);
        var changed = campaign with { Name = name.Trim(), Contents = [.. contents], Audience = [.. audience] };
        await _store.SaveCampaignAsync(changed, cancellationToken).ConfigureAwait(false);
        return changed;
    }

    public async Task<PushCampaign> ScheduleAsync(PushSender sender, Guid id, DateTimeOffset? sendAt, CancellationToken cancellationToken = default)
    {
        _engine.Rules.EnsureSenderAllowed(sender);
        var campaign = await GetOwnedAsync(sender, id, cancellationToken).ConfigureAwait(false);
        if (campaign.Status is not (CampaignStatus.Draft or CampaignStatus.Scheduled))
        {
            throw new CampaignValidationException($"A {campaign.Status.ToString().ToLowerInvariant()} campaign can't be scheduled.");
        }

        // The configuration may have changed since the draft was written.
        Validate(sender, campaign.Name, campaign.Contents, campaign.Audience);

        var now = _time.GetUtcNow();
        var at = sendAt is { } requested && requested > now ? requested : now;
        var allowed = _engine.QuietHours.NextAllowed(at);
        var scheduled = campaign with
        {
            Status = CampaignStatus.Scheduled,
            ScheduledFor = at,
            NotBefore = allowed > at ? allowed : null,
        };
        await _store.SaveCampaignAsync(scheduled, cancellationToken).ConfigureAwait(false);
        return scheduled;
    }

    public async Task<PushCampaign> CancelAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        var campaign = await GetOwnedAsync(sender, id, cancellationToken).ConfigureAwait(false);
        if (campaign.Status == CampaignStatus.Cancelled)
        {
            return campaign;
        }

        if (campaign.Status is not (CampaignStatus.Draft or CampaignStatus.Scheduled))
        {
            throw new CampaignValidationException($"A {campaign.Status.ToString().ToLowerInvariant()} campaign can't be cancelled.");
        }

        // A dispatcher may take it between the read and this change; the status change settles who won.
        if (!await _store.TryChangeStatusAsync(id, campaign.Status, CampaignStatus.Cancelled, cancellationToken).ConfigureAwait(false))
        {
            throw new CampaignValidationException("The campaign started going out and can't be cancelled.");
        }

        return campaign with { Status = CampaignStatus.Cancelled };
    }

    public async Task<PushCampaign?> GetAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        var campaign = await _store.GetCampaignAsync(id, cancellationToken).ConfigureAwait(false);
        return campaign is not null && CampaignRules.Owns(sender, campaign) ? campaign : null;
    }

    public async Task<IReadOnlyList<PushCampaign>> ListAsync(PushSender sender, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        return await _store.ListCampaignsAsync(sender.Kind, sender.TenantId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<PushSendResult> TestSendAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (string.IsNullOrEmpty(sender.UserId))
        {
            throw new CampaignValidationException("A test send needs the person using the editor.");
        }

        var campaign = await GetOwnedAsync(sender, id, cancellationToken).ConfigureAwait(false);
        string[] person = [sender.UserId];
        var devices = await _store.GetDevicesAsync(AudienceScope.Users, person, cancellationToken).ConfigureAwait(false);
        if (devices.Count == 0)
        {
            return PushSendResult.Rejected(
                "Campaigns",
                new PushError(PushErrorCategory.InvalidRequest, "You have no device registered for notifications."));
        }

        var preferences = await _store.GetPreferencesAsync(AudienceScope.Users, person, cancellationToken).ConfigureAwait(false);
        var preference = preferences.Count > 0 ? preferences[^1] : null;
        var planned = devices
            .Select(x => new PlannedDevice(x, _engine.Languages.Choose(preference?.Language, known: null, x.Language)))
            .ToList();

        // Not recorded, not counted towards caps, and quiet hours don't apply: the person asked for it now.
        var deliveries = new List<PushDelivery>();
        string? provider = null;
        PushError? rejection = null;
        foreach (var (_, notification) in _engine.Messages.Build(campaign, planned, isTest: true))
        {
            var result = await _push.SendAsync(notification, cancellationToken).ConfigureAwait(false);
            provider ??= result.Provider;
            if (result.Deliveries.Count == 0 && result.Error is not null)
            {
                rejection ??= result.Error;
            }

            deliveries.AddRange(result.Deliveries);
        }

        return deliveries.Count == 0 && rejection is not null
            ? PushSendResult.Rejected(provider ?? "Campaigns", rejection)
            : PushSendResult.Create(provider ?? "Campaigns", deliveries);
    }

    public async Task<CampaignSummary?> GetSummaryAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default)
    {
        var campaign = await GetAsync(sender, id, cancellationToken).ConfigureAwait(false);
        if (campaign is null)
        {
            return null;
        }

        var results = await _store.GetResultsAsync(id, cancellationToken).ConfigureAwait(false);
        var events = await _store.GetEventsAsync(id, cancellationToken).ConfigureAwait(false);
        return Summarise(results, events);
    }

    internal static CampaignSummary Summarise(IReadOnlyList<CampaignRecipientResult> results, IReadOnlyList<CampaignEvent> events)
    {
        var skipped = results
            .Where(x => x.Outcome == RecipientOutcome.Skipped && x.SkipReason is not null)
            .GroupBy(x => x.SkipReason!.Value)
            .ToDictionary(x => x.Key, x => x.Count());
        var opened = events
            .Where(x => x.Kind == CampaignEventKind.Opened)
            .Select(x => x.RecipientId)
            .Distinct(StringComparer.Ordinal)
            .Count();
        var actions = events
            .Where(x => x.Kind == CampaignEventKind.Action && x.Action is not null)
            .GroupBy(x => x.Action!, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.Select(e => e.RecipientId).Distinct(StringComparer.Ordinal).Count(), StringComparer.Ordinal);
        return new CampaignSummary(
            results.Count(x => x.Outcome == RecipientOutcome.Sent),
            results.Count(x => x.Outcome == RecipientOutcome.Failed),
            skipped,
            opened,
            actions);
    }

    private async Task<PushCampaign> GetOwnedAsync(PushSender sender, Guid id, CancellationToken cancellationToken) =>
        await GetAsync(sender, id, cancellationToken).ConfigureAwait(false)
        ?? throw new CampaignValidationException("No such campaign.");

    private void Validate(PushSender sender, string name, IReadOnlyList<CampaignContent> contents, IReadOnlyList<AudienceCondition> audience)
    {
        var problems = _engine.Rules.CheckContent(name, contents);
        problems.AddRange(_engine.Rules.CheckAudience(sender, audience));
        ThrowIfAny(problems);
    }

    private static void ThrowIfAny(List<string> problems)
    {
        if (problems.Count > 0)
        {
            throw new CampaignValidationException(problems);
        }
    }
}
