using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.WebPush.Internal;

/// <summary>
/// Sends through the Web Push protocol (RFC 8030): one encrypted POST per browser subscription. The core has already
/// validated, de-duplicated and chunked the notification; this class builds the payload once, encrypts it for each
/// subscription, sends the requests with bounded concurrency and maps each response back.
/// </summary>
internal sealed class WebPushProvider : IPushNotificationProvider
{
    /// <summary>Subscriptions per provider call. Each is its own HTTP request, sent <c>MaxConcurrentRequests</c> at a time.</summary>
    public const int MaxSubscriptionsPerCall = 100;

    /// <summary>The all-refused guard needs at least this many answered recipients in one call.</summary>
    public const int MinRecipientsForAuthorizationGuard = 2;

    private const int MaxErrorBodyBytes = 1024;

    // Push service hosts that accepted this server's VAPID keys at least once since the process started. A plain 403
    // removes a subscription only at such a host: anywhere else it may be our keys that are wrong (for example after
    // a key change, which needs a restart), so the subscription is kept. Campaigns send one browser per call, where
    // the all-refused guard below can't help.
    private readonly ConcurrentDictionary<string, bool> _hostsAcceptingOurKeys = new(StringComparer.OrdinalIgnoreCase);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly VapidSigner _signer;
    private readonly WebPushProviderOptions _options;
    private readonly IReadOnlyList<string> _allowedHosts;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;

    public WebPushProvider(
        IHttpClientFactory httpClientFactory,
        VapidSigner signer,
        IOptions<WebPushProviderOptions> options,
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        _httpClientFactory = httpClientFactory;
        _signer = signer;
        _options = options.Value;
        _allowedHosts = _options.AllowedEndpointHosts.Count > 0
            ? _options.AllowedEndpointHosts.Select(x => x.Trim().TrimStart('.')).ToArray()
            : WebPushProviderOptions.KnownPushServiceHosts;
        _timeProvider = timeProvider;
        _logger = loggerFactory.CreateLogger("Hexta.PushCampaigns.WebPush");
    }

    public string Name => "WebPush";

    public PushProviderCapabilities Capabilities => PushProviderCapabilities.Devices | PushProviderCapabilities.DeviceLists;

    public int MaxDevicesPerRequest => MaxSubscriptionsPerCall;

