namespace Hexta.PushCampaigns.Campaigns;

/// <summary>
/// The application's adapter: who a sender may reach and what is known about them. The only place application
/// knowledge enters the engine. Registered scoped, so it may use the application's database context.
/// </summary>
public interface IPushAudienceSource
{
    /// <summary>
    /// The people the sender may reach, already narrowed by the application's own rules (the tenant's customers,
    /// active, not deleted). The engine applies the campaign's conditions, opt-outs and caps; for a tenant sender it
    /// also drops anyone whose <see cref="PushRecipient.TenantId"/> is not the sender's.
    /// </summary>
    /// <param name="sender">The sender.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The recipients.</returns>
    IAsyncEnumerable<PushRecipient> GetRecipientsAsync(PushSender sender, CancellationToken cancellationToken);

    /// <summary>The values to offer for a dimension whose options come from the application ("FromProduct").</summary>
    /// <param name="dimensionKey">The dimension.</param>
    /// <param name="sender">The sender using the editor.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The values with labels.</returns>
    Task<IReadOnlyList<PushOption>> GetOptionsAsync(string dimensionKey, PushSender sender, CancellationToken cancellationToken);
}

/// <summary>
/// Where campaigns, devices, preferences, results and events are kept. <see cref="InMemoryPushCampaignStore"/> is for
/// tests and samples; a storage package provides a database store. Implementations must be thread-safe.
/// </summary>
public interface IPushCampaignStore
{
    /// <summary>Adds or replaces a campaign.</summary>
    /// <param name="campaign">The campaign.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task SaveCampaignAsync(PushCampaign campaign, CancellationToken cancellationToken);

    /// <summary>A campaign by id, or null.</summary>
    /// <param name="id">The id.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The campaign, or null.</returns>
    Task<PushCampaign?> GetCampaignAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>A sender's campaigns (the platform's, or one tenant's), newest first.</summary>
    /// <param name="kind">Platform or tenant.</param>
    /// <param name="tenantId">The tenant, for tenant campaigns.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The campaigns.</returns>
    Task<IReadOnlyList<PushCampaign>> ListCampaignsAsync(PushSenderKind kind, string? tenantId, CancellationToken cancellationToken);

    /// <summary>Scheduled campaigns whose time (and <see cref="PushCampaign.NotBefore"/>) has come, oldest first.</summary>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The campaigns.</returns>
    Task<IReadOnlyList<PushCampaign>> GetDueCampaignsAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Moves a campaign from one status to another if it is still in the first; false when someone else got there
    /// first. Used so two dispatchers never send the same campaign.
    /// </summary>
    /// <param name="id">The campaign.</param>
    /// <param name="currentStatus">The status it must have.</param>
    /// <param name="newStatus">The new status.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>True when the status changed.</returns>
    Task<bool> TryChangeStatusAsync(Guid id, CampaignStatus currentStatus, CampaignStatus newStatus, CancellationToken cancellationToken);

    /// <summary>Adds a device, or refreshes it when the token is already known (it may move to another recipient).</summary>
    /// <param name="device">The device.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task UpsertDeviceAsync(PushDevice device, CancellationToken cancellationToken);

    /// <summary>Forgets a device token in a scope.</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="token">The token.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task RemoveDeviceAsync(AudienceScope scope, string token, CancellationToken cancellationToken);

    /// <summary>The devices of some recipients in a scope.</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="recipientIds">The recipients.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Their devices.</returns>
    Task<IReadOnlyList<PushDevice>> GetDevicesAsync(AudienceScope scope, IReadOnlyCollection<string> recipientIds, CancellationToken cancellationToken);

    /// <summary>Recipients' preferences in a scope (those with none are left out).</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="recipientIds">The recipients.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Their preferences.</returns>
    Task<IReadOnlyList<PushPreference>> GetPreferencesAsync(AudienceScope scope, IReadOnlyCollection<string> recipientIds, CancellationToken cancellationToken);

    /// <summary>Adds or replaces a preference.</summary>
    /// <param name="preference">The preference.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task SetPreferenceAsync(PushPreference preference, CancellationToken cancellationToken);

