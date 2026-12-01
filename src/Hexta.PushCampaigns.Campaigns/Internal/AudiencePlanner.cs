namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>A device a campaign goes to, with the language it goes in.</summary>
internal sealed record PlannedDevice(PushDevice Device, string Language);

/// <summary>A person a campaign goes to, with the devices it goes to and the time zone their quiet hours follow.</summary>
internal sealed record PlannedRecipient(
    string RecipientId,
    IReadOnlyList<PlannedDevice> Devices,
    TimeZoneInfo? Zone = null,
    IReadOnlyDictionary<string, string?>? Facts = null);

/// <summary>Who a campaign goes to and who is left out, and why.</summary>
internal sealed record AudiencePlan(
    IReadOnlyList<PlannedRecipient> Targets,
    IReadOnlyList<(string RecipientId, SkipReason Reason)> Skipped)
{
    public int DeviceCount => Targets.Sum(x => x.Devices.Count);

    public AudienceEstimate ToEstimate() => new(
        Targets.Count,
        DeviceCount,
        Skipped.Count(x => x.Reason is SkipReason.OptedOut or SkipReason.NotOptedIn),
        Skipped.Count(x => x.Reason is SkipReason.WeeklyCap or SkipReason.TenantCap));
}

/// <summary>
/// Chooses recipients for a sender and an audience. The estimate and the send both use this, so the count shown in
/// the editor is the set a send would reach at that moment.
/// </summary>
internal sealed class AudiencePlanner
{
    /// <summary>Recipients looked up in the store per round trip.</summary>
    internal const int BatchSize = 500;

    private static readonly TimeSpan CapWindow = TimeSpan.FromDays(7);

    private readonly CampaignOptions _options;
    private readonly CampaignRules _rules;
    private readonly LanguageChooser _languages;
    private readonly IPushCampaignStore _store;
    private readonly TimeProvider _time;
    private readonly QuietHours? _quietHours;

    public AudiencePlanner(CampaignOptions options, CampaignRules rules, LanguageChooser languages, IPushCampaignStore store, TimeProvider time, QuietHours? quietHours = null)
    {
        _options = options;
        _rules = rules;
        _languages = languages;
        _store = store;
        _time = time;
        _quietHours = quietHours;
    }

    /// <summary>
    /// Plans a campaign. Order of rules for each matching person: said no (always wins), opt-in needed, no device of
    /// a reached kind or language, weekly cap (counted per audience kind), tenant cap.
    /// </summary>
    /// <param name="source">The application's adapter.</param>
    /// <param name="sender">The sender.</param>
    /// <param name="audience">The conditions.</param>
    /// <param name="devices">The campaign's device kinds; empty for all the sender reaches.</param>
    /// <param name="done">Recipients to leave out entirely (they already have a result for this campaign), or null.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    public async Task<AudiencePlan> PlanAsync(
        IPushAudienceSource source,
        PushSender sender,
        IReadOnlyList<AudienceCondition> audience,
        IReadOnlyList<PushDeviceKind> devices,
        IReadOnlySet<string>? done,
        CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        var targets = new List<PlannedRecipient>();
        var skipped = new List<(string, SkipReason)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var batch = new List<PushRecipient>(BatchSize);
        var kinds = _rules.DeviceKinds(sender.Kind, audience, devices);
        var hint = new PushAudienceHint([.. audience], [.. kinds.Order()]);

        await foreach (var recipient in source.GetRecipientsAsync(sender, hint, cancellationToken).ConfigureAwait(false))
        {
            if (recipient is null || string.IsNullOrEmpty(recipient.RecipientId) || !seen.Add(recipient.RecipientId))
            {
                continue;
            }

            if (done is not null && done.Contains(recipient.RecipientId))
            {
                continue;
            }

            // The tenant boundary: whatever the source returns, a tenant only reaches its own customers.
            if (sender.Kind == PushSenderKind.Tenant && !string.Equals(recipient.TenantId, sender.TenantId, StringComparison.Ordinal))
            {
                continue;
            }

            if (!_rules.MatchesFacts(recipient, audience, now))
            {
                continue;
            }

            batch.Add(recipient);
            if (batch.Count == BatchSize)
            {
                await PlanBatchAsync(sender, audience, kinds, batch, now, targets, skipped, cancellationToken).ConfigureAwait(false);
                batch.Clear();
            }
        }

