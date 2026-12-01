namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>Devices and preferences reported by apps and browsers.</summary>
internal sealed class PushAudienceRegistry : IPushAudienceRegistry
{
    private readonly CampaignEngine _engine;
    private readonly IPushCampaignStore _store;
    private readonly TimeProvider _time;

    public PushAudienceRegistry(CampaignEngine engine, IPushCampaignStore store, TimeProvider time)
    {
        _engine = engine;
        _store = store;
        _time = time;
    }

    public Task RegisterDeviceAsync(AudienceScope scope, string recipientId, string token, PushDeviceKind kind, string? language, CancellationToken cancellationToken = default) =>
        RegisterDeviceAsync(scope, recipientId, token, kind, language, null, cancellationToken);

    public async Task RegisterDeviceAsync(AudienceScope scope, string recipientId, string token, PushDeviceKind kind, string? language, string? timeZone, CancellationToken cancellationToken = default)
    {
        var device = Device(scope, recipientId, token, kind, language, timeZone);
        await _store.UpsertDeviceAsync(device, cancellationToken).ConfigureAwait(false);

        // The same subscription stored before under another spelling (before tokens were canonical) goes away.
        var given = token.Trim();
        if (!string.Equals(given, device.Token, StringComparison.Ordinal))
        {
            await _store.RemoveDeviceAsync(scope, given, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task<bool> ImportDeviceAsync(AudienceScope scope, string recipientId, string token, PushDeviceKind kind, string? language, string? timeZone, CancellationToken cancellationToken = default)
    {
        var device = Device(scope, recipientId, token, kind, language, timeZone);
        return _store.AddDeviceIfNewAsync(device, cancellationToken);
    }

    public async Task RemoveDeviceAsync(AudienceScope scope, string token, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrEmpty(token);
        var canonical = PushDeviceTokens.Normalize(token);
        await _store.RemoveDeviceAsync(scope, canonical, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(canonical, token, StringComparison.Ordinal))
        {
            await _store.RemoveDeviceAsync(scope, token, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The device a registration describes, with its token in the canonical form. Language and time zone: null keeps
    /// the stored value, an empty string (or white space) clears it; a time zone this machine doesn't know is ignored
    /// (the stored one is kept) rather than failing the app's registration.
    /// </summary>
    private PushDevice Device(AudienceScope scope, string recipientId, string token, PushDeviceKind kind, string? language, string? timeZone)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrEmpty(recipientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown device kind.");
        }

        string? zone;
        if (timeZone is null)
        {
            zone = null;
        }
        else if (string.IsNullOrWhiteSpace(timeZone))
        {
            zone = string.Empty;
        }
        else
        {
            zone = TimeZones.TryFind(timeZone.Trim(), out _) ? timeZone.Trim() : null;
        }

        var tag = language?.Trim();
        return new PushDevice(scope, recipientId, PushDeviceTokens.Normalize(token), kind, tag, _time.GetUtcNow(), 0, zone);
    }

    public Task SetPreferenceAsync(PushPreference preference, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preference);
        ArgumentNullException.ThrowIfNull(preference.Scope);
        ArgumentException.ThrowIfNullOrEmpty(preference.RecipientId, nameof(preference));

        string? language = null;
        if (!string.IsNullOrWhiteSpace(preference.Language))
        {
            language = _engine.Languages.Match(preference.Language)
                ?? throw new CampaignValidationException($"\"{preference.Language}\" is not one of the configured languages.");
        }

        string? timeZone = null;
        if (!string.IsNullOrWhiteSpace(preference.TimeZone))
        {
            timeZone = preference.TimeZone.Trim();
            if (!TimeZones.TryFind(timeZone, out _))
            {
                throw new CampaignValidationException($"\"{timeZone}\" is not a time zone (use an IANA id such as \"Asia/Dubai\").");
            }
        }

        return _store.SetPreferenceAsync(preference with { Language = language, TimeZone = timeZone }, cancellationToken);
    }

    public async Task<PushPreference?> GetPreferenceAsync(AudienceScope scope, string recipientId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrEmpty(recipientId);
        string[] ids = [recipientId];
        var found = await _store.GetPreferencesAsync(scope, ids, cancellationToken).ConfigureAwait(false);
        return found.Count > 0 ? found[^1] : null;
    }
}

/// <summary>Opens and actions reported by apps and browsers.</summary>
internal sealed class PushCampaignEvents : IPushCampaignEvents
{
    private readonly CampaignEngine _engine;
    private readonly IPushCampaignStore _store;
    private readonly TimeProvider _time;

    public PushCampaignEvents(CampaignEngine engine, IPushCampaignStore store, TimeProvider time)
    {
        _engine = engine;
        _store = store;
        _time = time;
    }

    public Task<bool> ReportOpenedAsync(Guid campaignId, string recipientId, CancellationToken cancellationToken = default) =>
        AddAsync(campaignId, recipientId, CampaignEventKind.Opened, null, cancellationToken);

    public Task<bool> ReportOpenedByTokenAsync(string openToken, Guid? campaignId = null, CancellationToken cancellationToken = default) =>
        AddByTokenAsync(openToken, campaignId, CampaignEventKind.Opened, cancellationToken);

    public Task<bool> ReportDeliveredByTokenAsync(string openToken, Guid? campaignId = null, CancellationToken cancellationToken = default) =>
        AddByTokenAsync(openToken, campaignId, CampaignEventKind.Delivered, cancellationToken);

    private Task<bool> AddByTokenAsync(string openToken, Guid? campaignId, CampaignEventKind kind, CancellationToken cancellationToken)
    {
        if (!_engine.OpenTokens.TryRead(openToken, _time.GetUtcNow(), out var tokenCampaign, out var recipientId)
            || (campaignId is { } claimed && claimed != tokenCampaign)
            || string.IsNullOrEmpty(recipientId))
        {
            return Task.FromResult(false);
        }

        return AddAsync(tokenCampaign, recipientId, kind, null, cancellationToken);
    }

    public Task<bool> ReportActionAsync(Guid campaignId, string recipientId, string action, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        return AddAsync(campaignId, recipientId, CampaignEventKind.Action, action.Trim(), cancellationToken);
    }

    private async Task<bool> AddAsync(Guid campaignId, string recipientId, CampaignEventKind kind, string? action, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(recipientId);
        if (await _store.GetCampaignAsync(campaignId, cancellationToken).ConfigureAwait(false) is null)
        {
            return false;
        }

        await _store.AddEventAsync(new CampaignEvent(campaignId, recipientId, kind, action, _time.GetUtcNow()), cancellationToken).ConfigureAwait(false);
        return true;
    }
}
