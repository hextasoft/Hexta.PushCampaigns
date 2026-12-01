using Hexta.PushCampaigns.Campaigns;
using Microsoft.EntityFrameworkCore;
using static Hexta.PushCampaigns.EntityFrameworkCore.Storage.RowMapping;

namespace Hexta.PushCampaigns.EntityFrameworkCore.Storage;

/// <summary>
/// <see cref="IPushCampaignStore"/> over the application's own DbContext (scoped, like the context). Reads never
/// track; status and lease changes are single conditional UPDATE statements, so two dispatchers on different
/// servers can't both take a campaign. Rows this store adds are detached after saving, so a long dispatcher run
/// doesn't grow the context's change tracker.
/// </summary>
/// <typeparam name="TContext">The application's DbContext, whose model includes <c>ApplyPushCampaigns()</c>.</typeparam>
internal sealed class EntityFrameworkPushCampaignStore<TContext> : IPushCampaignStore
    where TContext : DbContext
{
    private const int Scheduled = (int)CampaignStatus.Scheduled;
    private const int Sending = (int)CampaignStatus.Sending;
    private const int Sent = (int)CampaignStatus.Sent;
    private const int SentOutcome = (int)RecipientOutcome.Sent;

    private readonly TContext _context;
    private bool _checked;

    public EntityFrameworkPushCampaignStore(TContext context)
    {
        _context = context;
    }

    private DbSet<CampaignRow> Campaigns => Checked().Set<CampaignRow>();

    private DbSet<ResultRow> Results => Checked().Set<ResultRow>();

    private DbSet<EventRow> Events => Checked().Set<EventRow>();

    private DbSet<DeviceRow> Devices => Checked().Set<DeviceRow>();

    private DbSet<PreferenceRow> Preferences => Checked().Set<PreferenceRow>();

    public async Task SaveCampaignAsync(PushCampaign campaign, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(campaign);
        var row = await Campaigns.FirstOrDefaultAsync(x => x.Id == campaign.Id, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            row = new CampaignRow();
            Fill(row, campaign);
            Campaigns.Add(row);
        }
        else
        {
            Fill(row, campaign);
        }

        await SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<PushCampaign?> GetCampaignAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await Campaigns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken).ConfigureAwait(false);
        return row is null ? null : ToCampaign(row);
    }

    public async Task<bool> DeleteCampaignAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await Results.AnyAsync(x => x.CampaignId == id, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await Events.Where(x => x.CampaignId == id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await Campaigns.Where(x => x.Id == id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<CampaignPage> ListCampaignsAsync(PushSenderKind kind, string? tenantId, CampaignStatus? status, int skip, int take, CancellationToken cancellationToken)
    {
        var query = Campaigns.AsNoTracking().Where(x => x.SenderKind == (int)kind);
        query = tenantId is null ? query.Where(x => x.TenantId == null) : query.Where(x => x.TenantId == tenantId);
        if (status is { } wanted)
        {
            query = query.Where(x => x.Status == (int)wanted);
        }

        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var rows = total == 0 || take <= 0
            ? []
            : await query
                .OrderByDescending(x => x.CreatedAt)
                .ThenBy(x => x.Id)
                .Skip(Math.Max(0, skip))
                .Take(take)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new CampaignPage([.. rows.Select(ToCampaign)], total);
    }

    public async Task<IReadOnlyList<PushCampaign>> GetDueCampaignsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var at = ToDb(now);
        var rows = await Campaigns.AsNoTracking()
            .Where(x => (x.Status == Scheduled && (x.ScheduledFor ?? x.CreatedAt) <= at && (x.NotBefore == null || x.NotBefore <= at))
                || (x.Status == Sending && x.LockedUntil != null && x.LockedUntil < at))
            .OrderBy(x => x.ScheduledFor ?? x.CreatedAt)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(ToCampaign)];
    }

    public async Task<bool> TryChangeStatusAsync(Guid id, CampaignStatus currentStatus, CampaignStatus newStatus, CancellationToken cancellationToken)
    {
        var target = Campaigns.Where(x => x.Id == id && x.Status == (int)currentStatus);
        var changed = newStatus == CampaignStatus.Sending
            ? await target.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, (int)newStatus), cancellationToken).ConfigureAwait(false)
            : await target.ExecuteUpdateAsync(
                s => s
                    .SetProperty(x => x.Status, (int)newStatus)
                    .SetProperty(x => x.LockedUntil, (DateTime?)null)
                    .SetProperty(x => x.LeaseId, (Guid?)null),
                cancellationToken).ConfigureAwait(false);
        return changed == 1;
    }

    public async Task<bool> TryLeaseAsync(Guid id, Guid leaseId, DateTimeOffset now, DateTimeOffset lockedUntil, CancellationToken cancellationToken)
    {
        var at = ToDb(now);
        DateTime? until = ToDb(lockedUntil);
        Guid? lease = leaseId;
        var changed = await Campaigns
            .Where(x => x.Id == id
                && ((x.Status == Scheduled && (x.ScheduledFor ?? x.CreatedAt) <= at && (x.NotBefore == null || x.NotBefore <= at))
                    || (x.Status == Sending && x.LockedUntil != null && x.LockedUntil < at)))
            .ExecuteUpdateAsync(
                s => s
                    .SetProperty(x => x.Status, Sending)
                    .SetProperty(x => x.LockedUntil, until)
                    .SetProperty(x => x.LeaseId, lease),
                cancellationToken).ConfigureAwait(false);
        return changed == 1;
    }

    public async Task<bool> RenewLeaseAsync(Guid id, Guid leaseId, DateTimeOffset lockedUntil, CancellationToken cancellationToken)
    {
        DateTime? until = ToDb(lockedUntil);
        var changed = await Campaigns
            .Where(x => x.Id == id && x.Status == Sending && x.LeaseId == leaseId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LockedUntil, until), cancellationToken).ConfigureAwait(false);
        return changed == 1;
    }

    public async Task<bool> CompleteSendAsync(Guid id, Guid leaseId, DateTimeOffset sentAt, CancellationToken cancellationToken)
    {
        DateTime? at = ToDb(sentAt);
        var changed = await Campaigns
            .Where(x => x.Id == id && x.Status == Sending && x.LeaseId == leaseId)
            .ExecuteUpdateAsync(
                s => s
                    .SetProperty(x => x.Status, Sent)
                    .SetProperty(x => x.SentAt, at)
                    .SetProperty(x => x.LockedUntil, (DateTime?)null)
                    .SetProperty(x => x.LeaseId, (Guid?)null),
                cancellationToken).ConfigureAwait(false);
        return changed == 1;
    }

    public async Task<bool> TryDeferAsync(Guid id, DateTimeOffset notBefore, CancellationToken cancellationToken)
    {
        DateTime? at = ToDb(notBefore);
        var changed = await Campaigns
            .Where(x => x.Id == id && x.Status == Scheduled)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.NotBefore, at), cancellationToken).ConfigureAwait(false);
        return changed == 1;
    }

    public async Task UpsertDeviceAsync(PushDevice device, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.Token.Length > PushCampaignsModelBuilderExtensions.TokenMaxLength)
        {
            throw new ArgumentException($"The token is longer than {PushCampaignsModelBuilderExtensions.TokenMaxLength} characters.", nameof(device));
        }

        var kind = (int)device.Scope.Kind;
        var tenant = TenantKey(device.Scope);
        var hash = Hash(device.Token);
        var seen = ToDb(device.RegisteredAt);

        // Two registrations of a new token at once: the second insert hits the unique index and becomes an update.
        for (var attempt = 0; ; attempt++)
        {
            var row = await Devices.FirstOrDefaultAsync(x => x.ScopeKind == kind && x.TenantKey == tenant && x.TokenHash == hash, cancellationToken).ConfigureAwait(false);
            if (row is null)
            {
                row = new DeviceRow { ScopeKind = kind, TenantKey = tenant, TokenHash = hash, Token = device.Token, FirstSeenAt = seen };
                Devices.Add(row);
            }

            row.RecipientId = device.RecipientId;
            row.Platform = (int)device.Kind;
            row.Language = Merge(device.Language, row.Language);
            row.LastSeenAt = seen;
            row.Failures = 0;
            row.TimeZone = Merge(device.TimeZone, row.TimeZone);
            row.InactiveSince = null;
            try
            {
                await SaveAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (DbUpdateException) when (attempt == 0)
            {
                Detach();
            }
        }
    }

    public async Task<bool> AddDeviceIfNewAsync(PushDevice device, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.Token.Length > PushCampaignsModelBuilderExtensions.TokenMaxLength)
        {
            throw new ArgumentException($"The token is longer than {PushCampaignsModelBuilderExtensions.TokenMaxLength} characters.", nameof(device));
        }

        var kind = (int)device.Scope.Kind;
        var tenant = TenantKey(device.Scope);
        var hash = Hash(device.Token);
        if (await Devices.AnyAsync(x => x.ScopeKind == kind && x.TenantKey == tenant && x.TokenHash == hash, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var seen = ToDb(device.RegisteredAt);
        Devices.Add(new DeviceRow
        {
            ScopeKind = kind,
            TenantKey = tenant,
            TokenHash = hash,
            Token = device.Token,
            RecipientId = device.RecipientId,
            Platform = (int)device.Kind,
            Language = Merge(device.Language, null),
            TimeZone = Merge(device.TimeZone, null),
            FirstSeenAt = seen,
            LastSeenAt = seen,
        });
        try
        {
            await SaveAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException)
        {
            // Added at the same moment by another import or registration: it is known now, which is all an import wants.
            Detach();
            return false;
        }
    }

    public async Task<IReadOnlyList<PushDevice>> FindDevicesAsync(AudienceScope scope, IReadOnlyCollection<string> tokens, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(tokens);
        var kind = (int)scope.Kind;
        var tenant = TenantKey(scope);
        var found = new List<PushDevice>();
        foreach (var hashes in tokens.Select(Hash).Distinct(StringComparer.Ordinal).Chunk(500))
        {
            var rows = await Devices.AsNoTracking()
                .Where(x => x.ScopeKind == kind && x.TenantKey == tenant && hashes.Contains(x.TokenHash))
                .OrderBy(x => x.Id)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            found.AddRange(rows.Select(ToDevice));
        }

        return found;
    }

    public async Task RemoveDeviceAsync(AudienceScope scope, string token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var kind = (int)scope.Kind;
        var tenant = TenantKey(scope);
        var hash = Hash(token);
        await Devices.Where(x => x.ScopeKind == kind && x.TenantKey == tenant && x.TokenHash == hash)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PushDevice>> GetDevicesAsync(AudienceScope scope, IReadOnlyCollection<string> recipientIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(recipientIds);
        if (recipientIds.Count == 0)
        {
            return [];
        }

        var kind = (int)scope.Kind;
        var tenant = TenantKey(scope);
        var ids = recipientIds.Distinct(StringComparer.Ordinal).ToList();
        var rows = await Devices.AsNoTracking()
            .Where(x => x.ScopeKind == kind && x.TenantKey == tenant && x.InactiveSince == null && ids.Contains(x.RecipientId))
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return PushDeviceLists.WithoutDuplicates(rows.Select(ToDevice));
    }

    public async Task RecordDeviceOutcomesAsync(AudienceScope scope, IReadOnlyCollection<string> succeededTokens, IReadOnlyCollection<string> failedTokens, IReadOnlyCollection<string> unregisteredTokens, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(succeededTokens);
        ArgumentNullException.ThrowIfNull(failedTokens);
        ArgumentNullException.ThrowIfNull(unregisteredTokens);
        var kind = (int)scope.Kind;
        var tenant = TenantKey(scope);
        foreach (var hashes in succeededTokens.Select(Hash).Distinct(StringComparer.Ordinal).Chunk(500))
        {
            await Devices.Where(x => x.ScopeKind == kind && x.TenantKey == tenant && (x.Failures != 0 || x.InactiveSince != null) && hashes.Contains(x.TokenHash))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Failures, 0).SetProperty(x => x.InactiveSince, (DateTime?)null), cancellationToken).ConfigureAwait(false);
        }

        foreach (var hashes in failedTokens.Select(Hash).Distinct(StringComparer.Ordinal).Chunk(500))
        {
            await Devices.Where(x => x.ScopeKind == kind && x.TenantKey == tenant && hashes.Contains(x.TokenHash))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Failures, x => x.Failures + 1), cancellationToken).ConfigureAwait(false);
        }

        DateTime? now = DateTime.UtcNow;
        foreach (var hashes in unregisteredTokens.Select(Hash).Distinct(StringComparer.Ordinal).Chunk(500))
        {
            await Devices.Where(x => x.ScopeKind == kind && x.TenantKey == tenant && x.InactiveSince == null && hashes.Contains(x.TokenHash))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.InactiveSince, now), cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<IReadOnlyList<PushPreference>> GetPreferencesAsync(AudienceScope scope, IReadOnlyCollection<string> recipientIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(recipientIds);
        if (recipientIds.Count == 0)
        {
            return [];
        }

        var kind = (int)scope.Kind;
        var tenant = TenantKey(scope);
        var ids = recipientIds.Distinct(StringComparer.Ordinal).ToList();
        var rows = await Preferences.AsNoTracking()
            .Where(x => x.ScopeKind == kind && x.TenantKey == tenant && ids.Contains(x.RecipientId))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(ToPreference)];
    }

    public async Task SetPreferenceAsync(PushPreference preference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(preference);
        var kind = (int)preference.Scope.Kind;
        var tenant = TenantKey(preference.Scope);
        for (var attempt = 0; ; attempt++)
        {
            var row = await Preferences.FirstOrDefaultAsync(
                x => x.ScopeKind == kind && x.TenantKey == tenant && x.RecipientId == preference.RecipientId,
                cancellationToken).ConfigureAwait(false);
            if (row is null)
            {
                row = new PreferenceRow { ScopeKind = kind, TenantKey = tenant, RecipientId = preference.RecipientId };
                Preferences.Add(row);
            }

            row.OffersEnabled = preference.OffersEnabled;
            row.Language = preference.Language;
            row.TimeZone = preference.TimeZone;
            row.UpdatedAt = DateTime.UtcNow;
            try
            {
                await SaveAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (DbUpdateException) when (attempt == 0)
            {
                Detach();
            }
        }
    }

    public async Task<IReadOnlyDictionary<string, int>> CountSentSinceAsync(PushSenderKind kind, IReadOnlyCollection<string> recipientIds, DateTimeOffset since, string? tenantId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recipientIds);
        if (recipientIds.Count == 0)
        {
            return new Dictionary<string, int>(StringComparer.Ordinal);
        }

        var from = ToDb(since);
        var ids = recipientIds.Distinct(StringComparer.Ordinal).ToList();
        var query = Results.AsNoTracking()
            .Where(x => x.SenderKind == (int)kind && x.Outcome == SentOutcome && x.At >= from && ids.Contains(x.RecipientId));
        if (tenantId is not null)
        {
            query = query.Where(x => x.TenantId == tenantId);
        }

        var counts = await query
            .GroupBy(x => x.RecipientId)
            .Select(x => new { RecipientId = x.Key, Count = x.Count() })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return counts.ToDictionary(x => x.RecipientId, x => x.Count, StringComparer.Ordinal);
    }

    public async Task AddResultsAsync(IReadOnlyList<CampaignRecipientResult> results, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(results);
        if (results.Count == 0)
        {
            return;
        }

        var campaignIds = results.Select(x => x.CampaignId).Distinct().ToList();
        var senders = await Campaigns.AsNoTracking()
            .Where(x => campaignIds.Contains(x.Id))
            .Select(x => new { x.Id, x.SenderKind, x.TenantId })
            .ToDictionaryAsync(x => x.Id, cancellationToken).ConfigureAwait(false);

        foreach (var result in results)
        {
            if (!senders.TryGetValue(result.CampaignId, out var sender))
            {
                throw new InvalidOperationException("A result names a campaign that is not stored.");
            }

            Results.Add(new ResultRow
            {
                CampaignId = result.CampaignId,
                RecipientId = result.RecipientId,
                SenderKind = sender.SenderKind,
                TenantId = sender.TenantId,
                Outcome = (int)result.Outcome,
                SkipReason = (int?)result.SkipReason,
                Error = result.Error is { Length: > 500 } error ? error[..500] : result.Error,
                Language = result.Language,
                DeviceKinds = result.DeviceKinds is null ? null : Kinds(result.DeviceKinds),
                FailureCategory = (int?)result.FailureCategory,
                At = ToDb(result.At),
            });
        }

        await SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CampaignRecipientResult>> GetResultsAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var rows = await Results.AsNoTracking()
            .Where(x => x.CampaignId == campaignId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(ToResult)];
    }

    public async Task<CampaignResultPage> GetResultPageAsync(Guid campaignId, RecipientOutcome? outcome, int skip, int take, CancellationToken cancellationToken)
    {
        var query = Results.AsNoTracking().Where(x => x.CampaignId == campaignId);
        if (outcome is { } wanted)
        {
            query = query.Where(x => x.Outcome == (int)wanted);
        }

        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var rows = total == 0 || take <= 0
            ? []
            : await query.OrderBy(x => x.RecipientId).Skip(Math.Max(0, skip)).Take(take).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new CampaignResultPage([.. rows.Select(ToResult)], total);
    }

    public async Task<IReadOnlyDictionary<Guid, CampaignTotals>> GetTotalsAsync(IReadOnlyCollection<Guid> campaignIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(campaignIds);
        var totals = new Dictionary<Guid, CampaignTotals>();
        if (campaignIds.Count == 0)
        {
            return totals;
        }

        var ids = campaignIds.Distinct().ToList();
        var outcomes = await Results.AsNoTracking()
            .Where(x => ids.Contains(x.CampaignId))
            .GroupBy(x => new { x.CampaignId, x.Outcome })
            .Select(x => new { x.Key.CampaignId, x.Key.Outcome, Count = x.Count() })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var opens = await Events.AsNoTracking()
            .Where(x => ids.Contains(x.CampaignId) && (x.Kind == (int)CampaignEventKind.Opened || x.Kind == (int)CampaignEventKind.Delivered))
            .Select(x => new { x.CampaignId, x.RecipientId, x.Kind })
            .Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var archived = await Campaigns.AsNoTracking()
            .Where(x => ids.Contains(x.Id) && x.ArchivedTotalsJson != null)
            .Select(x => new { x.Id, x.ArchivedTotalsJson })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        foreach (var id in ids)
        {
            int Count(RecipientOutcome outcome) => outcomes.Where(x => x.CampaignId == id && x.Outcome == (int)outcome).Sum(x => x.Count);
            var opened = opens.Where(x => x.CampaignId == id && x.Kind == (int)CampaignEventKind.Opened).Select(x => x.RecipientId).Distinct(StringComparer.Ordinal).Count();
            var delivered = opens.Where(x => x.CampaignId == id).Select(x => x.RecipientId).Distinct(StringComparer.Ordinal).Count();
            var sent = Count(RecipientOutcome.Sent);
            var failed = Count(RecipientOutcome.Failed);
            var skipped = Count(RecipientOutcome.Skipped);
            if (sent + failed + skipped + opened + delivered > 0)
            {
                totals[id] = new CampaignTotals(sent, failed, skipped, opened, delivered);
            }
            else if (archived.FirstOrDefault(x => x.Id == id)?.ArchivedTotalsJson is { } json
                && System.Text.Json.JsonSerializer.Deserialize<CampaignTotals>(json, RowMapping.JsonOptions) is { } kept)
            {
                totals[id] = kept;
            }
        }

        return totals;
    }

    public async Task AddEventAsync(CampaignEvent campaignEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(campaignEvent);
        var kind = (int)campaignEvent.Kind;
        if (campaignEvent.Kind == CampaignEventKind.Delivered
            && await Events.AnyAsync(x => x.CampaignId == campaignEvent.CampaignId && x.RecipientId == campaignEvent.RecipientId && x.Kind == kind, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        Events.Add(new EventRow
        {
            CampaignId = campaignEvent.CampaignId,
            RecipientId = campaignEvent.RecipientId,
            Kind = kind,
            Action = campaignEvent.Action,
            At = ToDb(campaignEvent.At),
        });
        await SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> ReleaseLeaseAsync(Guid id, Guid leaseId, DateTimeOffset notBefore, CancellationToken cancellationToken)
    {
        DateTime? at = ToDb(notBefore);
        var changed = await Campaigns
            .Where(x => x.Id == id && x.Status == Sending && x.LeaseId == leaseId)
            .ExecuteUpdateAsync(
                s => s
                    .SetProperty(x => x.Status, Scheduled)
                    .SetProperty(x => x.NotBefore, at)
                    .SetProperty(x => x.LockedUntil, (DateTime?)null)
                    .SetProperty(x => x.LeaseId, (Guid?)null),
                cancellationToken).ConfigureAwait(false);
        return changed == 1;
    }

    public async Task SetTargetedAsync(Guid id, int targeted, CancellationToken cancellationToken)
    {
        int? count = targeted;
        await Campaigns.Where(x => x.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Targeted, count), cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> ArchiveResultsAsync(DateTimeOffset sentBefore, CancellationToken cancellationToken)
    {
        var before = ToDb(sentBefore);
        var candidates = await Campaigns.AsNoTracking()
            .Where(x => x.SentAt != null && x.SentAt < before)
            .Where(x => Results.Any(r => r.CampaignId == x.Id) || Events.Any(e => e.CampaignId == x.Id))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        foreach (var id in candidates)
        {
            // Totals first, then the rows: a run stopped in between archives the campaign again next time.
            var totals = (await GetTotalsAsync([id], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(id);
            var json = totals is null ? null : System.Text.Json.JsonSerializer.Serialize(totals, RowMapping.JsonOptions);
            await Campaigns.Where(x => x.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ArchivedTotalsJson, json), cancellationToken).ConfigureAwait(false);
            await Results.Where(x => x.CampaignId == id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await Events.Where(x => x.CampaignId == id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }

        return candidates.Count;
    }

    public async Task<IReadOnlyList<CampaignEvent>> GetEventsAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var rows = await Events.AsNoTracking()
            .Where(x => x.CampaignId == campaignId)
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(ToEvent)];
    }

    private TContext Checked()
    {
        if (!_checked)
        {
            if (_context.Model.FindEntityType(typeof(CampaignRow)) is null)
            {
                throw new InvalidOperationException(
                    $"{typeof(TContext).Name} has no push campaign tables. Call modelBuilder.ApplyPushCampaigns() in its OnModelCreating and add a migration.");
            }

            _checked = true;
        }

        return _context;
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Detach();
        }
    }

    /// <summary>Stops tracking this store's rows (never the application's own entities).</summary>
    private void Detach()
    {
        foreach (var entry in _context.ChangeTracker.Entries().ToList())
        {
            if (entry.Entity is CampaignRow or ResultRow or EventRow or DeviceRow or PreferenceRow)
            {
                entry.State = EntityState.Detached;
            }
        }
    }
}
