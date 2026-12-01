using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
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
        var deliveries = new PushDelivery[tokens.Count];
        if (tokens.Count == 1)
        {
            deliveries[0] = await SendOneAsync(client, tokens[0], message, cancellationToken).ConfigureAwait(false);
            return deliveries;
        }

        await Parallel.ForEachAsync(
            Enumerable.Range(0, tokens.Count),
            new ParallelOptions { MaxDegreeOfParallelism = _options.MaxConcurrentRequests, CancellationToken = cancellationToken },
            async (index, token) => deliveries[index] = await SendOneAsync(client, tokens[index], message, token).ConfigureAwait(false))
            .ConfigureAwait(false);
        return deliveries;
    }

    private async Task<PushDelivery> SendOneAsync(
        HttpClient client, string token, OutgoingMessage message, CancellationToken cancellationToken)
    {
        if (!WebPushSubscription.TryParse(token, out var subscription))
        {
            WebPushLog.SubscriptionSkipped(_logger, "invalid subscription");
            return PushDelivery.Failure(token, WebPushErrorMapper.InvalidSubscription());
        }

        var endpoint = subscription.Endpoint;
        if (!IsAllowedHost(endpoint.IdnHost))
        {
            WebPushLog.SubscriptionSkipped(_logger, "endpoint host not allowed");
            return PushDelivery.Failure(token, WebPushErrorMapper.EndpointNotAllowed());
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
            return PushDelivery.Failure(token, WebPushErrorMapper.InvalidSubscription());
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
            return response.IsSuccessStatusCode
                ? PushDelivery.Success(token, response.Headers.Location?.OriginalString)
                : PushDelivery.Failure(token, WebPushErrorMapper.FromStatus(status, RetryAfter(response.Headers.RetryAfter)));
        }
        catch (HttpRequestException exception)
        {
            WebPushLog.TransportFailure(_logger, endpoint.Host, exception.GetType().Name);
            return PushDelivery.Failure(token, WebPushErrorMapper.NetworkFailure());
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient.Timeout elapsed; the caller did not cancel.
            WebPushLog.TransportFailure(_logger, endpoint.Host, exception.GetType().Name);
            return PushDelivery.Failure(token, WebPushErrorMapper.Timeout());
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
}