        if (batch.Count > 0)
        {
            await PlanBatchAsync(sender, audience, kinds, batch, now, targets, skipped, cancellationToken).ConfigureAwait(false);
        }

        return new AudiencePlan(targets, skipped);
    }

    private async Task PlanBatchAsync(
        PushSender sender,
        IReadOnlyList<AudienceCondition> audience,
        HashSet<PushDeviceKind> kinds,
        List<PushRecipient> batch,
        DateTimeOffset now,
        List<PlannedRecipient> targets,
        List<(string, SkipReason)> skipped,
        CancellationToken cancellationToken)
    {
        var scope = AudienceScope.For(sender);
        var senderOptions = _options.Senders.For(sender.Kind);
        var ids = batch.Select(x => x.RecipientId).ToList();

        var preferences = (await _store.GetPreferencesAsync(scope, ids, cancellationToken).ConfigureAwait(false))
            .GroupBy(x => x.RecipientId, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.Last(), StringComparer.Ordinal);
        var devices = (await _store.GetDevicesAsync(scope, ids, cancellationToken).ConfigureAwait(false))
            .ToLookup(x => x.RecipientId, StringComparer.Ordinal);

        var languages = _rules.AllowedLanguages(audience);

        var candidates = new List<PlannedRecipient>();
        foreach (var recipient in batch)
        {
            preferences.TryGetValue(recipient.RecipientId, out var preference);
            if (preference?.OffersEnabled == false)
            {
                skipped.Add((recipient.RecipientId, SkipReason.OptedOut));
                continue;
            }

            if (senderOptions.RequireOptIn && preference?.OffersEnabled != true)
            {
                skipped.Add((recipient.RecipientId, SkipReason.NotOptedIn));
                continue;
            }

            var planned = new List<PlannedDevice>();
            var reachable = false;
            foreach (var device in devices[recipient.RecipientId])
            {
                if (!kinds.Contains(device.Kind))
                {
                    continue;
                }

                reachable = true;
                var language = _languages.Choose(preference?.Language, recipient.Language, device.Language);
                if (languages is null || languages.Contains(language))
                {
                    planned.Add(new PlannedDevice(device, language));
                }
            }

            if (planned.Count == 0)
            {
                skipped.Add((recipient.RecipientId, reachable ? SkipReason.NoLanguage : SkipReason.NoDevice));
                continue;
            }

            // Quiet hours follow the person's clock: their choice, what the application knows, their device's.
            var zone = _quietHours?.Resolve(
                [preference?.TimeZone, recipient.TimeZone, .. planned.Select(x => x.Device.TimeZone)]);
            candidates.Add(new PlannedRecipient(recipient.RecipientId, planned, zone, recipient.Facts));
        }

        if (candidates.Count == 0)
        {
            return;
        }

        // The weekly cap counts per audience kind (ADR 0014): the application's users and the tenants' customers are
        // different audiences even when the application uses the same ids, so their counts never mix.
        var since = now - CapWindow;
        var candidateIds = candidates.Select(x => x.RecipientId).ToList();
        var sentAll = await _store.CountSentSinceAsync(sender.Kind, candidateIds, since, tenantId: null, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<string, int>? sentByTenant = null;
        if (sender.Kind == PushSenderKind.Tenant && senderOptions.WeeklyCapPerTenant is not null)
        {
            sentByTenant = await _store.CountSentSinceAsync(sender.Kind, candidateIds, since, sender.TenantId, cancellationToken).ConfigureAwait(false);
        }

        foreach (var candidate in candidates)
        {
            if (sentAll.TryGetValue(candidate.RecipientId, out var count) && count >= _options.WeeklyCap)
            {
                skipped.Add((candidate.RecipientId, SkipReason.WeeklyCap));
            }
            else if (sentByTenant is not null && sentByTenant.TryGetValue(candidate.RecipientId, out var tenantCount)
                && tenantCount >= senderOptions.WeeklyCapPerTenant)
            {
                skipped.Add((candidate.RecipientId, SkipReason.TenantCap));
            }
            else
            {
                targets.Add(candidate);
            }
        }
    }
}
