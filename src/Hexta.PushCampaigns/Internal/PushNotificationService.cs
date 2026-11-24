using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Internal;

/// <summary>
/// Validates, plans (de-duplicates and chunks), sends with bounded concurrency, and retries temporary failures.
/// Singleton: holds no per-call state; everything for a call lives in locals.
/// </summary>
internal sealed class PushNotificationService : IPushNotificationService
{
    private readonly IPushNotificationProvider _provider;
    private readonly IPushNotificationValidator[] _validators;
    private readonly PushCampaignsOptions _options;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;
    private readonly PushDiagnostics _diagnostics;

    public PushNotificationService(
        IOptions<PushCampaignsOptions> options,
        IEnumerable<IPushNotificationProvider> providers,
        IEnumerable<IPushNotificationValidator> validators,
        ILoggerFactory loggerFactory,
        TimeProvider timeProvider,
        PushDiagnostics diagnostics)
    {
        // Reading Value runs the options validator first, which explains a missing or duplicate provider clearly.
        _options = options.Value;
        _provider = providers.First();
        _validators = validators.ToArray();
        _logger = loggerFactory.CreateLogger(PushDiagnostics.Name);
        _timeProvider = timeProvider;
        _diagnostics = diagnostics;
    }

    public async Task<PushSendResult> SendAsync(PushNotification notification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);
        cancellationToken.ThrowIfCancellationRequested();