    public async Task<IReadOnlyList<PushDelivery>> SendAsync(PushNotification notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var tokens = notification.Target switch
        {
            DeviceTarget device => [device.Token],
            DeviceListTarget list => list.Tokens,
            _ => throw new NotSupportedException($"The Web Push provider can't send to a {notification.Target} target."),
        };

        if (tokens.Count > MaxSubscriptionsPerCall)
        {
            throw new ArgumentException($"The Web Push provider accepts at most {MaxSubscriptionsPerCall} subscriptions per call.", nameof(notification));
        }

        var message = new OutgoingMessage(
            WebPushPayload.Build(notification),
            TimeToLiveSeconds(notification),
            Urgency(notification),
            Topic(notification));

        var client = _httpClientFactory.CreateClient(WebPushProviderOptions.HttpClientName);
        var outcomes = new SendOutcome[tokens.Count];
        if (tokens.Count == 1)
        {
            outcomes[0] = await SendOneAsync(client, tokens[0], message, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await Parallel.ForEachAsync(
                Enumerable.Range(0, tokens.Count),
                new ParallelOptions { MaxDegreeOfParallelism = _options.MaxConcurrentRequests, CancellationToken = cancellationToken },
                async (index, token) => outcomes[index] = await SendOneAsync(client, tokens[index], message, token).ConfigureAwait(false))
                .ConfigureAwait(false);
        }

        return ApplyAuthorizationGuard(outcomes);
    }

    /// <summary>
    /// A 403 for one subscription means it was made with a different VAPID key, so it is flagged for removal (ADR 0012,
    /// decision 8), but only at a push service host that has accepted this server's keys since the process started;
    /// before that, the 403 may be about our keys, so the subscription is kept (one warning per call). If every
    /// recipient that got an answer in this call (at least two) was refused with 401 or 403, the problem is this
    /// server's keys, not the subscriptions: they are reported as authentication failures and kept, and one warning is
    /// logged. A 401/403 whose answer names the JWT is an authentication failure too (one warning per call).
    /// </summary>
    private PushDelivery[] ApplyAuthorizationGuard(SendOutcome[] outcomes)
    {
        foreach (var outcome in outcomes)
        {
            if (outcome is { Status: >= 200 and <= 299, Host: { } host })
            {
                _hostsAcceptingOurKeys.TryAdd(host, true);
            }
        }

        var answered = outcomes.Where(x => x.Status != 0).ToList();
        var everyoneRefused = answered.Count >= MinRecipientsForAuthorizationGuard &&
                              answered.TrueForAll(x => x.Status is 401 or 403);
        if (everyoneRefused)
        {
            WebPushLog.AuthorizationRefusedForAll(_logger, answered.Count, answered[0].Host!);
        }
        else if (answered.Find(x => x.JwtRejected) is { } rejected)
        {
            // One warning per call, however many recipients got the same answer.
            WebPushLog.JwtRejected(_logger, rejected.Host!, rejected.Status);
        }

        var deliveries = new PushDelivery[outcomes.Length];
        var keptUnproven = 0;
        string? unprovenHost = null;
        for (var index = 0; index < outcomes.Length; index++)
        {
            var outcome = outcomes[index];
            if (everyoneRefused && outcome.Status == 403)
            {
                deliveries[index] = PushDelivery.Failure(outcome.Delivery.Recipient, WebPushErrorMapper.AuthorizationRefused(outcome.Status));
            }
            else if (outcome is { Status: 403, JwtRejected: false, Host: { } host } && !_hostsAcceptingOurKeys.ContainsKey(host))
            {
                deliveries[index] = PushDelivery.Failure(outcome.Delivery.Recipient, WebPushErrorMapper.RefusedBeforeKeysWorked());
                keptUnproven++;
                unprovenHost ??= host;
            }
            else
            {
                deliveries[index] = outcome.Delivery;
            }
        }

        if (keptUnproven > 0 && !everyoneRefused)
        {
            WebPushLog.RefusedBeforeKeysWorked(_logger, unprovenHost!, keptUnproven);
        }

        return deliveries;
    }

    /// <summary>
    /// Reads at most 1 KB of a 401/403 answer and looks for "JWT" (Apple's BadJwtToken and ExpiredJwtToken, "invalid
    /// JWT" from other services): such an answer is about this server's VAPID token, not the subscription. The text is
    /// never logged or returned.
    /// </summary>
    private static async Task<bool> SaysTheJwtIsInvalidAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxErrorBodyBytes];
        var read = 0;
        try
        {
            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                int count;
                while (read < buffer.Length &&
                       (count = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    read += count;
                }
            }
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }

