using System.Net.Sockets;
using Hexta.PushCampaigns.Campaigns;

namespace Hexta.PushCampaigns.Images.Internal;

/// <summary>What the object-storage picture stores share about failures. Compiled into each package.</summary>
internal static class ImageStoreFailures
{
    // Long enough for a slow start, short enough that a wrong address doesn't hold the application's start for minutes.
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(30);

    /// <summary>True when the request got no usable answer: no connection, no such host, a broken connection or a timeout.</summary>
    public static bool IsConnectionProblem(Exception? error)
    {
        for (; error is not null; error = error.InnerException)
        {
            if (error is HttpRequestException or SocketException or IOException or TimeoutException or OperationCanceledException)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True for the statuses a storage gives when it is busy or has an outage.</summary>
    public static bool IsUnavailable(int status) => status is 408 or 429 or >= 500;

    /// <summary>Runs a store's start-up check with a time limit.</summary>
    public static async Task CheckAsync(Func<CancellationToken, Task> check, Func<Exception, PushImageStoreException> unavailable, CancellationToken cancellationToken)
    {
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limited.CancelAfter(CheckTimeout);
        try
        {
            await check(limited.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            throw unavailable(error);
        }
    }
}
