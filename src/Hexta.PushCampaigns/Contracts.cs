namespace Hexta.PushCampaigns;

/// <summary>
/// Sends push notifications through the registered provider. Thread-safe; registered as a singleton.
/// </summary>
public interface IPushNotificationService
{
    /// <summary>
    /// Sends one notification to its target: one device, many devices, a topic or a condition.
    /// Validation failures and provider errors are returned in the result, not thrown.
    /// </summary>
    /// <param name="notification">The notification to send.</param>
    /// <param name="cancellationToken">Stops the send, including any wait before a retry.</param>
    /// <returns>One outcome per recipient, or the reason the notification was rejected.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="notification"/> is null.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<PushSendResult> SendAsync(PushNotification notification, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends several different notifications with bounded concurrency. One failing notification never stops the others.
    /// </summary>
    /// <param name="notifications">The notifications to send.</param>
    /// <param name="cancellationToken">Stops the batch, including any wait before a retry.</param>
    /// <returns>One result per notification, in input order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="notifications"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// An item is null, or there are more than <see cref="PushCampaignsOptions.MaxNotificationsPerBatch"/> items.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<PushBatchResult> SendBatchAsync(
        IReadOnlyList<PushNotification> notifications,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Implemented by provider packages (for example Firebase Cloud Messaging). Registered as a singleton; must be thread-safe.
/// </summary>
/// <remarks>
/// The service validates, removes duplicate tokens, splits lists into chunks, limits concurrency and retries.
/// A provider only maps the notification to its own format, sends it, and maps the outcome back.
/// </remarks>
public interface IPushNotificationProvider
{
    /// <summary>A short provider name for results, logs and metrics, for example "Firebase".</summary>
    string Name { get; }

    /// <summary>The kinds of target this provider can send to.</summary>
    PushProviderCapabilities Capabilities { get; }

    /// <summary>The most device tokens accepted in one <see cref="SendAsync"/> call (Firebase: 500).</summary>
    int MaxDevicesPerRequest { get; }

    /// <summary>
    /// Sends a notification that has already been validated.
    /// </summary>
    /// <param name="notification">
    /// The notification. Its target is a <see cref="DeviceTarget"/>, a <see cref="DeviceListTarget"/> with at most
    /// <see cref="MaxDevicesPerRequest"/> distinct tokens, a <see cref="TopicTarget"/> or a <see cref="ConditionTarget"/>,
    /// as allowed by <see cref="Capabilities"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>
    /// Exactly one delivery per recipient, in the same order as the tokens (one for a device, topic or condition).
    /// Provider errors are returned as failed deliveries, not thrown.
    /// </returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<IReadOnlyList<PushDelivery>> SendAsync(PushNotification notification, CancellationToken cancellationToken);
}

/// <summary>The kinds of target a provider can send to.</summary>
[Flags]
public enum PushProviderCapabilities
{
    /// <summary>No targets.</summary>
    None = 0,

    /// <summary>One device per call (<see cref="DeviceTarget"/>).</summary>
    Devices = 1,

    /// <summary>Many devices per call (<see cref="DeviceListTarget"/>). Without it, lists are sent one device at a time.</summary>
    DeviceLists = 2,

    /// <summary>Topics (<see cref="TopicTarget"/>).</summary>
    Topics = 4,

    /// <summary>Topic conditions (<see cref="ConditionTarget"/>).</summary>
    Conditions = 8,
}

/// <summary>
/// An extra validation rule run before every send. Providers register their limits this way, and applications
/// can add their own. Registered as a singleton; must be thread-safe and fast (no I/O).
/// </summary>
public interface IPushNotificationValidator
{
    /// <summary>Checks a notification.</summary>
    /// <param name="notification">The notification about to be sent.</param>
    /// <returns>Null when valid; otherwise the problem, usually with category <see cref="PushErrorCategory.InvalidRequest"/>.</returns>
    PushError? Validate(PushNotification notification);
}