        return Encoding.UTF8.GetString(buffer, 0, read).Contains("jwt", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<SendOutcome> SendOneAsync(
        HttpClient client, string token, OutgoingMessage message, CancellationToken cancellationToken)
    {
        if (!WebPushSubscription.TryParse(token, out var subscription))
        {
            WebPushLog.SubscriptionSkipped(_logger, "invalid subscription");
            return new SendOutcome(PushDelivery.Failure(token, WebPushErrorMapper.InvalidSubscription()));
        }

        var endpoint = subscription.Endpoint;
        if (!IsAllowedHost(endpoint.IdnHost))
        {
            WebPushLog.SubscriptionSkipped(_logger, "endpoint host not allowed");
            return new SendOutcome(PushDelivery.Failure(token, WebPushErrorMapper.EndpointNotAllowed()));
        }

        byte[] body;
        try
        {
            Base64Url.TryDecode(subscription.P256dh, out var userAgentPublicKey);
            Base64Url.TryDecode(subscription.Auth, out var authSecret);
            body = WebPushEncryptor.Encrypt(message.Payload, userAgentPublicKey, authSecret);
        }
        catch (CryptographicException)
        {
            // The p256dh key decoded to 65 bytes but is not a point on P-256.
            WebPushLog.SubscriptionSkipped(_logger, "invalid browser key");
            return new SendOutcome(PushDelivery.Failure(token, WebPushErrorMapper.InvalidSubscription()));
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Content.Headers.ContentEncoding.Add("aes128gcm");
        request.Headers.TryAddWithoutValidation("TTL", message.TimeToLiveSeconds);
        if (message.Urgency is not null)
        {
            request.Headers.TryAddWithoutValidation("Urgency", message.Urgency);
        }

        if (message.Topic is not null)
        {
            request.Headers.TryAddWithoutValidation("Topic", message.Topic);
        }

        request.Headers.TryAddWithoutValidation("Authorization", _signer.AuthorizationFor(endpoint));

        try
        {
            using var response = await client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            var status = (int)response.StatusCode;
            WebPushLog.Response(_logger, endpoint.Host, status);
            if (response.IsSuccessStatusCode)
            {
                return new SendOutcome(PushDelivery.Success(token, response.Headers.Location?.OriginalString), status, endpoint.Host);
            }

            if (status is 401 or 403 &&
                await SaysTheJwtIsInvalidAsync(response, cancellationToken).ConfigureAwait(false))
            {
                return new SendOutcome(
                    PushDelivery.Failure(token, WebPushErrorMapper.AuthorizationRefused(status)), status, endpoint.Host, JwtRejected: true);
            }

            return new SendOutcome(
                PushDelivery.Failure(token, WebPushErrorMapper.FromStatus(status, RetryAfter(response.Headers.RetryAfter))),
                status,
                endpoint.Host);
        }
        catch (HttpRequestException exception)
        {
            WebPushLog.TransportFailure(_logger, endpoint.Host, exception.GetType().Name);
            return new SendOutcome(PushDelivery.Failure(token, WebPushErrorMapper.NetworkFailure()));
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient.Timeout elapsed; the caller did not cancel.
            WebPushLog.TransportFailure(_logger, endpoint.Host, exception.GetType().Name);
            return new SendOutcome(PushDelivery.Failure(token, WebPushErrorMapper.Timeout()));
        }
    }

    private bool IsAllowedHost(string host)
    {
        foreach (var allowed in _allowedHosts)
        {
            if (host.Equals(allowed, StringComparison.OrdinalIgnoreCase) ||
                (host.Length > allowed.Length &&
                 host.EndsWith(allowed, StringComparison.OrdinalIgnoreCase) &&
                 host[host.Length - allowed.Length - 1] == '.'))
            {
                return true;
            }
        }

        return false;
    }

    private TimeSpan? RetryAfter(RetryConditionHeaderValue? header)
    {
        if (header?.Delta is { } delta)
        {
            return delta;
        }

        if (header?.Date is { } date)
        {
            var wait = date - _timeProvider.GetUtcNow();
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }

        return null;
    }

    private string TimeToLiveSeconds(PushNotification notification)
    {
        var timeToLive = notification.TimeToLive ?? _options.DefaultTimeToLive;
        return ((long)Math.Max(0, timeToLive.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
    }

    private string? Urgency(PushNotification notification) => notification.Priority switch
    {
        PushPriority.High => "high",
        PushPriority.Normal => "normal",
        _ => _options.DefaultUrgency is { } urgency ? WebPushHeaders.Urgency(urgency) : null,
    };

    private string? Topic(PushNotification notification) =>
        WebPushHeaders.IsValidTopic(notification.CollapseKey) ? notification.CollapseKey : _options.DefaultTopic;

    private sealed record OutgoingMessage(byte[] Payload, string TimeToLiveSeconds, string? Urgency, string? Topic);

    /// <summary>A delivery, its HTTP status (0 when nothing answered) and the push-service host, for the guard.</summary>
    private sealed record SendOutcome(PushDelivery Delivery, int Status = 0, string? Host = null, bool JwtRejected = false);
}
