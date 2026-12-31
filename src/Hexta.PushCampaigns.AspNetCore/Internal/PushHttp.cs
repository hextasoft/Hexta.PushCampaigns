using System.Collections.Concurrent;
using System.Text.Json;
using Hexta.PushCampaigns.Campaigns;
using Microsoft.AspNetCore.Http;

namespace Hexta.PushCampaigns.AspNetCore.Internal;

/// <summary>Reading bodies and writing RFC 9457 problem details.</summary>
internal static class PushHttp
{
    /// <summary>The largest JSON body the routes read.</summary>
    public const int MaxJsonBytes = 256 * 1024;

    /// <summary>Reads a JSON body with the package's options; a problem result when it is missing, too big or not JSON.</summary>
    public static async Task<(T? Body, IResult? Problem)> ReadAsync<T>(HttpContext context)
        where T : class
    {
        if (context.Request.ContentLength > MaxJsonBytes)
        {
            return (null, Problem(StatusCodes.Status413PayloadTooLarge, "The body is too large."));
        }

        try
        {
            using var limited = new MemoryStream();
            var buffer = new byte[8192];
            int read;
            while ((read = await context.Request.Body.ReadAsync(buffer, context.RequestAborted).ConfigureAwait(false)) > 0)
            {
                if (limited.Length + read > MaxJsonBytes)
                {
                    return (null, Problem(StatusCodes.Status413PayloadTooLarge, "The body is too large."));
                }

                limited.Write(buffer, 0, read);
            }

            if (limited.Length == 0)
            {
                return (null, Invalid("The body is empty."));
            }

            limited.Position = 0;
            var body = await JsonSerializer.DeserializeAsync<T>(limited, PushJson.Options, context.RequestAborted).ConfigureAwait(false);
            return body is null ? (null, Invalid("The body is empty.")) : (body, null);
        }
        catch (JsonException)
        {
            return (null, Invalid("The body is not valid JSON for this route."));
        }
    }

    public static IResult Json<T>(T value, int status = StatusCodes.Status200OK) =>
        Results.Json(value, PushJson.Options, statusCode: status);

    public static IResult Problem(int status, string detail, IDictionary<string, object?>? extensions = null) =>
        Results.Problem(detail: detail, statusCode: status, extensions: extensions);

    /// <summary>A 400 with every problem under "errors" (RFC 9457 validation problem details).</summary>
    public static IResult Invalid(params string[] problems) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { ["campaign"] = problems }, detail: string.Join(" ", problems));

    public static IResult From(CampaignValidationException error) => error.Kind switch
    {
        CampaignProblemKind.NotFound => Problem(StatusCodes.Status404NotFound, error.Message),
        CampaignProblemKind.Conflict => Problem(StatusCodes.Status409Conflict, error.Message),
        CampaignProblemKind.Forbidden => Problem(StatusCodes.Status403Forbidden, error.Message),
        _ => Invalid([.. error.Problems]),
    };

    /// <summary>The picture storage failed: what the person in the editor can do. What to correct is in the server's log.</summary>
    public static IResult From(PushImageStoreException error) => error.Reason == PushImageStoreErrorReason.Unavailable
        ? Problem(StatusCodes.Status503ServiceUnavailable, "The picture storage can't be reached right now. Try again in a few minutes.")
        : Problem(StatusCodes.Status502BadGateway, "The picture storage is not working. Please contact your administrator.");

    public static IResult NotFound() => Problem(StatusCodes.Status404NotFound, "No such campaign.");
}

/// <summary>
/// A small fixed-window limit for the routes that need no sign-in (open and delivery receipts), counted per key: the
/// push's open token for reports, and the network address for refused reports (a forged or expired token). So many
/// phones behind one proxy or carrier address don't share one count. In-process: with several servers each keeps its
/// own count, which is enough to stop a flood.
/// </summary>
internal sealed class ReceiptLimiter
{
    private readonly ConcurrentDictionary<string, (long Minute, int Count)> _counts = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;
    private long _lastSweep;

    public ReceiptLimiter(TimeProvider time) => _time = time;

    /// <summary>Counts one request for the key; false when the key is over the limit this minute.</summary>
    public bool TryTake(string key, int perMinute)
    {
        var minute = Sweep();
        var now = _counts.AddOrUpdate(
            key,
            _ => (minute, 1),
            (_, current) => current.Minute == minute ? (minute, current.Count + 1) : (minute, 1));
        return now.Count <= perMinute;
    }

    /// <summary>True when the key has already used its limit this minute, without counting a request.</summary>
    public bool IsSpent(string key, int perMinute)
    {
        var minute = Sweep();
        return _counts.TryGetValue(key, out var current) && current.Minute == minute && current.Count >= perMinute;
    }

    private long Sweep()
    {
        var minute = _time.GetUtcNow().ToUnixTimeSeconds() / 60;
        if (Interlocked.Exchange(ref _lastSweep, minute) != minute)
        {
            foreach (var entry in _counts)
            {
                if (entry.Value.Minute < minute)
                {
                    _counts.TryRemove(entry);
                }
            }
        }

        return minute;
    }
}