        using var limiter = new SemaphoreSlim(_options.MaxConcurrency);
        return await SendOneAsync(notification, limiter, cancellationToken).ConfigureAwait(false);
    }

    public async Task<PushBatchResult> SendBatchAsync(
        IReadOnlyList<PushNotification> notifications,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notifications);
        if (notifications.Count > _options.MaxNotificationsPerBatch)
        {
            throw new ArgumentException(
                $"The batch has {notifications.Count} notifications; the most allowed is {_options.MaxNotificationsPerBatch} (MaxNotificationsPerBatch).",
                nameof(notifications));
        }

        for (var index = 0; index < notifications.Count; index++)
        {
            if (notifications[index] is null)
            {
                throw new ArgumentException($"The notification at index {index} is null.", nameof(notifications));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        var started = _timeProvider.GetTimestamp();
        using var activity = PushDiagnostics.StartSend("push.send_batch", _provider.Name, "batch");
        using var limiter = new SemaphoreSlim(_options.MaxConcurrency);
        var results = new PushSendResult[notifications.Count];

        await RunBoundedAsync(
            notifications.Count,
            _options.MaxConcurrency,
            async (index, token) => results[index] = await SendOneAsync(notifications[index], limiter, token).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

        var batch = PushBatchResult.Create(results);
        activity?.SetTag("push.notifications", results.Length);
        activity?.SetTag("push.failed", batch.FailedCount);
        Log.BatchCompleted(
            _logger, _provider.Name, results.Length, batch.SucceededCount, batch.FailedCount,
            (long)_timeProvider.GetElapsedTime(started).TotalMilliseconds);
        return batch;
    }

    private async Task<PushSendResult> SendOneAsync(
        PushNotification notification, SemaphoreSlim limiter, CancellationToken cancellationToken)
    {
        var started = _timeProvider.GetTimestamp();
        var targetKind = notification.Target.Kind;
        using var activity = PushDiagnostics.StartSend("push.send", _provider.Name, targetKind);

        var rejection = CheckCapability(notification.Target) ?? Validate(notification);
        if (rejection is not null)
        {
            Log.SendRejected(_logger, targetKind, rejection.Category);
            activity?.SetStatus(ActivityStatusCode.Error, rejection.Category.ToString());
            return PushSendResult.Rejected(_provider.Name, rejection);
        }

        var plan = Plan(notification);
        await RunBoundedAsync(
            plan.Units.Count,
            _options.MaxConcurrency,
            (index, token) => SendUnitAsync(plan.Units[index], plan.Deliveries, limiter, token),
            cancellationToken).ConfigureAwait(false);

        var result = PushSendResult.Create(_provider.Name, Array.ConvertAll(plan.Deliveries, delivery => delivery!));
        var elapsed = _timeProvider.GetElapsedTime(started);
        Report(result, targetKind, elapsed, activity);
        return result;
    }

    private PushError? CheckCapability(PushTarget target)
    {
        var capabilities = _provider.Capabilities;
        var supported = target switch
        {
            DeviceTarget or DeviceListTarget =>
                (capabilities & (PushProviderCapabilities.Devices | PushProviderCapabilities.DeviceLists)) != 0,
            TopicTarget => capabilities.HasFlag(PushProviderCapabilities.Topics),
            ConditionTarget => capabilities.HasFlag(PushProviderCapabilities.Conditions),
            _ => false,
        };

        return supported
            ? null
            : new PushError(PushErrorCategory.NotSupported, $"The {_provider.Name} provider cannot send to a {target.Kind} target.");
    }

    private PushError? Validate(PushNotification notification)
    {
        var error = NotificationValidator.Validate(notification, _options);
        if (error is not null)
        {
            return error;
        }

        foreach (var validator in _validators)
        {
            error = validator.Validate(notification);
            if (error is not null)
            {
                return error;
            }
        }

        return null;
    }

    /// <summary>
    /// Works out the provider calls: one per device, topic or condition; for lists, distinct valid tokens split into
    /// chunks. Invalid tokens get their failed delivery here and are never sent.
    /// </summary>
    private SendPlan Plan(PushNotification notification)
    {
        var listsSupported = _provider.Capabilities.HasFlag(PushProviderCapabilities.DeviceLists);

        switch (notification.Target)
        {
            case DeviceTarget device:
                {
                    var deliveries = new PushDelivery?[1];
                    var tokenError = NotificationValidator.TokenRules.Check(device.Token);
                    if (tokenError is not null)
                    {
                        deliveries[0] = PushDelivery.Failure(device.Token, tokenError);
                        return new SendPlan(deliveries, []);
                    }

                    var single = _provider.Capabilities.HasFlag(PushProviderCapabilities.Devices)
                        ? notification
                        : notification with { Target = PushTarget.Devices([device.Token]) };
                    return new SendPlan(deliveries, [new SendUnit(single, [0], [device.Token])]);
                }

            case DeviceListTarget list:
                return PlanList(notification, list, listsSupported);

            case TopicTarget topic:
                return new SendPlan(new PushDelivery?[1], [new SendUnit(notification, [0], [topic.Name])]);

            case ConditionTarget condition:
                return new SendPlan(new PushDelivery?[1], [new SendUnit(notification, [0], [condition.Expression])]);

            default:
                throw new InvalidOperationException("Unknown target type.");
        }
    }

    private SendPlan PlanList(PushNotification notification, DeviceListTarget list, bool listsSupported)
    {
        var seen = new HashSet<string>(list.Tokens.Count, StringComparer.Ordinal);
        var deliveries = new List<PushDelivery?>(list.Tokens.Count);
        var validSlots = new List<int>(list.Tokens.Count);
        var validTokens = new List<string>(list.Tokens.Count);

        foreach (var token in list.Tokens)
        {
            var tokenError = NotificationValidator.TokenRules.Check(token);
            if (tokenError is not null)
            {
                deliveries.Add(PushDelivery.Failure(token ?? string.Empty, tokenError));
                continue;
            }

            if (!seen.Add(token))
            {
                continue;
            }

            validSlots.Add(deliveries.Count);
            validTokens.Add(token);
            deliveries.Add(null);
        }

        var chunkSize = listsSupported ? Math.Clamp(Math.Min(_options.ChunkSize, _provider.MaxDevicesPerRequest), 1, int.MaxValue) : 1;
        var units = new List<SendUnit>((validTokens.Count + chunkSize - 1) / chunkSize);
        for (var start = 0; start < validTokens.Count; start += chunkSize)
        {
            var count = Math.Min(chunkSize, validTokens.Count - start);
            var tokens = validTokens.GetRange(start, count).ToArray();
            var slots = validSlots.GetRange(start, count).ToArray();
            var target = listsSupported ? (PushTarget)PushTarget.Devices(tokens) : PushTarget.Device(tokens[0]);
            units.Add(new SendUnit(notification with { Target = target }, slots, tokens));
        }

        return new SendPlan(deliveries.ToArray(), units);
    }

    /// <summary>Sends one provider call's worth of recipients, retrying only those whose failure is temporary.</summary>
    private async Task SendUnitAsync(
        SendUnit unit, PushDelivery?[] deliveries, SemaphoreSlim limiter, CancellationToken cancellationToken)
    {
        var notification = unit.Notification;
        var slots = unit.Slots;
        var recipients = unit.Recipients;

        for (var retry = 0; ; retry++)
        {
            var outcomes = await AttemptAsync(notification, recipients, limiter, cancellationToken).ConfigureAwait(false);

            var retrySlots = new List<int>();
            var retryRecipients = new List<string>();
            TimeSpan? requestedWait = null;
            var waitTooLong = 0;
            TimeSpan longestRequestedWait = TimeSpan.Zero;

            for (var index = 0; index < outcomes.Count; index++)
            {
                var outcome = outcomes[index];
                deliveries[slots[index]] = outcome;
                if (outcome.Error is not { } error || !ShouldRetryInProcess(error))
                {
                    continue;
                }

                if (error.RetryAfter > _options.Retry.MaxRetryDelay)
                {
                    waitTooLong++;
                    longestRequestedWait = error.RetryAfter.Value > longestRequestedWait ? error.RetryAfter.Value : longestRequestedWait;
                    continue;
                }

                retrySlots.Add(slots[index]);
                retryRecipients.Add(recipients[index]);
                if (error.RetryAfter is { } wait && (requestedWait is null || wait > requestedWait))
                {
                    requestedWait = wait;
                }
            }

            if (waitTooLong > 0)
            {
                Log.RetryAfterTooLong(_logger, waitTooLong, _provider.Name, (long)longestRequestedWait.TotalMilliseconds);
            }

            if (retrySlots.Count == 0 || retry >= _options.Retry.MaxRetries)
            {
                return;
            }

            var delay = requestedWait ?? Backoff(retry);
            Log.RetryScheduled(_logger, retrySlots.Count, _provider.Name, retry + 1, _options.Retry.MaxRetries, (long)delay.TotalMilliseconds);
            _diagnostics.RecordRetry(_provider.Name, retrySlots.Count);
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, _timeProvider, cancellationToken).ConfigureAwait(false);
            }

            slots = retrySlots.ToArray();
            recipients = retryRecipients.ToArray();
            if (unit.Notification.Target is DeviceListTarget)
            {
                notification = unit.Notification with { Target = PushTarget.Devices(recipients) };
            }
        }
    }

    /// <summary>One provider call: waits for a concurrency slot, applies the per-attempt timeout, checks the answer.</summary>
    private async Task<IReadOnlyList<PushDelivery>> AttemptAsync(
        PushNotification notification, string[] recipients, SemaphoreSlim limiter, CancellationToken cancellationToken)
    {
        await limiter.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeout = new CancellationTokenSource(_options.AttemptTimeout, _timeProvider);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

            IReadOnlyList<PushDelivery> outcomes;
            try
            {
                outcomes = await _provider.SendAsync(notification, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                Log.AttemptTimedOut(_logger, _provider.Name, (long)_options.AttemptTimeout.TotalMilliseconds);
                var timedOut = new PushError(PushErrorCategory.Timeout, "The provider did not answer in time. The message may still have been delivered.");
                return Array.ConvertAll(recipients, recipient => PushDelivery.Failure(recipient, timedOut));
            }

            if (outcomes is null || outcomes.Count != recipients.Length)
            {
                throw new InvalidOperationException(
                    $"The {_provider.Name} provider returned {outcomes?.Count ?? 0} results for {recipients.Length} recipients. " +
                    "A provider must return exactly one delivery per recipient.");
            }

            return outcomes;
        }
        finally
        {
            limiter.Release();
        }
    }

    private bool ShouldRetryInProcess(PushError error) =>
        error.IsRetryable &&
        !error.ProviderRetried &&
        (error.Category != PushErrorCategory.Timeout || _options.Retry.RetryOnTimeout);

    /// <summary>Exponential backoff with full jitter: a random wait between zero and min(MaxRetryDelay, BaseDelay × 2^retry).</summary>
    private TimeSpan Backoff(int retry)
    {
        var ceilingTicks = Math.Min(
            _options.Retry.MaxRetryDelay.Ticks,
            _options.Retry.BaseDelay.Ticks * Math.Pow(2, retry));

        // Jitter spreads retries from many senders; it needs no cryptographic strength.
#pragma warning disable CA5394
        return TimeSpan.FromTicks((long)(ceilingTicks * Random.Shared.NextDouble()));
#pragma warning restore CA5394
    }

    private void Report(PushSendResult result, string targetKind, TimeSpan elapsed, Activity? activity)
    {
        var recipients = result.Deliveries.Count;
        activity?.SetTag("push.recipients", recipients);
        activity?.SetTag("push.failed", result.FailedCount);
        if (result.FailedCount > 0)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                var categories = string.Join(
                    ", ",
                    result.Deliveries
                        .Where(x => !x.Succeeded)
                        .GroupBy(x => x.Error!.Category)
                        .Select(x => $"{x.Key}: {x.Count()}"));
                Log.SendHadFailures(_logger, _provider.Name, targetKind, result.FailedCount, recipients, categories);
            }
        }

        Log.SendCompleted(
            _logger, _provider.Name, targetKind, recipients, result.SucceededCount, result.FailedCount,
            (long)elapsed.TotalMilliseconds);
        _diagnostics.RecordSend(_provider.Name, result, elapsed);
    }

    /// <summary>
    /// Runs <paramref name="count"/> items with at most <paramref name="maxWorkers"/> running at once. Workers pull
    /// the next index, so no more than <paramref name="maxWorkers"/> tasks exist however large the input. If one
    /// item throws, the others are cancelled and that exception is rethrown.
    /// </summary>
    internal static async Task RunBoundedAsync(
        int count, int maxWorkers, Func<int, CancellationToken, Task> body, CancellationToken cancellationToken)
    {
        if (count == 0)
        {
            return;
        }

        if (count == 1)
        {
            await body(0, cancellationToken).ConfigureAwait(false);
            return;
        }

        using var stopOthers = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var next = -1;

        async Task WorkAsync()
        {
            while (true)
            {
                var index = Interlocked.Increment(ref next);
                if (index >= count)
                {
                    return;
                }

                try
                {
                    await body(index, stopOthers.Token).ConfigureAwait(false);
                }
                catch
                {
                    await stopOthers.CancelAsync().ConfigureAwait(false);
                    throw;
                }
            }
        }

        var workers = new Task[Math.Min(maxWorkers, count)];
        for (var worker = 0; worker < workers.Length; worker++)
        {
            workers[worker] = WorkAsync();
        }

        await Task.WhenAll(workers).ConfigureAwait(false);
    }

    private sealed record SendPlan(PushDelivery?[] Deliveries, IReadOnlyList<SendUnit> Units);

    private sealed record SendUnit(PushNotification Notification, int[] Slots, string[] Recipients);
}
