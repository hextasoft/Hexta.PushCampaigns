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

    /// <summary>
    /// The people the sender may reach, with the campaign's audience as a hint so the application can filter in its
    /// own database (for example only state 33). The engine still applies every condition, so the hint may be ignored;
    /// an adapter that uses it must return everyone who could match (a superset), never fewer. The default calls
    /// <see cref="GetRecipientsAsync(PushSender, CancellationToken)"/>.
    /// </summary>
    /// <param name="sender">The sender.</param>
    /// <param name="hint">The campaign's conditions and device kinds.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The recipients.</returns>
    IAsyncEnumerable<PushRecipient> GetRecipientsAsync(PushSender sender, PushAudienceHint hint, CancellationToken cancellationToken) =>
        GetRecipientsAsync(sender, cancellationToken);

    /// <summary>The values to offer for a dimension whose options come from the application ("FromProduct").</summary>
    /// <param name="dimensionKey">The dimension.</param>
    /// <param name="sender">The sender using the editor.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The values with labels.</returns>
    Task<IReadOnlyList<PushOption>> GetOptionsAsync(string dimensionKey, PushSender sender, CancellationToken cancellationToken);
}

/// <summary>
/// Where campaigns, devices, preferences, results and events are kept. <see cref="InMemoryPushCampaignStore"/> is for
/// tests and samples; the Hexta.PushCampaigns.EntityFrameworkCore package keeps them in the application's database.
/// Implementations must be thread-safe, and the status and lease methods must be atomic (two dispatchers may call
/// them at the same moment).
/// </summary>
public interface IPushCampaignStore
{
    /// <summary>Adds or replaces a campaign (every property, including status and lease).</summary>
    /// <param name="campaign">The campaign.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task SaveCampaignAsync(PushCampaign campaign, CancellationToken cancellationToken);

    /// <summary>A campaign by id, or null.</summary>
    /// <param name="id">The id.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The campaign, or null.</returns>
    Task<PushCampaign?> GetCampaignAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Removes a campaign that has no results (draft or cancelled before sending). False when it has results.</summary>
    /// <param name="id">The campaign.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>True when it was removed or didn't exist.</returns>
    Task<bool> DeleteCampaignAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>A page of a sender's campaigns (the platform's, or one tenant's), newest first.</summary>
    /// <param name="kind">Platform or tenant.</param>
    /// <param name="tenantId">The tenant, for tenant campaigns.</param>
    /// <param name="status">Only this status, or null for all.</param>
    /// <param name="skip">How many to skip.</param>
    /// <param name="take">How many to return at most.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The page and the total.</returns>
    Task<CampaignPage> ListCampaignsAsync(PushSenderKind kind, string? tenantId, CampaignStatus? status, int skip, int take, CancellationToken cancellationToken);

    /// <summary>
    /// Campaigns to dispatch, oldest first: scheduled ones whose time (and <see cref="PushCampaign.NotBefore"/>) has
    /// come, and sending ones whose <see cref="PushCampaign.LockedUntil"/> has passed (left by a stopped dispatcher).
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The campaigns.</returns>
    Task<IReadOnlyList<PushCampaign>> GetDueCampaignsAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Moves a campaign from one status to another if it is still in the first; false when someone else got there
    /// first.
    /// </summary>
    /// <param name="id">The campaign.</param>
    /// <param name="currentStatus">The status it must have.</param>
    /// <param name="newStatus">The new status.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>True when the status changed.</returns>
    Task<bool> TryChangeStatusAsync(Guid id, CampaignStatus currentStatus, CampaignStatus newStatus, CancellationToken cancellationToken);

    /// <summary>
    /// Takes a campaign for sending, atomically: a scheduled one that is due at <paramref name="now"/>, or a sending
    /// one whose lease has expired. It becomes <see cref="CampaignStatus.Sending"/> with the new lease.
    /// </summary>
    /// <param name="id">The campaign.</param>
    /// <param name="leaseId">The dispatcher run taking it.</param>
    /// <param name="now">The current time.</param>
    /// <param name="lockedUntil">When the lease ends unless renewed.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>True when this run now holds it.</returns>
    Task<bool> TryLeaseAsync(Guid id, Guid leaseId, DateTimeOffset now, DateTimeOffset lockedUntil, CancellationToken cancellationToken);

