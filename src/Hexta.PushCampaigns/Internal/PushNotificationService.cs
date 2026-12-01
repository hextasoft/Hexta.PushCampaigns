using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Internal;

/// <summary>
/// Validates, routes each recipient to its provider (ADR 0015), plans (de-duplicates and chunks), sends with bounded
/// concurrency, and retries temporary failures. Singleton: holds no per-call state; everything for a call lives in locals.
/// </summary>
internal sealed class PushNotificationService : IPushNotificationService
{
    /// <summary>The provider name in results and metrics when no recipient reached a registered provider.</summary>
    private const string NoProvider = "none";

    private readonly ProviderRoute[] _routes;
    private readonly ProviderRoute _defaultRoute;
    private readonly string _label;
    private readonly PushError _unknownProvider;
    private readonly IPushNotificationValidator[] _validators;
    private readonly PushCampaignsOptions _options;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;
    private readonly PushDiagnostics _diagnostics;

    public PushNotificationService(
        IOptions<PushCampaignsOptions> options,
        IEnumerable<IPushNotificationProvider> providers,
        IEnumerable<IPushNotificationValidator> validators,
        IEnumerable<ProviderValidator> providerValidators,
        ILoggerFactory loggerFactory,
        TimeProvider timeProvider,
        PushDiagnostics diagnostics)
    {
        // Reading Value runs the options validator first, which explains a missing provider, a missing default provider
        // or clashing provider names clearly.
        _options = options.Value;

        var scoped = providerValidators.ToArray();
        _routes = providers
            .Select(provider => new ProviderRoute(
                provider,
                scoped.Where(x => x.ProviderType.IsInstanceOfType(provider)).Select(x => x.Validator).ToArray()))
            .ToArray();
        _defaultRoute = string.IsNullOrWhiteSpace(_options.DefaultProvider)
            ? _routes[0]
            : FindRoute(_options.DefaultProvider) ?? throw new InvalidOperationException("The default push provider is not registered.");
        _label = string.Join(", ", _routes.Select(x => x.Name));
        _unknownProvider = new PushError(
            PushErrorCategory.NotSupported,
            $"The recipient names a push provider that is not registered (registered: {_label}). Nothing was sent to it.");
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
        using var activity = PushDiagnostics.StartSend("push.send_batch", _label, "batch");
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
        // The providers this batch actually reached (with several registered, often just one of them).
        var reached = string.Join(", ", results
            .SelectMany(x => x.Provider.Split(", ", StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase));
        Log.BatchCompleted(
            _logger, reached.Length == 0 ? _label : reached, results.Length, batch.SucceededCount, batch.FailedCount,
            (long)_timeProvider.GetElapsedTime(started).TotalMilliseconds);
        return batch;
    }

    /// <summary>
    /// Sends through one provider when every recipient goes to the same one (always the case with a single provider,
    /// so that path is unchanged); otherwise splits the recipients by provider.
    /// </summary>
    private Task<PushSendResult> SendOneAsync(
        PushNotification notification, SemaphoreSlim limiter, CancellationToken cancellationToken)
    {
        switch (notification.Target)
        {
            case DeviceTarget device:
                return FindRoute(device.Provider) is { } deviceRoute
                    ? SendThroughAsync(deviceRoute, notification, limiter, cancellationToken)
                    : SendRoutedAsync(notification, [device.Token], [device.Provider], limiter, cancellationToken);

            case DeviceListTarget { Providers: { } providers } list:
                return SingleRoute(providers) is { } listRoute
                    ? SendThroughAsync(listRoute, notification, limiter, cancellationToken)
                    : SendRoutedAsync(notification, list.Tokens, providers, limiter, cancellationToken);

            default:
                return SendThroughAsync(_defaultRoute, notification, limiter, cancellationToken);
        }
    }

    /// <summary>The route every entry resolves to, or null when they go to different providers or one is unknown.</summary>
    private ProviderRoute? SingleRoute(IReadOnlyList<string?> providers)
    {
        ProviderRoute? only = null;
        foreach (var provider in providers)
        {
            var route = FindRoute(provider);
            if (route is null || (only is not null && !ReferenceEquals(route, only)))
            {
                return null;
            }

            only = route;
        }

        return only ?? _defaultRoute;
    }

    private ProviderRoute? FindRoute(string? name)
    {
        if (name is null)
        {
            return _defaultRoute;
        }

        foreach (var route in _routes)
        {
            if (string.Equals(route.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return route;
            }
        }

        return null;
    }

    private async Task<PushSendResult> SendThroughAsync(
        ProviderRoute route, PushNotification notification, SemaphoreSlim limiter, CancellationToken cancellationToken)
    {
        var started = _timeProvider.GetTimestamp();
        var targetKind = notification.Target.Kind;
        using var activity = PushDiagnostics.StartSend("push.send", route.Name, targetKind);

        var rejection = CheckCapability(route, notification.Target) ?? Validate(notification) ?? ValidateFor(route, notification);
        if (rejection is not null)
        {
            Log.SendRejected(_logger, targetKind, rejection.Category);
            activity?.SetStatus(ActivityStatusCode.Error, rejection.Category.ToString());
            return PushSendResult.Rejected(route.Name, rejection);
        }

        var plan = Plan(route, notification);
        await RunUnitsAsync(plan, limiter, cancellationToken).ConfigureAwait(false);

        var result = PushSendResult.Create(route.Name, Array.ConvertAll(plan.Deliveries, delivery => delivery!));
        var elapsed = _timeProvider.GetElapsedTime(started);
        Report(result, targetKind, elapsed, activity);
        _diagnostics.RecordSend(route.Name, result, elapsed);
        return result;
    }

    /// <summary>
    /// Sends one notification whose recipients go to different providers, or name one that is not registered (ADR 0015).
    /// Shared rules reject the whole notification; a provider's own rules or capabilities fail only its recipients.
    /// </summary>
    private async Task<PushSendResult> SendRoutedAsync(
        PushNotification notification,
        IReadOnlyList<string> tokens,
        IReadOnlyList<string?> providers,
        SemaphoreSlim limiter,
        CancellationToken cancellationToken)
    {
        var started = _timeProvider.GetTimestamp();
        var targetKind = notification.Target.Kind;
        var routeOf = new ProviderRoute?[tokens.Count];
        for (var index = 0; index < routeOf.Length; index++)
        {
            routeOf[index] = FindRoute(providers[index]);
        }

        var label = Label(routeOf);
        using var activity = PushDiagnostics.StartSend("push.send", label, targetKind);

        var rejection = Validate(notification);
        if (rejection is not null)
        {
            Log.SendRejected(_logger, targetKind, rejection.Category);
            activity?.SetStatus(ActivityStatusCode.Error, rejection.Category.ToString());
            return PushSendResult.Rejected(label, rejection);
        }

        var plan = PlanRouted(notification, tokens, routeOf, out var slotRoutes);
        await RunUnitsAsync(plan, limiter, cancellationToken).ConfigureAwait(false);

        var deliveries = Array.ConvertAll(plan.Deliveries, delivery => delivery!);
        var result = PushSendResult.Create(label, deliveries);
        var elapsed = _timeProvider.GetElapsedTime(started);
        Report(result, targetKind, elapsed, activity);

        _diagnostics.RecordDuration(label, elapsed);
        var byProvider = deliveries
            .Select((delivery, slot) => (Delivery: delivery, Provider: slotRoutes[slot]?.Name ?? NoProvider))
            .GroupBy(x => x.Provider, x => x.Delivery, StringComparer.Ordinal);
        foreach (var group in byProvider)
        {
            _diagnostics.RecordDeliveries(group.Key, group);
        }

        return result;
    }

    /// <summary>The providers a routed send reaches, in order of first appearance; "none" when it reaches none.</summary>
    private static string Label(ProviderRoute?[] routeOf)
    {
        var names = routeOf.OfType<ProviderRoute>().Select(x => x.Name).Distinct(StringComparer.Ordinal).ToList();
        return names.Count == 0 ? NoProvider : string.Join(", ", names);
    }

    private static PushError? CheckCapability(ProviderRoute route, PushTarget target)
    {
        var capabilities = route.Provider.Capabilities;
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
            : new PushError(PushErrorCategory.NotSupported, $"The {route.Name} provider cannot send to a {target.Kind} target.");
    }

    /// <summary>The provider-neutral rules and the application's validators, which apply whichever provider sends.</summary>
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

    /// <summary>The rules a provider package registered for its own limits.</summary>
    private static PushError? ValidateFor(ProviderRoute route, PushNotification notification)
    {
        foreach (var validator in route.Validators)
        {
            var error = validator.Validate(notification);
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
    private SendPlan Plan(ProviderRoute route, PushNotification notification)
    {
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

                    var single = route.Provider.Capabilities.HasFlag(PushProviderCapabilities.Devices)
                        ? notification
                        : notification with { Target = PushTarget.Devices([device.Token]) };
                    return new SendPlan(deliveries, [new SendUnit(route, single, [0], [device.Token])]);
                }

            case DeviceListTarget list:
                return PlanList(route, notification, list);

            case TopicTarget topic:
                return new SendPlan(new PushDelivery?[1], [new SendUnit(route, notification, [0], [topic.Name])]);

            case ConditionTarget condition:
                return new SendPlan(new PushDelivery?[1], [new SendUnit(route, notification, [0], [condition.Expression])]);

            default:
                throw new InvalidOperationException("Unknown target type.");
        }
    }

    private SendPlan PlanList(ProviderRoute route, PushNotification notification, DeviceListTarget list)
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

        var units = new List<SendUnit>();
        AddChunks(units, route, notification, validSlots, validTokens);
        return new SendPlan(deliveries.ToArray(), units);
    }

    /// <summary>
    /// Plans a list whose tokens go to different providers. Deliveries keep the input order (a token listed twice for the
    /// same provider appears once); each provider's tokens are checked against its capabilities and rules, then chunked
    /// by its own maximum.
    /// </summary>
    private SendPlan PlanRouted(
        PushNotification notification,
        IReadOnlyList<string> tokens,
        ProviderRoute?[] routeOf,
        out ProviderRoute?[] slotRoutes)
    {
        var seen = new HashSet<(ProviderRoute Route, string Token)>();
        var deliveries = new List<PushDelivery?>(tokens.Count);
        var routes = new List<ProviderRoute?>(tokens.Count);
        var groups = new List<RouteGroup>();

        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            var route = routeOf[index];
            var tokenError = NotificationValidator.TokenRules.Check(token);
            if (tokenError is not null || route is null)
            {
                deliveries.Add(PushDelivery.Failure(token ?? string.Empty, tokenError ?? _unknownProvider));
                routes.Add(route);
                continue;
            }

            if (!seen.Add((route, token)))
            {
                continue;
            }

            var group = groups.Find(x => ReferenceEquals(x.Route, route));
            if (group is null)
            {
                group = new RouteGroup(route);
                groups.Add(group);
            }

            group.Slots.Add(deliveries.Count);
            group.Tokens.Add(token);
            deliveries.Add(null);
            routes.Add(route);
        }

        var planned = deliveries.ToArray();
        var units = new List<SendUnit>();
        foreach (var group in groups)
        {
            var groupNotification = notification with { Target = PushTarget.Devices(group.Tokens.ToArray()) };
            var rejection = CheckCapability(group.Route, groupNotification.Target) ?? ValidateFor(group.Route, groupNotification);
            if (rejection is not null)
            {
                Log.RecipientsRejected(_logger, group.Tokens.Count, group.Route.Name, rejection.Category);
                for (var index = 0; index < group.Slots.Count; index++)
                {
                    planned[group.Slots[index]] = PushDelivery.Failure(group.Tokens[index], rejection);
                }

                continue;
            }

            AddChunks(units, group.Route, notification, group.Slots, group.Tokens);
        }

        slotRoutes = routes.ToArray();
        return new SendPlan(planned, units);
    }

