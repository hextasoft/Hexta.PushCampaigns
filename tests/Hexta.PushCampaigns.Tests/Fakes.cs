using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hexta.PushCampaigns.Tests;

/// <summary>
/// An in-memory provider. By default every recipient succeeds; tests replace <see cref="Handler"/> to script failures,
/// delays or exceptions. Records every call and the highest number of calls running at once.
/// </summary>
internal sealed class FakeProvider : IPushNotificationProvider
{
    private int _inFlight;
    private int _maxInFlight;
    private int _callCount;

    public string Name => "Fake";

    public PushProviderCapabilities Capabilities { get; set; } =
        PushProviderCapabilities.Devices | PushProviderCapabilities.DeviceLists |
        PushProviderCapabilities.Topics | PushProviderCapabilities.Conditions;

    public int MaxDevicesPerRequest { get; set; } = 500;

    /// <summary>(notification, 1-based call number, token) → deliveries.</summary>
    public Func<PushNotification, int, CancellationToken, Task<IReadOnlyList<PushDelivery>>>? Handler { get; set; }

    public ConcurrentQueue<PushNotification> Calls { get; } = new();

    public int CallCount => Volatile.Read(ref _callCount);

    public int MaxInFlight => Volatile.Read(ref _maxInFlight);

    public async Task<IReadOnlyList<PushDelivery>> SendAsync(PushNotification notification, CancellationToken cancellationToken)
    {
        var callNumber = Interlocked.Increment(ref _callCount);
        Calls.Enqueue(notification);
        var inFlight = Interlocked.Increment(ref _inFlight);
        InterlockedMax(ref _maxInFlight, inFlight);
        try
        {
            return Handler is null
                ? SucceedAll(notification)
                : await Handler(notification, callNumber, cancellationToken);
        }
        finally
        {
            Interlocked.Decrement(ref _inFlight);
        }
    }

    public static IReadOnlyList<string> RecipientsOf(PushNotification notification) => notification.Target switch
    {
        DeviceTarget device => [device.Token],
        DeviceListTarget list => list.Tokens,
        TopicTarget topic => [topic.Name],
        ConditionTarget condition => [condition.Expression],
        _ => throw new InvalidOperationException("Unknown target."),
    };

    public static IReadOnlyList<PushDelivery> SucceedAll(PushNotification notification) =>
        RecipientsOf(notification).Select(recipient => PushDelivery.Success(recipient, "message-" + recipient)).ToList();

    public static IReadOnlyList<PushDelivery> Map(PushNotification notification, Func<string, PushDelivery> map) =>
        RecipientsOf(notification).Select(map).ToList();

    private static void InterlockedMax(ref int target, int value)
    {
        var current = Volatile.Read(ref target);
        while (value > current)
        {
            var previous = Interlocked.CompareExchange(ref target, value, current);
            if (previous == current)
            {
                return;
            }

            current = previous;
        }
    }
}

/// <summary>Captures log entries so tests can check what is (and is not) logged.</summary>
internal sealed class CapturingLoggerFactory : ILoggerFactory, ILogger
{
    public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => this;

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Enqueue((logLevel, formatter(state, exception)));
}

/// <summary>Builds a container with the core and a <see cref="FakeProvider"/>.</summary>
internal static class TestServices
{
    public static ServiceProvider Build(
        FakeProvider provider,
        Action<PushCampaignsOptions>? configure = null,
        ILoggerFactory? loggerFactory = null,
        Action<PushCampaignsBuilder>? extra = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(loggerFactory ?? new CapturingLoggerFactory());
        services.AddSingleton(provider);
        var builder = services.AddPushCampaigns(options =>
        {
            // Fast retries so tests don't wait; individual tests override.
            options.Retry.BaseDelay = TimeSpan.FromMilliseconds(1);
            options.Retry.MaxRetryDelay = TimeSpan.FromSeconds(1);
            configure?.Invoke(options);
        });
        builder.AddProvider<FakeProvider>();
        extra?.Invoke(builder);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    public static IPushNotificationService Service(
        FakeProvider provider,
        Action<PushCampaignsOptions>? configure = null,
        ILoggerFactory? loggerFactory = null,
        Action<PushCampaignsBuilder>? extra = null) =>
        Build(provider, configure, loggerFactory, extra).GetRequiredService<IPushNotificationService>();

    public static IReadOnlyList<string> Tokens(int count, string prefix = "token-") =>
        Enumerable.Range(0, count).Select(index => prefix + index.ToString("D5", System.Globalization.CultureInfo.InvariantCulture)).ToList();
}