    /// <summary>Extends a lease; false when the campaign is no longer sending under this lease (cancelled or taken).</summary>
    /// <param name="id">The campaign.</param>
    /// <param name="leaseId">The dispatcher run holding it.</param>
    /// <param name="lockedUntil">The new end of the lease.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>True when the lease was extended.</returns>
    Task<bool> RenewLeaseAsync(Guid id, Guid leaseId, DateTimeOffset lockedUntil, CancellationToken cancellationToken);

    /// <summary>Marks a campaign sent and releases the lease; false when it is no longer sending under this lease.</summary>
    /// <param name="id">The campaign.</param>
    /// <param name="leaseId">The dispatcher run holding it.</param>
    /// <param name="sentAt">When it finished.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>True when it was marked sent.</returns>
    Task<bool> CompleteSendAsync(Guid id, Guid leaseId, DateTimeOffset sentAt, CancellationToken cancellationToken);

    /// <summary>Holds a scheduled campaign until a time (quiet hours); false when it is no longer scheduled.</summary>
    /// <param name="id">The campaign.</param>
    /// <param name="notBefore">The earliest time it may go.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>True when it was held.</returns>
    Task<bool> TryDeferAsync(Guid id, DateTimeOffset notBefore, CancellationToken cancellationToken);

    /// <summary>Adds a device, or refreshes it when the token is already known in the scope (it may move to another recipient).</summary>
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

    /// <summary>Counts failed campaign sends per device (one more for each failed token, back to 0 for each succeeded one).</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="succeededTokens">Tokens a send reached.</param>
    /// <param name="failedTokens">Tokens a send failed for (not removed ones).</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task RecordDeviceOutcomesAsync(AudienceScope scope, IReadOnlyCollection<string> succeededTokens, IReadOnlyCollection<string> failedTokens, CancellationToken cancellationToken);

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
    /// How many campaigns of one kind of sender each recipient was sent since a time (only
    /// <see cref="RecipientOutcome.Sent"/> results count): all senders of that kind, or one tenant's when
    /// <paramref name="tenantId"/> is given. Recipients with none are left out.
    /// </summary>
    /// <param name="kind">The kind of sender (the audience kind): platform users and tenant customers never share a count.</param>
    /// <param name="recipientIds">The recipients.</param>
    /// <param name="since">The start of the period.</param>
    /// <param name="tenantId">Only this tenant's campaigns, or null for all of the kind.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Recipient id → count.</returns>
    Task<IReadOnlyDictionary<string, int>> CountSentSinceAsync(PushSenderKind kind, IReadOnlyCollection<string> recipientIds, DateTimeOffset since, string? tenantId, CancellationToken cancellationToken);

    /// <summary>Records results (at most one per campaign and recipient).</summary>
    /// <param name="results">The results.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task AddResultsAsync(IReadOnlyList<CampaignRecipientResult> results, CancellationToken cancellationToken);

    /// <summary>A campaign's results.</summary>
    /// <param name="campaignId">The campaign.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The results.</returns>
    Task<IReadOnlyList<CampaignRecipientResult>> GetResultsAsync(Guid campaignId, CancellationToken cancellationToken);

    /// <summary>A page of a campaign's results, by recipient id.</summary>
    /// <param name="campaignId">The campaign.</param>
    /// <param name="outcome">Only this outcome, or null for all.</param>
    /// <param name="skip">How many to skip.</param>
    /// <param name="take">How many to return at most.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The page and the total.</returns>
    Task<CampaignResultPage> GetResultPageAsync(Guid campaignId, RecipientOutcome? outcome, int skip, int take, CancellationToken cancellationToken);

    /// <summary>Counts for several campaigns (campaigns with nothing recorded are left out).</summary>
    /// <param name="campaignIds">The campaigns.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Campaign id → counts.</returns>
    Task<IReadOnlyDictionary<Guid, CampaignTotals>> GetTotalsAsync(IReadOnlyCollection<Guid> campaignIds, CancellationToken cancellationToken);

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

