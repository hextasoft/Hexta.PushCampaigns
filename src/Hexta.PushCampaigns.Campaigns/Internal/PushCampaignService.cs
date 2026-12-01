using System.Globalization;

namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>Writes, schedules, test-sends and summarises campaigns.</summary>
internal sealed class PushCampaignService : IPushCampaignService
{
    private const int NameMax = 200;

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

    public Task<AudienceEstimate> EstimateAsync(PushSender sender, IReadOnlyList<AudienceCondition> audience, CancellationToken cancellationToken = default) =>
        EstimateAsync(sender, audience, null, cancellationToken);

    public async Task<AudienceEstimate> EstimateAsync(PushSender sender, IReadOnlyList<AudienceCondition> audience, IReadOnlyList<PushDeviceKind>? devices, CancellationToken cancellationToken = default)
    {
        _engine.Rules.EnsureSenderAllowed(sender);
        audience ??= [];
        devices ??= [];
        var problems = _engine.Rules.CheckAudience(sender, audience);
        problems.AddRange(_engine.Rules.CheckDevicesAndFestival(sender, devices, null));
        ThrowIfAny(problems);
        var plan = await _engine.Planner(_store, _time).PlanAsync(_source, sender, audience, devices, null, cancellationToken).ConfigureAwait(false);
        return plan.ToEstimate();
    }

    public Task<PushCampaign> CreateDraftAsync(PushSender sender, string name, IReadOnlyList<CampaignContent> contents, IReadOnlyList<AudienceCondition> audience, CancellationToken cancellationToken = default) =>
        CreateDraftAsync(sender, new CampaignDraft(name, contents, audience), cancellationToken);

    public async Task<PushCampaign> CreateDraftAsync(PushSender sender, CampaignDraft draft, CancellationToken cancellationToken = default)
    {
        _engine.Rules.EnsureSenderAllowed(sender);
        ArgumentNullException.ThrowIfNull(draft);
        Validate(sender, draft);
        var campaign = Apply(
            new PushCampaign
            {
                Id = Guid.NewGuid(),
                Sender = sender with { UserId = null },
                Name = string.Empty,
                Contents = [],
                CreatedAt = _time.GetUtcNow(),
            },
            draft);
        await _store.SaveCampaignAsync(campaign, cancellationToken).ConfigureAwait(false);
        return campaign;
    }

    public async Task<PushCampaign> UpdateDraftAsync(PushSender sender, Guid id, string name, IReadOnlyList<CampaignContent> contents, IReadOnlyList<AudienceCondition> audience, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        var campaign = await GetOwnedAsync(sender, id, cancellationToken).ConfigureAwait(false);
        return await UpdateAsync(sender, id, new CampaignDraft(name, contents, audience, campaign.Devices, campaign.Festival), cancellationToken).ConfigureAwait(false);
    }

    public async Task<PushCampaign> UpdateAsync(PushSender sender, Guid id, CampaignDraft draft, CancellationToken cancellationToken = default)
    {
        _engine.Rules.EnsureSenderAllowed(sender);
        ArgumentNullException.ThrowIfNull(draft);
        var campaign = await GetOwnedAsync(sender, id, cancellationToken).ConfigureAwait(false);
        if (campaign.Status is not (CampaignStatus.Draft or CampaignStatus.Scheduled))
        {
            throw new CampaignValidationException(
                CampaignProblemKind.Conflict,
                $"A {Describe(campaign.Status)} campaign can't be changed. Copy it instead.");
        }

        Validate(sender, draft);
        await ClaimAsync(campaign, cancellationToken).ConfigureAwait(false);
        var changed = Apply(campaign, draft);
        await _store.SaveCampaignAsync(changed, cancellationToken).ConfigureAwait(false);
        return changed;
    }