    /// <summary>Splits one provider's distinct valid tokens into provider calls of at most its chunk size.</summary>
    private void AddChunks(
        List<SendUnit> units, ProviderRoute route, PushNotification notification, List<int> slots, List<string> tokens)
    {
        var listsSupported = route.Provider.Capabilities.HasFlag(PushProviderCapabilities.DeviceLists);
        var chunkSize = listsSupported
            ? Math.Clamp(Math.Min(_options.ChunkSize, route.Provider.MaxDevicesPerRequest), 1, int.MaxValue)
            : 1;
        for (var start = 0; start < tokens.Count; start += chunkSize)
        {
            var count = Math.Min(chunkSize, tokens.Count - start);
            var chunkTokens = tokens.GetRange(start, count).ToArray();
            var chunkSlots = slots.GetRange(start, count).ToArray();
            var target = listsSupported ? (PushTarget)PushTarget.Devices(chunkTokens) : PushTarget.Device(chunkTokens[0]);
            units.Add(new SendUnit(route, notification with { Target = target }, chunkSlots, chunkTokens));
        }
    }

    private Task RunUnitsAsync(SendPlan plan, SemaphoreSlim limiter, CancellationToken cancellationToken) =>
        RunBoundedAsync(
            plan.Units.Count,
            _options.MaxConcurrency,
            (index, token) => SendUnitAsync(plan.Units[index], plan.Deliveries, limiter, token),
            cancellationToken);