    /// <summary>How many people and devices an audience reaches now, on some kinds of device only.</summary>
    /// <param name="sender">The sender.</param>
    /// <param name="audience">The conditions.</param>
    /// <param name="devices">The device kinds; null or empty for every kind the sender reaches.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The estimate, with the people left out by opt-out and caps.</returns>
    /// <exception cref="CampaignValidationException">A condition or device kind doesn't fit the configuration.</exception>
    Task<AudienceEstimate> EstimateAsync(PushSender sender, IReadOnlyList<AudienceCondition> audience, IReadOnlyList<PushDeviceKind>? devices, CancellationToken cancellationToken = default);

    /// <summary>Creates a draft.</summary>
    /// <param name="sender">The sender.</param>
    /// <param name="name">A name for the sender's list.</param>
    /// <param name="contents">The text per language.</param>
    /// <param name="audience">The conditions.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The draft.</returns>
    /// <exception cref="CampaignValidationException">Something doesn't fit the configuration.</exception>
    Task<PushCampaign> CreateDraftAsync(PushSender sender, string name, IReadOnlyList<CampaignContent> contents, IReadOnlyList<AudienceCondition> audience, CancellationToken cancellationToken = default);

    /// <summary>Creates a draft with device kinds and a festival.</summary>
    /// <param name="sender">The sender.</param>
    /// <param name="draft">What the campaign says and to whom.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The draft.</returns>
    /// <exception cref="CampaignValidationException">Something doesn't fit the configuration.</exception>
    Task<PushCampaign> CreateDraftAsync(PushSender sender, CampaignDraft draft, CancellationToken cancellationToken = default);

    /// <summary>Changes a draft's or scheduled campaign's name, text and audience (a scheduled one keeps its time).</summary>
    /// <param name="sender">The sender (must own the campaign).</param>
    /// <param name="id">The campaign.</param>
    /// <param name="name">A name for the sender's list.</param>
    /// <param name="contents">The text per language.</param>
    /// <param name="audience">The conditions.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The changed campaign.</returns>
    /// <exception cref="CampaignValidationException">Not this sender's, already sending or sent, or something doesn't fit.</exception>
    Task<PushCampaign> UpdateDraftAsync(PushSender sender, Guid id, string name, IReadOnlyList<CampaignContent> contents, IReadOnlyList<AudienceCondition> audience, CancellationToken cancellationToken = default);

    /// <summary>Changes a draft or scheduled campaign (a scheduled one keeps its time).</summary>
    /// <param name="sender">The sender (must own the campaign).</param>
    /// <param name="id">The campaign.</param>
    /// <param name="draft">What the campaign says and to whom.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The changed campaign.</returns>
    /// <exception cref="CampaignValidationException">Not this sender's, already sending or sent, or something doesn't fit.</exception>
    Task<PushCampaign> UpdateAsync(PushSender sender, Guid id, CampaignDraft draft, CancellationToken cancellationToken = default);

