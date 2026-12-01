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
    public Task<IReadOnlyList<PushCampaign>> ListCampaignsAsync(PushSenderKind kind, string? tenantId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            IReadOnlyList<PushCampaign> found =
            [
                .. _campaigns.Values
                    .Where(x => x.Sender.Kind == kind && string.Equals(x.Sender.TenantId, tenantId, StringComparison.Ordinal))
                    .OrderByDescending(x => x.CreatedAt),
            ];
            return Task.FromResult(found);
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
                    .Where(x => x.Status == CampaignStatus.Scheduled
                        && (x.ScheduledFor ?? x.CreatedAt) <= now
                        && (x.NotBefore is null || x.NotBefore <= now))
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

            _campaigns[id] = campaign with { Status = newStatus };
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task UpsertDeviceAsync(PushDevice device, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        lock (_gate)
        {
            _devices.RemoveAll(x => x.Scope == device.Scope && x.Token == device.Token);
            _devices.Add(device);
        }

        return Task.CompletedTask;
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
            IReadOnlyList<PushDevice> found = [.. _devices.Where(x => x.Scope == scope && ids.Contains(x.RecipientId))];
            return Task.FromResult(found);
        }
    }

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
    public Task<IReadOnlyDictionary<string, int>> CountSentSinceAsync(IReadOnlyCollection<string> recipientIds, DateTimeOffset since, string? tenantId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recipientIds);
        var ids = recipientIds.ToHashSet(StringComparer.Ordinal);
        lock (_gate)
        {
            IReadOnlyDictionary<string, int> counts = _results
                .Where(x => x.Outcome == RecipientOutcome.Sent && x.At >= since && ids.Contains(x.RecipientId))
                .Where(x => tenantId is null
                    || (_campaigns.TryGetValue(x.CampaignId, out var campaign)
                        && campaign.Sender.Kind == PushSenderKind.Tenant
                        && string.Equals(campaign.Sender.TenantId, tenantId, StringComparison.Ordinal)))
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
            _results.AddRange(results);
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
    public Task AddEventAsync(CampaignEvent campaignEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(campaignEvent);
        lock (_gate)
        {
            _events.Add(campaignEvent);
        }

        return Task.CompletedTask;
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
}
