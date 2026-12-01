namespace Hexta.PushCampaigns.Campaigns;

/// <summary>
/// Keeps everything in memory, for tests and samples. Thread-safe; everything is lost when the process stops, so
/// don't use it in production.
/// </summary>
public sealed class InMemoryPushCampaignStore : IPushCampaignStore
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, PushCampaign> _campaigns = [];
    private readonly List<PushDevice> _devices = [];
    private readonly Dictionary<(AudienceScope, string), PushPreference> _preferences = [];
    private readonly List<CampaignRecipientResult> _results = [];
    private readonly HashSet<(Guid, string)> _resultKeys = [];
    private readonly List<CampaignEvent> _events = [];

    /// <inheritdoc />
    public Task SaveCampaignAsync(PushCampaign campaign, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(campaign);
        lock (_gate)
        {
            _campaigns[campaign.Id] = campaign;
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<PushCampaign?> GetCampaignAsync(Guid id, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_campaigns.GetValueOrDefault(id));
        }
    }

    /// <inheritdoc />
    public Task<bool> DeleteCampaignAsync(Guid id, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_results.Any(x => x.CampaignId == id))
            {
                return Task.FromResult(false);
            }

            _campaigns.Remove(id);
            _events.RemoveAll(x => x.CampaignId == id);
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<CampaignPage> ListCampaignsAsync(PushSenderKind kind, string? tenantId, CampaignStatus? status, int skip, int take, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var matching = _campaigns.Values
                .Where(x => x.Sender.Kind == kind && string.Equals(x.Sender.TenantId, tenantId, StringComparison.Ordinal))
                .Where(x => status is null || x.Status == status)
                .OrderByDescending(x => x.CreatedAt)
                .ThenBy(x => x.Id)
                .ToList();
            return Task.FromResult(new CampaignPage([.. matching.Skip(Math.Max(0, skip)).Take(Math.Max(0, take))], matching.Count));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PushCampaign>> GetDueCampaignsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            IReadOnlyList<PushCampaign> found =
            [
                .. _campaigns.Values
                    .Where(x => IsDue(x, now) || IsAbandoned(x, now))
                    .OrderBy(x => x.ScheduledFor ?? x.CreatedAt),
            ];
            return Task.FromResult(found);
        }
    }

    /// <inheritdoc />
    public Task<bool> TryChangeStatusAsync(Guid id, CampaignStatus currentStatus, CampaignStatus newStatus, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_campaigns.TryGetValue(id, out var campaign) || campaign.Status != currentStatus)
            {
                return Task.FromResult(false);
            }

            _campaigns[id] = newStatus == CampaignStatus.Sending
                ? campaign with { Status = newStatus }
                : campaign with { Status = newStatus, LockedUntil = null, LeaseId = null };
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<bool> TryLeaseAsync(Guid id, Guid leaseId, DateTimeOffset now, DateTimeOffset lockedUntil, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_campaigns.TryGetValue(id, out var campaign) || !(IsDue(campaign, now) || IsAbandoned(campaign, now)))
            {
                return Task.FromResult(false);
            }

            _campaigns[id] = campaign with { Status = CampaignStatus.Sending, LockedUntil = lockedUntil, LeaseId = leaseId };
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<bool> RenewLeaseAsync(Guid id, Guid leaseId, DateTimeOffset lockedUntil, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_campaigns.TryGetValue(id, out var campaign) || campaign.Status != CampaignStatus.Sending || campaign.LeaseId != leaseId)
            {
                return Task.FromResult(false);
            }

            _campaigns[id] = campaign with { LockedUntil = lockedUntil };
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<bool> CompleteSendAsync(Guid id, Guid leaseId, DateTimeOffset sentAt, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_campaigns.TryGetValue(id, out var campaign) || campaign.Status != CampaignStatus.Sending || campaign.LeaseId != leaseId)
            {
                return Task.FromResult(false);
            }

            _campaigns[id] = campaign with { Status = CampaignStatus.Sent, SentAt = sentAt, LockedUntil = null, LeaseId = null };
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<bool> TryDeferAsync(Guid id, DateTimeOffset notBefore, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_campaigns.TryGetValue(id, out var campaign) || campaign.Status != CampaignStatus.Scheduled)
            {
                return Task.FromResult(false);
            }

            _campaigns[id] = campaign with { NotBefore = notBefore };
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task UpsertDeviceAsync(PushDevice device, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        lock (_gate)
        {
            var index = _devices.FindIndex(x => x.Scope == device.Scope && x.Token == device.Token);
            var known = index >= 0 ? _devices[index] : null;
            var saved = device with
            {
                Language = Merge(device.Language, known?.Language),
                TimeZone = Merge(device.TimeZone, known?.TimeZone),
                Failures = 0,
                InactiveSince = null,
            };
            if (index >= 0)
            {
                _devices[index] = saved;
            }
            else
            {
                _devices.Add(saved);
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> AddDeviceIfNewAsync(PushDevice device, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        lock (_gate)
        {
            if (_devices.Exists(x => x.Scope == device.Scope && x.Token == device.Token))
            {
                return Task.FromResult(false);
            }

            _devices.Add(device with
            {
                Language = Merge(device.Language, null),
                TimeZone = Merge(device.TimeZone, null),
                Failures = 0,
                InactiveSince = null,
            });
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PushDevice>> FindDevicesAsync(AudienceScope scope, IReadOnlyCollection<string> tokens, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        var wanted = tokens.ToHashSet(StringComparer.Ordinal);
        lock (_gate)
        {
            IReadOnlyList<PushDevice> found = [.. _devices.Where(x => x.Scope == scope && wanted.Contains(x.Token))];
            return Task.FromResult(found);
        }
    }

    /// <inheritdoc />
    public Task RemoveDeviceAsync(AudienceScope scope, string token, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _devices.RemoveAll(x => x.Scope == scope && x.Token == token);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PushDevice>> GetDevicesAsync(AudienceScope scope, IReadOnlyCollection<string> recipientIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recipientIds);
        var ids = recipientIds.ToHashSet(StringComparer.Ordinal);
        lock (_gate)
        {
            var active = _devices.Where(x => x.Scope == scope && ids.Contains(x.RecipientId) && x.IsActive).ToList();
            return Task.FromResult(PushDeviceLists.WithoutDuplicates(active));
        }
    }

    /// <inheritdoc />
    public Task RecordDeviceOutcomesAsync(AudienceScope scope, IReadOnlyCollection<string> succeededTokens, IReadOnlyCollection<string> failedTokens, IReadOnlyCollection<string> unregisteredTokens, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(succeededTokens);
        ArgumentNullException.ThrowIfNull(failedTokens);
        ArgumentNullException.ThrowIfNull(unregisteredTokens);
        var ok = succeededTokens.ToHashSet(StringComparer.Ordinal);
        var failed = failedTokens.ToHashSet(StringComparer.Ordinal);
        var gone = unregisteredTokens.ToHashSet(StringComparer.Ordinal);
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            for (var index = 0; index < _devices.Count; index++)
            {
                var device = _devices[index];
                if (device.Scope != scope)
                {
                    continue;
                }

                if (ok.Contains(device.Token))
                {
                    device = device with { Failures = 0, InactiveSince = null };
                }
                else if (failed.Contains(device.Token))
                {
                    device = device with { Failures = device.Failures + 1 };
                }

                if (gone.Contains(device.Token) && device.IsActive)
                {
                    device = device with { InactiveSince = now };
                }

                _devices[index] = device;
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>True when a device was marked inactive (no longer registered). For tests.</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="token">The token.</param>
    /// <returns>True when inactive.</returns>
    public bool IsInactive(AudienceScope scope, string token)
    {
        lock (_gate)
        {
            return _devices.Exists(x => x.Scope == scope && x.Token == token && !x.IsActive);
        }
    }

    /// <summary>Null keeps the stored value, an empty string clears it.</summary>
    private static string? Merge(string? given, string? stored) => given is null ? stored : given.Length == 0 ? null : given;

    /// <inheritdoc />
    public Task<IReadOnlyList<PushPreference>> GetPreferencesAsync(AudienceScope scope, IReadOnlyCollection<string> recipientIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recipientIds);
        lock (_gate)
        {
            IReadOnlyList<PushPreference> found =
                [.. recipientIds.Distinct(StringComparer.Ordinal).Select(id => _preferences.GetValueOrDefault((scope, id))).OfType<PushPreference>()];
            return Task.FromResult(found);
        }
    }

    /// <inheritdoc />
    public Task SetPreferenceAsync(PushPreference preference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(preference);
        lock (_gate)
        {
            _preferences[(preference.Scope, preference.RecipientId)] = preference;
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, int>> CountSentSinceAsync(PushSenderKind kind, IReadOnlyCollection<string> recipientIds, DateTimeOffset since, string? tenantId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recipientIds);
        var ids = recipientIds.ToHashSet(StringComparer.Ordinal);
        lock (_gate)
        {
            IReadOnlyDictionary<string, int> counts = _results
                .Where(x => x.Outcome == RecipientOutcome.Sent && x.At >= since && ids.Contains(x.RecipientId))
                .Where(x => _campaigns.TryGetValue(x.CampaignId, out var campaign)
                    && campaign.Sender.Kind == kind
                    && (tenantId is null || string.Equals(campaign.Sender.TenantId, tenantId, StringComparison.Ordinal)))
                .GroupBy(x => x.RecipientId, StringComparer.Ordinal)
                .ToDictionary(x => x.Key, x => x.Count(), StringComparer.Ordinal);
            return Task.FromResult(counts);
        }
    }

    /// <inheritdoc />
    public Task AddResultsAsync(IReadOnlyList<CampaignRecipientResult> results, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(results);
        lock (_gate)
        {
            foreach (var result in results)
            {
                if (!_resultKeys.Add((result.CampaignId, result.RecipientId)))
                {
                    throw new InvalidOperationException("A result for this campaign and recipient is already recorded.");
                }

                _results.Add(result);
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CampaignRecipientResult>> GetResultsAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            IReadOnlyList<CampaignRecipientResult> found = [.. _results.Where(x => x.CampaignId == campaignId)];
            return Task.FromResult(found);
        }
    }

    /// <inheritdoc />
    public Task<CampaignResultPage> GetResultPageAsync(Guid campaignId, RecipientOutcome? outcome, int skip, int take, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var matching = _results
                .Where(x => x.CampaignId == campaignId && (outcome is null || x.Outcome == outcome))
                .OrderBy(x => x.RecipientId, StringComparer.Ordinal)
                .ToList();
            return Task.FromResult(new CampaignResultPage([.. matching.Skip(Math.Max(0, skip)).Take(Math.Max(0, take))], matching.Count));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, CampaignTotals>> GetTotalsAsync(IReadOnlyCollection<Guid> campaignIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(campaignIds);
        var ids = campaignIds.ToHashSet();
        lock (_gate)
        {
            var totals = new Dictionary<Guid, CampaignTotals>();
            foreach (var id in ids)
            {
                if (Totals(id) is { } found)
                {
                    totals[id] = found;
                }
            }

            return Task.FromResult<IReadOnlyDictionary<Guid, CampaignTotals>>(totals);
        }
    }

    /// <inheritdoc />
    public Task AddEventAsync(CampaignEvent campaignEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(campaignEvent);
        lock (_gate)
        {
            var repeat = campaignEvent.Kind == CampaignEventKind.Delivered
                && _events.Any(x => x.CampaignId == campaignEvent.CampaignId && x.RecipientId == campaignEvent.RecipientId && x.Kind == CampaignEventKind.Delivered);
            if (!repeat)
            {
                _events.Add(campaignEvent);
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> ReleaseLeaseAsync(Guid id, Guid leaseId, DateTimeOffset notBefore, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_campaigns.TryGetValue(id, out var campaign) || campaign.Status != CampaignStatus.Sending || campaign.LeaseId != leaseId)
            {
                return Task.FromResult(false);
            }

            _campaigns[id] = campaign with { Status = CampaignStatus.Scheduled, NotBefore = notBefore, LockedUntil = null, LeaseId = null };
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task SetTargetedAsync(Guid id, int targeted, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_campaigns.TryGetValue(id, out var campaign))
            {
                _campaigns[id] = campaign with { Targeted = targeted };
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<int> ArchiveResultsAsync(DateTimeOffset sentBefore, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var archived = 0;
            foreach (var campaign in _campaigns.Values.Where(x => x.SentAt is { } sent && sent < sentBefore).ToList())
            {
                if (!_results.Any(x => x.CampaignId == campaign.Id) && !_events.Any(x => x.CampaignId == campaign.Id))
                {
                    continue;
                }

                _campaigns[campaign.Id] = campaign with { ArchivedTotals = Totals(campaign.Id) };
                _results.RemoveAll(x => x.CampaignId == campaign.Id);
                _resultKeys.RemoveWhere(x => x.Item1 == campaign.Id);
                _events.RemoveAll(x => x.CampaignId == campaign.Id);
                archived++;
            }

            return Task.FromResult(archived);
        }
    }

    private CampaignTotals? Totals(Guid id)
    {
        var results = _results.Where(x => x.CampaignId == id).ToList();
        var events = _events.Where(x => x.CampaignId == id).ToList();
        if (results.Count == 0 && events.Count == 0)
        {
            return _campaigns.GetValueOrDefault(id)?.ArchivedTotals;
        }

        int People(params CampaignEventKind[] kinds) =>
            events.Where(x => kinds.Contains(x.Kind)).Select(x => x.RecipientId).Distinct(StringComparer.Ordinal).Count();
        return new CampaignTotals(
            results.Count(x => x.Outcome == RecipientOutcome.Sent),
            results.Count(x => x.Outcome == RecipientOutcome.Failed),
            results.Count(x => x.Outcome == RecipientOutcome.Skipped),
            People(CampaignEventKind.Opened),
            People(CampaignEventKind.Opened, CampaignEventKind.Delivered));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CampaignEvent>> GetEventsAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            IReadOnlyList<CampaignEvent> found = [.. _events.Where(x => x.CampaignId == campaignId)];
            return Task.FromResult(found);
        }
    }

    private static bool IsDue(PushCampaign campaign, DateTimeOffset now) =>
        campaign.Status == CampaignStatus.Scheduled
        && (campaign.ScheduledFor ?? campaign.CreatedAt) <= now
        && (campaign.NotBefore is null || campaign.NotBefore <= now);

    private static bool IsAbandoned(PushCampaign campaign, DateTimeOffset now) =>
        campaign.Status == CampaignStatus.Sending && campaign.LockedUntil is { } until && until < now;
}