    /// <summary>Copies a campaign of this sender as a new draft (not scheduled), whatever its status.</summary>
    /// <param name="sender">The sender (must own the campaign).</param>
    /// <param name="id">The campaign.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The new draft.</returns>
    /// <exception cref="CampaignValidationException">Not this sender's.</exception>
    Task<PushCampaign> DuplicateAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default);

    /// <summary>Deletes a draft, or a cancelled campaign that sent nothing.</summary>
    /// <param name="sender">The sender (must own the campaign).</param>
    /// <param name="id">The campaign.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>A task.</returns>
    /// <exception cref="CampaignValidationException">Not this sender's, or scheduled, sending, sent or with results.</exception>
    Task DeleteAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default);

    /// <summary>Schedules a draft (or reschedules a scheduled campaign).</summary>
    /// <param name="sender">The sender (must own the campaign).</param>
    /// <param name="id">The campaign.</param>
    /// <param name="sendAt">When it should go out; null means now. A time in quiet hours is held to the end of the window.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The scheduled campaign.</returns>
    /// <exception cref="CampaignValidationException">Not a draft or scheduled campaign of this sender, or the sender is turned off.</exception>
    Task<PushCampaign> ScheduleAsync(PushSender sender, Guid id, DateTimeOffset? sendAt, CancellationToken cancellationToken = default);

    /// <summary>
    /// Cancels a draft or scheduled campaign. A campaign already sending stops after the chunk it is on; what was sent
    /// stays recorded.
    /// </summary>
    /// <param name="sender">The sender (must own the campaign).</param>
    /// <param name="id">The campaign.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The cancelled campaign.</returns>
    /// <exception cref="CampaignValidationException">Already sent, or not this sender's.</exception>
    Task<PushCampaign> CancelAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default);

    /// <summary>A campaign of this sender, or null.</summary>
    /// <param name="sender">The sender.</param>
    /// <param name="id">The campaign.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The campaign, or null when it doesn't exist or isn't this sender's.</returns>
    Task<PushCampaign?> GetAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default);

    /// <summary>All of this sender's campaigns, newest first.</summary>
    /// <param name="sender">The sender.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The campaigns.</returns>
    Task<IReadOnlyList<PushCampaign>> ListAsync(PushSender sender, CancellationToken cancellationToken = default);

    /// <summary>A page of this sender's campaigns, newest first.</summary>
    /// <param name="sender">The sender.</param>
    /// <param name="status">Only this status, or null for all.</param>
    /// <param name="page">The page, from 1.</param>
    /// <param name="pageSize">Campaigns per page, 1 to 100.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The page, with the counts of each campaign on it.</returns>
    Task<(CampaignPage Page, IReadOnlyDictionary<Guid, CampaignTotals> Totals)> ListPageAsync(PushSender sender, CampaignStatus? status, int page, int pageSize, CancellationToken cancellationToken = default);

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

    /// <summary>How a campaign did, in all and by language, device kind and day (in the configured time zone).</summary>
    /// <param name="sender">The sender (must own the campaign).</param>
    /// <param name="id">The campaign.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The report, or null when it isn't this sender's.</returns>
    Task<CampaignReport?> GetReportAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default);

    /// <summary>A page of a campaign's per-recipient results.</summary>
    /// <param name="sender">The sender (must own the campaign).</param>
    /// <param name="id">The campaign.</param>
    /// <param name="outcome">Only this outcome, or null for all.</param>
    /// <param name="page">The page, from 1.</param>
    /// <param name="pageSize">Results per page, 1 to 500.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The page, or null when it isn't this sender's.</returns>
    Task<CampaignResultPage?> GetResultPageAsync(PushSender sender, Guid id, RecipientOutcome? outcome, int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>
    /// The values the editor offers for a dimension: the configured list, a built-in set or the application's
    /// (<see cref="IPushAudienceSource.GetOptionsAsync"/>); configured languages for a Language dimension; the
    /// sender's device kinds for a Device dimension; empty for DaysAgo.
    /// </summary>
    /// <param name="sender">The sender using the editor.</param>
    /// <param name="dimensionKey">The dimension.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The values, or null when the dimension doesn't exist or isn't available to the sender.</returns>
    Task<IReadOnlyList<PushOption>?> GetOptionsAsync(PushSender sender, string dimensionKey, CancellationToken cancellationToken = default);
}

/// <summary>Sends campaigns whose time has come. Call it from a timer (the endpoints package hosts one).</summary>
public interface IPushCampaignDispatcher
{
    /// <summary>
    /// Sends every scheduled campaign that is due, and resumes any campaign a stopped dispatcher left half-sent
    /// (its lease expired), sending only to recipients with no recorded result. During the configured quiet hours
    /// nothing is sent: scheduled campaigns are held to the end of the window.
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
    /// <param name="token">The provider token (for a browser, the Web Push subscription as JSON).</param>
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

    /// <summary>
    /// Records an open from the <see cref="CampaignDataKeys.OpenToken"/> in the push, without sign-in: the token names
    /// the campaign and the recipient and is checked against <see cref="EndpointOptions.OpenTokenKey"/> and its expiry.
    /// </summary>
    /// <param name="openToken">The token from the push data.</param>
    /// <param name="campaignId">The campaign the app says it is (must match the token), or null.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>False when the token is not valid, has expired, names another campaign, or the campaign doesn't exist.</returns>
    Task<bool> ReportOpenedByTokenAsync(string openToken, Guid? campaignId = null, CancellationToken cancellationToken = default);

    /// <summary>Records that a recipient did a campaign's action, such as "theme-picked" or "plan-paid".</summary>
    /// <param name="campaignId">The campaign.</param>
    /// <param name="recipientId">The recipient.</param>
    /// <param name="action">The action's name.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>False when the campaign doesn't exist.</returns>
    Task<bool> ReportActionAsync(Guid campaignId, string recipientId, string action, CancellationToken cancellationToken = default);
}