    /// <summary>
    /// How many campaigns each recipient was sent since a time: all senders, or one tenant's when
    /// <paramref name="tenantId"/> is given. Recipients with none are left out.
    /// </summary>
    /// <param name="recipientIds">The recipients.</param>
    /// <param name="since">The start of the period.</param>
    /// <param name="tenantId">Only this tenant's campaigns, or null for all.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Recipient id → count.</returns>
    Task<IReadOnlyDictionary<string, int>> CountSentSinceAsync(IReadOnlyCollection<string> recipientIds, DateTimeOffset since, string? tenantId, CancellationToken cancellationToken);

    /// <summary>Records results.</summary>
    /// <param name="results">The results.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task AddResultsAsync(IReadOnlyList<CampaignRecipientResult> results, CancellationToken cancellationToken);

    /// <summary>A campaign's results.</summary>
    /// <param name="campaignId">The campaign.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The results.</returns>
    Task<IReadOnlyList<CampaignRecipientResult>> GetResultsAsync(Guid campaignId, CancellationToken cancellationToken);

    /// <summary>Records an event.</summary>
    /// <param name="campaignEvent">The event.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task AddEventAsync(CampaignEvent campaignEvent, CancellationToken cancellationToken);

    /// <summary>A campaign's events.</summary>
    /// <param name="campaignId">The campaign.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The events.</returns>
    Task<IReadOnlyList<CampaignEvent>> GetEventsAsync(Guid campaignId, CancellationToken cancellationToken);
}

/// <summary>Writing, scheduling and checking campaigns.</summary>
public interface IPushCampaignService
{
    /// <summary>How many people and devices an audience reaches now (after opt-outs, devices and caps).</summary>
    /// <param name="sender">The sender.</param>
    /// <param name="audience">The conditions.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The estimate. It is computed exactly as a send would choose recipients.</returns>
    /// <exception cref="CampaignValidationException">A condition doesn't fit the configuration.</exception>
    Task<AudienceEstimate> EstimateAsync(PushSender sender, IReadOnlyList<AudienceCondition> audience, CancellationToken cancellationToken = default);

    /// <summary>Creates a draft.</summary>
    /// <param name="sender">The sender.</param>
    /// <param name="name">A name for the sender's list.</param>
    /// <param name="contents">The text per language.</param>
    /// <param name="audience">The conditions.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The draft.</returns>
    /// <exception cref="CampaignValidationException">Something doesn't fit the configuration.</exception>
    Task<PushCampaign> CreateDraftAsync(PushSender sender, string name, IReadOnlyList<CampaignContent> contents, IReadOnlyList<AudienceCondition> audience, CancellationToken cancellationToken = default);

    /// <summary>Changes a draft's name, text and audience.</summary>
    /// <param name="sender">The sender (must own the campaign).</param>
    /// <param name="id">The campaign.</param>
    /// <param name="name">A name for the sender's list.</param>
    /// <param name="contents">The text per language.</param>
    /// <param name="audience">The conditions.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The changed draft.</returns>
    /// <exception cref="CampaignValidationException">Not a draft of this sender, or something doesn't fit.</exception>
    Task<PushCampaign> UpdateDraftAsync(PushSender sender, Guid id, string name, IReadOnlyList<CampaignContent> contents, IReadOnlyList<AudienceCondition> audience, CancellationToken cancellationToken = default);

    /// <summary>Schedules a draft (or reschedules a scheduled campaign).</summary>
    /// <param name="sender">The sender (must own the campaign).</param>
    /// <param name="id">The campaign.</param>
    /// <param name="sendAt">When it should go out; null means now. A time in quiet hours is held to the end of the window.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The scheduled campaign.</returns>
    /// <exception cref="CampaignValidationException">Not a draft or scheduled campaign of this sender, or the sender is turned off.</exception>
    Task<PushCampaign> ScheduleAsync(PushSender sender, Guid id, DateTimeOffset? sendAt, CancellationToken cancellationToken = default);

