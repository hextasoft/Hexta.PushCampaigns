namespace Hexta.PushCampaigns;

/// <summary>The outcome of a send for one recipient: a device token, a topic or a condition.</summary>
public sealed class PushDelivery
{
    private PushDelivery(string recipient, string? messageId, PushError? error)
    {
        Recipient = recipient;
        MessageId = messageId;
        Error = error;
    }

    /// <summary>Creates a successful delivery. For providers and tests.</summary>
    /// <param name="recipient">The device token, topic name or condition.</param>
    /// <param name="messageId">The provider's message id, if it returned one.</param>
    /// <exception cref="ArgumentNullException"><paramref name="recipient"/> is null.</exception>
    public static PushDelivery Success(string recipient, string? messageId)
    {
        ArgumentNullException.ThrowIfNull(recipient);
        return new PushDelivery(recipient, messageId, error: null);
    }

    /// <summary>Creates a failed delivery. For providers and tests.</summary>
    /// <param name="recipient">The device token, topic name or condition.</param>
    /// <param name="error">What went wrong.</param>
    /// <exception cref="ArgumentNullException"><paramref name="recipient"/> or <paramref name="error"/> is null.</exception>
    public static PushDelivery Failure(string recipient, PushError error)
    {
        ArgumentNullException.ThrowIfNull(recipient);
        ArgumentNullException.ThrowIfNull(error);
        return new PushDelivery(recipient, messageId: null, error);
    }

    /// <summary>
    /// The device token, topic name or condition this outcome is for, so the caller can update its records.
    /// Not included in <see cref="ToString"/>.
    /// </summary>
    public string Recipient { get; }

    /// <summary>True when the provider accepted the message for this recipient.</summary>
    public bool Succeeded => Error is null;

    /// <summary>The provider's message id on success, if it returned one.</summary>
    public string? MessageId { get; }

    /// <summary>What went wrong, when <see cref="Succeeded"/> is false.</summary>
    public PushError? Error { get; }

    /// <summary>True only when the token is no longer registered (<see cref="PushErrorCategory.TokenNotRegistered"/>): delete it.</summary>
    public bool ShouldRemoveToken => Error?.Category == PushErrorCategory.TokenNotRegistered;

    /// <summary>Returns "Succeeded" or "Failed: category". The recipient is never included.</summary>
    public override string ToString() => Error is null ? "Succeeded" : $"Failed: {Error.Category}";
}

/// <summary>The result of sending one notification.</summary>
public sealed class PushSendResult
{
    private PushSendResult(string provider, IReadOnlyList<PushDelivery> deliveries, PushError? rejection)
    {
        Provider = provider;
        Deliveries = deliveries;

        foreach (var delivery in deliveries)
        {
            if (delivery.Succeeded)
            {
                SucceededCount++;
            }
            else
            {
                FailedCount++;
                Error ??= delivery.Error;
            }
        }

        if (rejection is not null)
        {
            Error = rejection;
        }

        Succeeded = rejection is null && FailedCount == 0;
    }

    /// <summary>Creates a result from per-recipient outcomes; the counts are computed. For providers and tests.</summary>
    /// <param name="provider">The provider's name.</param>
    /// <param name="deliveries">One outcome per recipient.</param>
    /// <exception cref="ArgumentNullException">An argument or one of the deliveries is null.</exception>
    public static PushSendResult Create(string provider, IReadOnlyList<PushDelivery> deliveries)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(deliveries);
        foreach (var delivery in deliveries)
        {
            ArgumentNullException.ThrowIfNull(delivery, nameof(deliveries));
        }

        return new PushSendResult(provider, deliveries, rejection: null);
    }

    /// <summary>Creates a result for a notification rejected before sending (invalid, or not supported).</summary>
    /// <param name="provider">The provider's name.</param>
    /// <param name="error">Why it was rejected.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PushSendResult Rejected(string provider, PushError error)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(error);
        return new PushSendResult(provider, [], error);
    }

    /// <summary>The name of the provider that handled the send, for example "Firebase".</summary>
    public string Provider { get; }

    /// <summary>
    /// One outcome per recipient, in input order (duplicate tokens appear once). Empty when the notification was
    /// rejected before sending; see <see cref="Error"/>.
    /// </summary>
    public IReadOnlyList<PushDelivery> Deliveries { get; }

    /// <summary>Recipients the provider accepted.</summary>
    public int SucceededCount { get; }

    /// <summary>Recipients that failed.</summary>
    public int FailedCount { get; }

    /// <summary>True when the notification was sent and every recipient succeeded.</summary>
    public bool Succeeded { get; }

    /// <summary>True when some recipients succeeded and some failed.</summary>
    public bool IsPartialFailure => SucceededCount > 0 && FailedCount > 0;

    /// <summary>
    /// Why the notification was rejected before sending, or otherwise the first recipient's error, if any.
    /// Convenient for single-device sends; for lists, read <see cref="Deliveries"/>.
    /// </summary>
    public PushError? Error { get; }

    /// <summary>Returns a summary with counts. Recipients are never included.</summary>
    public override string ToString() => Error is not null && Deliveries.Count == 0
        ? $"Rejected by {Provider}: {Error.Category}"
        : $"{Provider}: {SucceededCount} succeeded, {FailedCount} failed";
}

/// <summary>The result of <see cref="IPushNotificationService.SendBatchAsync"/>.</summary>
public sealed class PushBatchResult
{
    private PushBatchResult(IReadOnlyList<PushSendResult> results)
    {
        Results = results;
        foreach (var result in results)
        {
            if (result.Succeeded)
            {
                SucceededCount++;
            }
            else
            {
                FailedCount++;
            }
        }
    }

    /// <summary>Creates a batch result; the counts are computed. For tests.</summary>
    /// <param name="results">One result per notification, in input order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="results"/> or one of its items is null.</exception>
    public static PushBatchResult Create(IReadOnlyList<PushSendResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        foreach (var result in results)
        {
            ArgumentNullException.ThrowIfNull(result, nameof(results));
        }

        return new PushBatchResult(results);
    }

    /// <summary>One result per notification, in input order.</summary>
    public IReadOnlyList<PushSendResult> Results { get; }

    /// <summary>Notifications that were sent and succeeded for every recipient.</summary>
    public int SucceededCount { get; }

    /// <summary>Notifications that were rejected or failed for at least one recipient.</summary>
    public int FailedCount { get; }

    /// <summary>True when every notification succeeded for every recipient.</summary>
    public bool Succeeded => FailedCount == 0;

    /// <summary>Returns a summary with counts.</summary>
    public override string ToString() => $"{SucceededCount} succeeded, {FailedCount} failed";
}
