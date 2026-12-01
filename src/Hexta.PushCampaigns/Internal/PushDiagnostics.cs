using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Hexta.PushCampaigns.Internal;

/// <summary>
/// Tracing and metrics, both from the base class library so OpenTelemetry stays optional for consumers.
/// Listen with <c>AddSource("Hexta.PushCampaigns")</c> and <c>AddMeter("Hexta.PushCampaigns")</c>.
/// </summary>
internal sealed class PushDiagnostics
{
    public const string Name = "Hexta.PushCampaigns";

    // ActivitySource holds no per-request state; one per process is the documented pattern.
    private static readonly ActivitySource Source = new(Name);

    private readonly Counter<long>? _deliveries;
    private readonly Counter<long>? _retries;
    private readonly Histogram<double>? _duration;

    /// <summary>Creates the instruments when the container provides an <see cref="IMeterFactory"/>, which owns and disposes the meter.</summary>
    public PushDiagnostics(IMeterFactory? meterFactory = null)
    {
        if (meterFactory is null)
        {
            return;
        }

        var meter = meterFactory.Create(Name);
        _deliveries = meter.CreateCounter<long>("hexta.push.deliveries", "{delivery}", "Push deliveries by outcome.");
        _retries = meter.CreateCounter<long>("hexta.push.retries", "{recipient}", "Recipients sent again after a temporary failure.");
        _duration = meter.CreateHistogram<double>("hexta.push.send.duration", "s", "Duration of SendAsync calls.");
    }

    public static Activity? StartSend(string operation, string provider, string targetKind)
    {
        var activity = Source.StartActivity(operation, ActivityKind.Client);
        activity?.SetTag("push.provider", provider);
        activity?.SetTag("push.target.kind", targetKind);
        return activity;
    }

    public void RecordSend(string provider, PushSendResult result, TimeSpan elapsed)
    {
        RecordDuration(provider, elapsed);
        RecordDeliveries(provider, result.Deliveries);
    }

    /// <summary>Records the duration of one SendAsync call. For a send split across providers, the names joined (ADR 0015).</summary>
    public void RecordDuration(string provider, TimeSpan elapsed) =>
        _duration?.Record(elapsed.TotalSeconds, new KeyValuePair<string, object?>("push.provider", provider));

    /// <summary>Counts deliveries by outcome for one provider.</summary>
    public void RecordDeliveries(string provider, IEnumerable<PushDelivery> deliveries)
    {
        if (_deliveries is null)
        {
            return;
        }

        var list = deliveries as IReadOnlyCollection<PushDelivery> ?? deliveries.ToList();
        var succeeded = list.Count(x => x.Succeeded);
        if (succeeded > 0)
        {
            _deliveries.Add(
                succeeded,
                new KeyValuePair<string, object?>("push.provider", provider),
                new KeyValuePair<string, object?>("push.outcome", "success"));
        }

        foreach (var group in list.Where(x => !x.Succeeded).GroupBy(x => x.Error!.Category))
        {
            _deliveries.Add(
                group.Count(),
                new KeyValuePair<string, object?>("push.provider", provider),
                new KeyValuePair<string, object?>("push.outcome", "failure"),
                new KeyValuePair<string, object?>("push.error.category", group.Key.ToString()));
        }
    }

    public void RecordRetry(string provider, int recipients) =>
        _retries?.Add(recipients, new KeyValuePair<string, object?>("push.provider", provider));
}