    /// <summary>Cancels a draft or scheduled campaign.</summary>
    /// <param name="sender">The sender (must own the campaign).</param>
    /// <param name="id">The campaign.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The cancelled campaign.</returns>
    /// <exception cref="CampaignValidationException">Already sending or sent, or not this sender's.</exception>
    Task<PushCampaign> CancelAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default);

    /// <summary>A campaign of this sender, or null.</summary>
    /// <param name="sender">The sender.</param>
    /// <param name="id">The campaign.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The campaign, or null when it doesn't exist or isn't this sender's.</returns>
    Task<PushCampaign?> GetAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default);

    /// <summary>This sender's campaigns, newest first.</summary>
    /// <param name="sender">The sender.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The campaigns.</returns>
    Task<IReadOnlyList<PushCampaign>> ListAsync(PushSender sender, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends a campaign to the editing person's own devices (<see cref="PushSender.UserId"/>, as one of the application's
    /// users), in their language. Never recorded and never counted towards caps; quiet hours don't apply.
    /// </summary>
    /// <param name="sender">The sender, with the person's id.</param>
    /// <param name="id">The campaign.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>The provider's result; <see cref="PushSendResult.Rejected"/> when the person has no device.</returns>
    /// <exception cref="CampaignValidationException">Not this sender's campaign, or no person on the sender.</exception>
    Task<PushSendResult> TestSendAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default);

    /// <summary>How a campaign did.</summary>
    /// <param name="sender">The sender (must own the campaign).</param>
    /// <param name="id">The campaign.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The summary, or null when it isn't this sender's.</returns>
    Task<CampaignSummary?> GetSummaryAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default);
}

/// <summary>Sends campaigns whose time has come. Call it from a timer (the endpoints package hosts one).</summary>
public interface IPushCampaignDispatcher
{
    /// <summary>
    /// Sends every scheduled campaign that is due, except while the configured quiet hours last: those are held to
    /// the end of the window.
    /// </summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>What went out and what waits.</returns>
    Task<DispatchReport> DispatchDueAsync(CancellationToken cancellationToken = default);
}

/// <summary>Devices and preferences, as reported by apps and browsers.</summary>
public interface IPushAudienceRegistry
{
    /// <summary>Adds or refreshes a device.</summary>
    /// <param name="scope">Users, or a tenant's customers.</param>
    /// <param name="recipientId">Whose device.</param>
    /// <param name="token">The provider token.</param>
    /// <param name="kind">Android, iPhone or browser.</param>
    /// <param name="language">The device or browser language, or null.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task RegisterDeviceAsync(AudienceScope scope, string recipientId, string token, PushDeviceKind kind, string? language, CancellationToken cancellationToken = default);

    /// <summary>Forgets a device (signed out, or the browser unsubscribed).</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="token">The token.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task RemoveDeviceAsync(AudienceScope scope, string token, CancellationToken cancellationToken = default);

    /// <summary>Saves a person's choices.</summary>
    /// <param name="preference">The choices.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    /// <exception cref="CampaignValidationException">The language is not a configured one.</exception>
    Task SetPreferenceAsync(PushPreference preference, CancellationToken cancellationToken = default);

    /// <summary>A person's choices, or null when they never made any.</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="recipientId">The person.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The preference, or null.</returns>
    Task<PushPreference?> GetPreferenceAsync(AudienceScope scope, string recipientId, CancellationToken cancellationToken = default);
}

/// <summary>What recipients did with campaigns, as reported by apps and browsers.</summary>
public interface IPushCampaignEvents
{
    /// <summary>Records that a recipient opened a campaign (each recipient counts once in summaries).</summary>
    /// <param name="campaignId">The campaign.</param>
    /// <param name="recipientId">The recipient.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>False when the campaign doesn't exist.</returns>
    Task<bool> ReportOpenedAsync(Guid campaignId, string recipientId, CancellationToken cancellationToken = default);

    /// <summary>Records that a recipient did a campaign's action, such as "theme-picked" or "plan-paid".</summary>
    /// <param name="campaignId">The campaign.</param>
    /// <param name="recipientId">The recipient.</param>
    /// <param name="action">The action's name.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>False when the campaign doesn't exist.</returns>
    Task<bool> ReportActionAsync(Guid campaignId, string recipientId, string action, CancellationToken cancellationToken = default);
}