    public async Task<PushCampaign> DuplicateAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default)
    {
        _engine.Rules.EnsureSenderAllowed(sender);
        var campaign = await GetOwnedAsync(sender, id, cancellationToken).ConfigureAwait(false);
        var name = campaign.Name + " (copy)";
        var copy = new PushCampaign
        {
            Id = Guid.NewGuid(),
            Sender = campaign.Sender,
            Name = name.Length > NameMax ? name[..NameMax] : name,
            Contents = campaign.Contents,
            Audience = campaign.Audience,
            Devices = campaign.Devices,
            Festival = campaign.Festival,
            CreatedAt = _time.GetUtcNow(),
        };
        await _store.SaveCampaignAsync(copy, cancellationToken).ConfigureAwait(false);
        return copy;
    }

    public async Task DeleteAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        var campaign = await GetOwnedAsync(sender, id, cancellationToken).ConfigureAwait(false);
        if (campaign.Status is not (CampaignStatus.Draft or CampaignStatus.Cancelled))
        {
            throw new CampaignValidationException(
                CampaignProblemKind.Conflict,
                $"A {Describe(campaign.Status)} campaign can't be deleted. Only drafts and cancelled campaigns can.");
        }

        if (!await _store.DeleteCampaignAsync(id, cancellationToken).ConfigureAwait(false))
        {
            throw new CampaignValidationException(
                CampaignProblemKind.Conflict,
                "The campaign sent to some people before it was cancelled, so it is kept for the weekly counts and results.");
        }
    }

    public async Task<PushCampaign> ScheduleAsync(PushSender sender, Guid id, DateTimeOffset? sendAt, CancellationToken cancellationToken = default)
    {
        _engine.Rules.EnsureSenderAllowed(sender);
        var campaign = await GetOwnedAsync(sender, id, cancellationToken).ConfigureAwait(false);
        if (campaign.Status is not (CampaignStatus.Draft or CampaignStatus.Scheduled))
        {
            throw new CampaignValidationException(CampaignProblemKind.Conflict, $"A {Describe(campaign.Status)} campaign can't be scheduled.");
        }

        // The configuration may have changed since the draft was written.
        Validate(sender, new CampaignDraft(campaign.Name, campaign.Contents, campaign.Audience, campaign.Devices, campaign.Festival));

        var now = _time.GetUtcNow();
        var at = sendAt is { } requested && requested > now ? requested : now;
        var allowed = _engine.QuietHours.NextAllowed(at);
        await ClaimAsync(campaign, cancellationToken).ConfigureAwait(false);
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

        if (campaign.Status == CampaignStatus.Sent)
        {
            throw new CampaignValidationException(CampaignProblemKind.Conflict, "A sent campaign can't be cancelled.");
        }

        // A dispatcher may take it between the read and this change; the status change settles who won. A sending
        // campaign stops after its current chunk: the dispatcher's lease renewal fails once it is cancelled.
        if (!await _store.TryChangeStatusAsync(id, campaign.Status, CampaignStatus.Cancelled, cancellationToken).ConfigureAwait(false))
        {
            throw new CampaignValidationException(CampaignProblemKind.Conflict, "The campaign changed while cancelling (it may have finished). Look at it again.");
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
        var page = await _store.ListCampaignsAsync(sender.Kind, sender.TenantId, null, 0, int.MaxValue, cancellationToken).ConfigureAwait(false);
        return page.Items;
    }

    public async Task<(CampaignPage Page, IReadOnlyDictionary<Guid, CampaignTotals> Totals)> ListPageAsync(PushSender sender, CampaignStatus? status, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var found = await _store.ListCampaignsAsync(sender.Kind, sender.TenantId, status, (page - 1) * pageSize, pageSize, cancellationToken).ConfigureAwait(false);
        var totals = found.Items.Count == 0
            ? new Dictionary<Guid, CampaignTotals>()
            : await _store.GetTotalsAsync([.. found.Items.Select(x => x.Id)], cancellationToken).ConfigureAwait(false);
        return (found, totals);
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
        var messages = _engine.Messages.Build(campaign, [new PlannedRecipient(sender.UserId, planned)], _time.GetUtcNow(), isTest: true);
        foreach (var message in messages)
        {
            var result = await _push.SendAsync(message.Notification, cancellationToken).ConfigureAwait(false);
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

    public async Task<CampaignReport?> GetReportAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default)
    {
        var campaign = await GetAsync(sender, id, cancellationToken).ConfigureAwait(false);
        if (campaign is null)
        {
            return null;
        }

        var results = await _store.GetResultsAsync(id, cancellationToken).ConfigureAwait(false);
        var events = await _store.GetEventsAsync(id, cancellationToken).ConfigureAwait(false);
        var opened = events
            .Where(x => x.Kind == CampaignEventKind.Opened)
            .Select(x => x.RecipientId)
            .ToHashSet(StringComparer.Ordinal);
        var reached = results.Where(x => x.Outcome != RecipientOutcome.Skipped).ToList();

        var byLanguage = reached
            .GroupBy(x => x.Language ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Select(g => Breakdown(g.Key, g, opened))
            .OrderBy(x => x.Key, StringComparer.Ordinal)
            .ToList();

        var byDevice = Enum.GetValues<PushDeviceKind>()
            .Select(kind => (Kind: kind, Results: reached.Where(x => x.DeviceKinds?.Contains(kind) == true).ToList()))
            .Where(x => x.Results.Count > 0)
            .Select(x => Breakdown(x.Kind.ToString().ToLowerInvariant(), x.Results, opened))
            .ToList();

        var zone = TimeZones.TryFind(_engine.Options.TimeZone, out var found) ? found : TimeZoneInfo.Utc;
        string Day(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, zone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var sentByDay = reached.GroupBy(x => Day(x.At)).ToDictionary(x => x.Key, x => x.ToList(), StringComparer.Ordinal);
        var openedByDay = events
            .Where(x => x.Kind == CampaignEventKind.Opened)
            .GroupBy(x => Day(x.At))
            .ToDictionary(x => x.Key, x => x.Select(e => e.RecipientId).Distinct(StringComparer.Ordinal).Count(), StringComparer.Ordinal);
        var byDay = sentByDay.Keys.Union(openedByDay.Keys)
            .Order(StringComparer.Ordinal)
            .Select(day =>
            {
                var sent = sentByDay.GetValueOrDefault(day) ?? [];
                return new CampaignBreakdown(
                    day,
                    sent.Count(x => x.Outcome == RecipientOutcome.Sent),
                    sent.Count(x => x.Outcome == RecipientOutcome.Failed),
                    openedByDay.GetValueOrDefault(day));
            })
            .ToList();

        return new CampaignReport(Summarise(results, events), byLanguage, byDevice, byDay);
    }

    public async Task<CampaignResultPage?> GetResultPageAsync(PushSender sender, Guid id, RecipientOutcome? outcome, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        if (await GetAsync(sender, id, cancellationToken).ConfigureAwait(false) is null)
        {
            return null;
        }

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 500);
        return await _store.GetResultPageAsync(id, outcome, (page - 1) * pageSize, pageSize, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PushOption>?> GetOptionsAsync(PushSender sender, string dimensionKey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (string.IsNullOrWhiteSpace(dimensionKey) || _engine.Rules.FindDimension(dimensionKey) is not { } dimension
            || (dimension.Senders.Count > 0 && !dimension.Senders.Contains(sender.Kind)))
        {
            return null;
        }

        switch (dimension.Type)
        {
            case DimensionType.Language:
                return [.. _engine.Options.EffectiveLanguages.Select(x => new PushOption(x.Code, x.Name))];
            case DimensionType.Device:
                return [.. _engine.Options.Senders.DevicesFor(sender.Kind).Select(x => new PushOption(x.ToString().ToLowerInvariant(), DeviceLabel(x)))];
            case DimensionType.DaysAgo:
                return [];
        }

        if (dimension.Options.Count > 0)
        {
            return [.. dimension.Options.Select(x => new PushOption(x, x))];
        }

        if (dimension.OptionsSource == DimensionOptions.Sources.IndianStates)
        {
            return [.. IndianStates.All.Where(x => x.IsCurrent).Select(x => new PushOption(x.Code, x.Name))];
        }

        return await _source.GetOptionsAsync(dimension.Key, sender, cancellationToken).ConfigureAwait(false);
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

    private static CampaignBreakdown Breakdown(string key, IEnumerable<CampaignRecipientResult> results, HashSet<string> opened)
    {
        var list = results.ToList();
        return new CampaignBreakdown(
            key,
            list.Count(x => x.Outcome == RecipientOutcome.Sent),
            list.Count(x => x.Outcome == RecipientOutcome.Failed),
            list.Count(x => opened.Contains(x.RecipientId)));
    }

    private static string DeviceLabel(PushDeviceKind kind) => kind switch
    {
        PushDeviceKind.Android => "Android",
        PushDeviceKind.Ios => "iPhone",
        _ => "Browser",
    };

    private static string Describe(CampaignStatus status) => status.ToString().ToLowerInvariant();

    private PushCampaign Apply(PushCampaign campaign, CampaignDraft draft) => campaign with
    {
        Name = draft.Name.Trim(),
        Contents = _engine.Rules.NormaliseLinks([.. draft.Contents]),
        Audience = [.. draft.Audience ?? []],
        Devices = [.. (draft.Devices ?? []).Distinct().Order()],
        Festival = string.IsNullOrWhiteSpace(draft.Festival) ? null : draft.Festival.Trim(),
    };

    /// <summary>
    /// Takes a draft or scheduled campaign out of the dispatcher's reach (status Draft) before it is saved again, so a
    /// dispatcher can't start sending it in between and have its Sending status overwritten.
    /// </summary>
    private async Task ClaimAsync(PushCampaign campaign, CancellationToken cancellationToken)
    {
        if (!await _store.TryChangeStatusAsync(campaign.Id, campaign.Status, CampaignStatus.Draft, cancellationToken).ConfigureAwait(false))
        {
            throw new CampaignValidationException(CampaignProblemKind.Conflict, "The campaign started going out or was changed meanwhile. Look at it again.");
        }
    }

    private async Task<PushCampaign> GetOwnedAsync(PushSender sender, Guid id, CancellationToken cancellationToken) =>
        await GetAsync(sender, id, cancellationToken).ConfigureAwait(false)
        ?? throw new CampaignValidationException(CampaignProblemKind.NotFound, "No such campaign.");

    private void Validate(PushSender sender, CampaignDraft draft)
    {
        var problems = _engine.Rules.CheckContent(draft.Name, draft.Contents);
        problems.AddRange(_engine.Rules.CheckAudience(sender, draft.Audience ?? []));
        problems.AddRange(_engine.Rules.CheckDevicesAndFestival(sender, draft.Devices, draft.Festival));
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
