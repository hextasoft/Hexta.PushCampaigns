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

    /// <summary>
    /// Names to show for recipients in a campaign's delivery report (for example "Meena Stores" or a customer
    /// number), never tokens. The default returns none, and the report shows the recipient ids.
    /// </summary>
    /// <param name="sender">The sender reading the report.</param>
    /// <param name="recipientIds">The recipients on the page.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Recipient id → display name, for those the application wants to name.</returns>
    Task<IReadOnlyDictionary<string, string>> GetDisplayNamesAsync(PushSender sender, IReadOnlyCollection<string> recipientIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());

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

    /// <summary>
    /// Gives a sending campaign back to the schedule until a time, releasing the lease: some recipients are in their
    /// quiet hours, or are tried again after a passing failure. False when it is no longer sending under this lease.
    /// </summary>
    /// <param name="id">The campaign.</param>
    /// <param name="leaseId">The dispatcher run holding it.</param>
    /// <param name="notBefore">When it continues.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>True when it was released.</returns>
    Task<bool> ReleaseLeaseAsync(Guid id, Guid leaseId, DateTimeOffset notBefore, CancellationToken cancellationToken);

    /// <summary>Records how many recipients matched a campaign's audience when it went out (for "n of N").</summary>
    /// <param name="id">The campaign.</param>
    /// <param name="targeted">Recipients sent to, held for quiet hours, failed or skipped.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task SetTargetedAsync(Guid id, int targeted, CancellationToken cancellationToken);

    /// <summary>
    /// Removes the per-recipient results and the events of campaigns sent before a time, after keeping their totals
    /// in <see cref="PushCampaign.ArchivedTotals"/>. Send history newer than 7 days is never needed by then.
    /// </summary>
    /// <param name="sentBefore">Campaigns sent before this time.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>How many campaigns were archived.</returns>
    Task<int> ArchiveResultsAsync(DateTimeOffset sentBefore, CancellationToken cancellationToken);

    /// <summary>Holds a scheduled campaign until a time (quiet hours); false when it is no longer scheduled.</summary>
    /// <param name="id">The campaign.</param>
    /// <param name="notBefore">The earliest time it may go.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>True when it was held.</returns>
    Task<bool> TryDeferAsync(Guid id, DateTimeOffset notBefore, CancellationToken cancellationToken);

    /// <summary>
    /// Adds a device, or refreshes it when the token is already known in the scope, active or not (it may move to
    /// another recipient). This is a fresh registration: the device is active again with no failures. A null
    /// <see cref="PushDevice.Language"/> or <see cref="PushDevice.TimeZone"/> keeps the stored value; an empty string
    /// clears it. <see cref="PushDevice.Failures"/> and <see cref="PushDevice.InactiveSince"/> are ignored.
    /// </summary>
    /// <param name="device">The device.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task UpsertDeviceAsync(PushDevice device, CancellationToken cancellationToken);

    /// <summary>
    /// Adds a device only when its token is not known in the scope at all, active or inactive, for imports and copies
    /// from another device list. A known token is left exactly as it is: an import never brings back a device the
    /// provider said is gone, never moves a device to another recipient and never changes its language or time zone.
    /// </summary>
    /// <param name="device">The device (an empty language or time zone is stored as none).</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>True when it was added; false when the token was already known.</returns>
    Task<bool> AddDeviceIfNewAsync(PushDevice device, CancellationToken cancellationToken);

    /// <summary>
    /// The devices in a scope with some tokens, active <b>and inactive</b> (see <see cref="PushDevice.InactiveSince"/>),
    /// whoever they belong to: "is this token known at all". Tokens are matched exactly; callers pass canonical
    /// tokens (<see cref="PushDeviceTokens.Normalize"/>).
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="tokens">The tokens.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The devices found (none for unknown tokens).</returns>
    Task<IReadOnlyList<PushDevice>> FindDevicesAsync(AudienceScope scope, IReadOnlyCollection<string> tokens, CancellationToken cancellationToken);

    /// <summary>Forgets a device token in a scope.</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="token">The token.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task RemoveDeviceAsync(AudienceScope scope, string token, CancellationToken cancellationToken);

    /// <summary>
    /// The active devices of some recipients in a scope (inactive ones, no longer registered, are left out). A browser
    /// stored under two spellings of the same subscription (from before tokens were canonical) is returned once: the
    /// most recently registered row.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="recipientIds">The recipients.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Their devices.</returns>
    Task<IReadOnlyList<PushDevice>> GetDevicesAsync(AudienceScope scope, IReadOnlyCollection<string> recipientIds, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps device health after a send: a succeeded token goes back to 0 failures (and is active); a failed one gets
    /// one more failure; a not-registered one is marked inactive (kept for the record, never sent to, until it
    /// registers again).
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="succeededTokens">Tokens a send reached.</param>
    /// <param name="failedTokens">Tokens a send failed for with a lasting error (passing errors are not counted).</param>
    /// <param name="unregisteredTokens">Tokens the provider says are no longer registered.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task RecordDeviceOutcomesAsync(AudienceScope scope, IReadOnlyCollection<string> succeededTokens, IReadOnlyCollection<string> failedTokens, IReadOnlyCollection<string> unregisteredTokens, CancellationToken cancellationToken);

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

    /// <summary>
    /// Counts for several campaigns, from the per-recipient rows or, once archived, from
    /// <see cref="PushCampaign.ArchivedTotals"/>. Campaigns with nothing recorded are left out. Delivered counts
    /// recipients who confirmed arrival or opened it.
    /// </summary>
    /// <param name="campaignIds">The campaigns.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Campaign id → counts.</returns>
    Task<IReadOnlyDictionary<Guid, CampaignTotals>> GetTotalsAsync(IReadOnlyCollection<Guid> campaignIds, CancellationToken cancellationToken);

    /// <summary>Records an event. Delivered events are kept once per campaign and recipient: repeats are ignored.</summary>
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
    /// <param name="sendAt">
    /// When it should go out; null means now. Quiet hours are not applied here: when it goes out, each person inside
    /// their own quiet hours (on their clock) waits until their window ends, and the others get it at once.
    /// </param>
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
    /// Sends a campaign to the editing person's own devices (<see cref="PushSender.UserId"/>), in their language: the
    /// devices they registered as one of the application's users, or, for a tenant sender when they have none there,
    /// the ones they registered as one of that tenant's customers. Never recorded and never counted towards caps; quiet
    /// hours don't apply.
    /// </summary>
    /// <param name="sender">The sender, with the person's id.</param>
    /// <param name="id">The campaign.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>The provider's result; <see cref="PushSendResult.Rejected"/> when the person has no device.</returns>
    /// <exception cref="CampaignValidationException">Not this sender's campaign, or no person on the sender.</exception>
    Task<PushSendResult> TestSendAsync(PushSender sender, Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends a campaign to chosen people in the sender's audience (at most 20, for example colleagues checking a
    /// translation), each in their language (personalisation words get their fallback). Never recorded and never counted towards
    /// caps; quiet hours and opt-outs don't apply: they were picked by name.
    /// </summary>
    /// <param name="sender">The sender (must own the campaign).</param>
    /// <param name="id">The campaign.</param>
    /// <param name="recipientIds">The people, as the application identifies them in the sender's audience.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>The provider's result; rejected when none of them has a device.</returns>
    /// <exception cref="CampaignValidationException">Not this sender's campaign, or no people or more than 20.</exception>
    Task<PushSendResult> TestSendAsync(PushSender sender, Guid id, IReadOnlyList<string> recipientIds, CancellationToken cancellationToken = default);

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
    /// (its lease expired), sending only to recipients with no recorded result. Quiet hours are per person: people
    /// inside their own quiet hours (in their time zone) wait, and the campaign continues when the earliest of their
    /// windows ends; everyone else gets it now. People whose push failed for a passing reason are tried again by later
    /// runs (<see cref="DispatcherOptions.RetryMinutes"/>). A picture store that can't give the campaign's picture
    /// address holds the campaign the same way, and after that time its remaining people are recorded as failed. When
    /// a campaign throws (for example a provider without usable credentials), the other due campaigns are still sent;
    /// then its exception is thrown, or an <see cref="AggregateException"/> for several.
    /// </summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>What went out and what waits.</returns>
    Task<DispatchReport> DispatchDueAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Archives the per-recipient results of campaigns sent more than <see cref="RetentionOptions.ResultsDays"/> ago
    /// (their totals stay). The endpoints package's background service calls it once a day.
    /// </summary>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>How many campaigns were archived.</returns>
    Task<int> ArchiveOldResultsAsync(CancellationToken cancellationToken = default);
}

/// <summary>Devices and preferences, as reported by apps and browsers.</summary>
public interface IPushAudienceRegistry
{
    /// <summary>
    /// Adds or refreshes a device: a fresh registration from the device itself. A known token (even one the provider
    /// said is gone) becomes active again with no failures, and moves to this recipient. The time zone is kept.
    /// </summary>
    /// <param name="scope">Users, or a tenant's customers.</param>
    /// <param name="recipientId">Whose device.</param>
    /// <param name="token">
    /// The provider token. For a browser, the Web Push subscription as JSON; it is stored in the canonical form
    /// (<see cref="PushDeviceTokens.Normalize"/>).
    /// </param>
    /// <param name="kind">Android, iPhone or browser.</param>
    /// <param name="language">The device or browser language. Null keeps the stored one; an empty string clears it.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task RegisterDeviceAsync(AudienceScope scope, string recipientId, string token, PushDeviceKind kind, string? language, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds or refreshes a device, with its time zone for quiet hours: a fresh registration from the device itself
    /// (see the other overload).
    /// </summary>
    /// <param name="scope">Users, or a tenant's customers.</param>
    /// <param name="recipientId">Whose device.</param>
    /// <param name="token">The provider token (for a browser, the Web Push subscription as JSON; stored canonical).</param>
    /// <param name="kind">Android, iPhone or browser.</param>
    /// <param name="language">The device or browser language. Null keeps the stored one; an empty string clears it.</param>
    /// <param name="timeZone">
    /// The device's IANA time zone. Null keeps the stored one; an empty string clears it. One this machine doesn't know
    /// is ignored (the stored one is kept).
    /// </param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task RegisterDeviceAsync(AudienceScope scope, string recipientId, string token, PushDeviceKind kind, string? language, string? timeZone, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a device copied from another list (an import, a one-time copy, a mirror of an older registration table),
    /// only when its token is not known in the scope at all. Unlike <see cref="RegisterDeviceAsync(AudienceScope, string, string, PushDeviceKind, string?, string?, CancellationToken)"/>
    /// it never reactivates a device the provider said is gone, never moves a device to another recipient and never
    /// changes a known device's language or time zone. Safe to run again and on several servers.
    /// </summary>
    /// <param name="scope">Users, or a tenant's customers.</param>
    /// <param name="recipientId">Whose device.</param>
    /// <param name="token">The provider token (for a browser, the Web Push subscription as JSON; stored canonical).</param>
    /// <param name="kind">Android, iPhone or browser.</param>
    /// <param name="language">The device language, or null.</param>
    /// <param name="timeZone">The device's IANA time zone, or null (an unknown one is ignored).</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>True when the device was added; false when its token was already known (active or not).</returns>
    Task<bool> ImportDeviceAsync(AudienceScope scope, string recipientId, string token, PushDeviceKind kind, string? language, string? timeZone, CancellationToken cancellationToken = default);

    /// <summary>
    /// Forgets a device (signed out, or the browser unsubscribed). A browser subscription is matched in its canonical
    /// form, so any spelling of it removes the device.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="token">The token.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    Task RemoveDeviceAsync(AudienceScope scope, string token, CancellationToken cancellationToken = default);

    /// <summary>Saves a person's choices.</summary>
    /// <param name="preference">The choices.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task.</returns>
    /// <exception cref="CampaignValidationException">The language is not a configured one, or the time zone is unknown.</exception>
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

    /// <summary>
    /// Records that a push arrived on the recipient's device (a delivery receipt from the app or service worker),
    /// authorised by the same token as opens. Recorded once per recipient: repeats return true and add nothing.
    /// Best effort: iPhones report through the notification service extension (every campaign push carries
    /// mutable-content, but iOS may not run the extension, for example in Low Power Mode or when it runs out of
    /// time), browsers through the service worker, and apps that are force-stopped report nothing.
    /// </summary>
    /// <param name="openToken">The token from the push data.</param>
    /// <param name="campaignId">The campaign the app says it is (must match the token), or null.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>False when the token is not valid, has expired, names another campaign, or the campaign doesn't exist.</returns>
    Task<bool> ReportDeliveredByTokenAsync(string openToken, Guid? campaignId = null, CancellationToken cancellationToken = default);

    /// <summary>Records that a recipient did a campaign's action, such as "theme-picked" or "plan-paid".</summary>
    /// <param name="campaignId">The campaign.</param>
    /// <param name="recipientId">The recipient.</param>
    /// <param name="action">The action's name.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>False when the campaign doesn't exist.</returns>
    Task<bool> ReportActionAsync(Guid campaignId, string recipientId, string action, CancellationToken cancellationToken = default);
}

/// <summary>A picture being uploaded, already checked against <see cref="ImageOptions"/>.</summary>
/// <param name="Content">The bytes (read once).</param>
/// <param name="ContentType">"image/jpeg", "image/png" or "image/webp", from the file's signature.</param>
/// <param name="Extension">".jpg", ".png" or ".webp".</param>
/// <param name="Length">The size in bytes.</param>
/// <param name="Width">The width in pixels, from the file's header.</param>
/// <param name="Height">The height in pixels, from the file's header.</param>
/// <param name="Sender">Who uploads it (a tenant's pictures can be kept apart).</param>
public sealed record PushImageUpload(Stream Content, string ContentType, string Extension, long Length, int Width, int Height, PushSender Sender);

/// <summary>
/// Where campaign pictures are kept (the application's object storage, for example Cloudflare R2 or Amazon S3).
/// Campaigns keep the key, not an address; the address is asked for when a campaign goes out, so a signed address
/// can be made fresh then (make it valid well beyond the sending window: days, not hours). Pictures must be served
/// over https. When the storage fails, throw <see cref="PushImageStoreException"/>: the editor's routes then answer
/// 502 or 503 with a plain message instead of 500.
/// </summary>
public interface IPushImageStore
{
    /// <summary>Keeps a picture and returns its key. Keys must be unique per upload (a GUID or the content's hash), never made from campaign text.</summary>
    /// <param name="upload">The picture.</param>
    /// <param name="cancellationToken">Cancels the upload.</param>
    /// <returns>The key, at most 200 characters of letters, digits and <c>/ _ - .</c>.</returns>
    Task<string> SaveAsync(PushImageUpload upload, CancellationToken cancellationToken);

    /// <summary>The https address phones and browsers download the picture from.</summary>
    /// <param name="key">The key <see cref="SaveAsync"/> returned.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>An absolute https address.</returns>
    Task<Uri> GetUrlAsync(string key, CancellationToken cancellationToken);
}

/// <summary>A picture's bytes with what is known about them.</summary>
/// <param name="Content">The bytes.</param>
/// <param name="ContentType">"image/jpeg", "image/png" or "image/webp".</param>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
public sealed record PushImageFile(byte[] Content, string ContentType, int Width, int Height);

/// <summary>
/// Optional server-side picture processing for uploads (resize, re-encode), for example the
/// Hexta.PushCampaigns.Images.SkiaSharp package. Without one, uploads are only checked; with one, every upload is
/// processed and then checked again.
/// </summary>
public interface IPushImageProcessor
{
    /// <summary>
    /// Processes an uploaded picture, normally to exactly <see cref="ImageOptions.TargetWidth"/> ×
    /// <see cref="ImageOptions.TargetHeight"/> within <see cref="ImageOptions.MaxBytes"/>.
    /// </summary>
    /// <param name="image">The upload, its type and size already read from its header.</param>
    /// <param name="options">The picture limits.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The processed picture.</returns>
    /// <exception cref="CampaignValidationException">The picture can't be read or processed.</exception>
    Task<PushImageFile> ProcessAsync(PushImageFile image, ImageOptions options, CancellationToken cancellationToken);
}

/// <summary>The rules for picture keys an <see cref="IPushImageStore"/> gives.</summary>
public static class PushImageKeys
{
    /// <summary>
    /// True for a key campaigns accept: 1 to 200 characters of letters, digits and <c>/ _ - .</c>, not starting with
    /// "/" and without "..".
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns>True when it is allowed.</returns>
    public static bool IsValid(string? key) => key is not null && Internal.CampaignRules.IsImageKey(key);
}