    /// <summary>Sends one provider call's worth of recipients, retrying only those whose failure is temporary.</summary>
    private async Task SendUnitAsync(
        SendUnit unit, PushDelivery?[] deliveries, SemaphoreSlim limiter, CancellationToken cancellationToken)
    {
        var route = unit.Route;
        var notification = unit.Notification;
        var slots = unit.Slots;
        var recipients = unit.Recipients;

        for (var retry = 0; ; retry++)
        {
            var outcomes = await AttemptAsync(route, notification, recipients, limiter, cancellationToken).ConfigureAwait(false);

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
                Log.RetryAfterTooLong(_logger, waitTooLong, route.Name, (long)longestRequestedWait.TotalMilliseconds);
            }

            if (retrySlots.Count == 0 || retry >= _options.Retry.MaxRetries)
            {
                return;
            }

            var delay = requestedWait ?? Backoff(retry);
            Log.RetryScheduled(_logger, retrySlots.Count, route.Name, retry + 1, _options.Retry.MaxRetries, (long)delay.TotalMilliseconds);
            _diagnostics.RecordRetry(route.Name, retrySlots.Count);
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
        ProviderRoute route, PushNotification notification, string[] recipients, SemaphoreSlim limiter, CancellationToken cancellationToken)
    {
        await limiter.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeout = new CancellationTokenSource(_options.AttemptTimeout, _timeProvider);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

            IReadOnlyList<PushDelivery> outcomes;
            try
            {
                outcomes = await route.Provider.SendAsync(notification, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                Log.AttemptTimedOut(_logger, route.Name, (long)_options.AttemptTimeout.TotalMilliseconds);
                var timedOut = new PushError(PushErrorCategory.Timeout, "The provider did not answer in time. The message may still have been delivered.");
                return Array.ConvertAll(recipients, recipient => PushDelivery.Failure(recipient, timedOut));
            }

            if (outcomes is null || outcomes.Count != recipients.Length)
            {
                throw new InvalidOperationException(
                    $"The {route.Name} provider returned {outcomes?.Count ?? 0} results for {recipients.Length} recipients. " +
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

    /// <summary>Logs the outcome and tags the activity. The caller records metrics, per provider.</summary>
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
                Log.SendHadFailures(_logger, result.Provider, targetKind, result.FailedCount, recipients, categories);
            }
        }

        Log.SendCompleted(
            _logger, result.Provider, targetKind, recipients, result.SucceededCount, result.FailedCount,
            (long)elapsed.TotalMilliseconds);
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

    /// <summary>A registered provider and the validators that belong to it. Compared by reference.</summary>
    private sealed class ProviderRoute(IPushNotificationProvider provider, IPushNotificationValidator[] validators)
    {
        public IPushNotificationProvider Provider { get; } = provider;

        public IPushNotificationValidator[] Validators { get; } = validators;

        public string Name => Provider.Name;
    }

    /// <summary>One provider's share of a routed list: where each token's delivery goes, and the token.</summary>
    private sealed class RouteGroup(ProviderRoute route)
    {
        public ProviderRoute Route { get; } = route;

        public List<int> Slots { get; } = [];

        public List<string> Tokens { get; } = [];
    }

    private sealed record SendPlan(PushDelivery?[] Deliveries, IReadOnlyList<SendUnit> Units);

    private sealed record SendUnit(ProviderRoute Route, PushNotification Notification, int[] Slots, string[] Recipients);
}
