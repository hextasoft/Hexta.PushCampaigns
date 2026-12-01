using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using Hexta.PushCampaigns.WebPush.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hexta.PushCampaigns.WebPush.Tests;

/// <summary>A browser's side of a subscription: its key pair and auth secret, so tests can decrypt what was sent.</summary>
internal sealed class TestBrowser : IDisposable
{
    public TestBrowser(string endpoint = "https://fcm.googleapis.com/fcm/send/test-subscription-1")
    {
        Key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        AuthSecret = RandomNumberGenerator.GetBytes(16);
        Subscription = new WebPushSubscription(
            new Uri(endpoint),
            Base64Url.Encode(EcKeys.ToUncompressedPoint(Key.ExportParameters(false).Q)),
            Base64Url.Encode(AuthSecret));
    }

    public ECDiffieHellman Key { get; }

    public byte[] AuthSecret { get; }

    public WebPushSubscription Subscription { get; }

    public string Token => Subscription.ToToken();

    public byte[] Decrypt(byte[] body) => TestDecryptor.Decrypt(body, Key, AuthSecret);

    public void Dispose() => Key.Dispose();
}

/// <summary>The receiving side of RFC 8291, written separately from the library's encryptor, for round-trip tests.</summary>
internal static class TestDecryptor
{
    public static byte[] Decrypt(byte[] body, ECDiffieHellman userAgentKey, byte[] authSecret)
    {
        var salt = body.AsSpan(0, 16).ToArray();
        var recordSize = BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(16, 4));
        Assert.Equal(4096u, recordSize);
        var keyIdLength = body[20];
        Assert.Equal(65, keyIdLength);
        var applicationServerPublic = body.AsSpan(21, 65).ToArray();
        var ciphertext = body.AsSpan(86).ToArray();

        using var applicationServerKey = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = applicationServerPublic[1..33], Y = applicationServerPublic[33..] },
        });
        var sharedSecret = userAgentKey.DeriveRawSecretAgreement(applicationServerKey.PublicKey);
        var userAgentPublic = EcKeys.ToUncompressedPoint(userAgentKey.ExportParameters(false).Q);

        var keyInfo = "WebPush: info\0"u8.ToArray().Concat(userAgentPublic).Concat(applicationServerPublic).ToArray();
        var prkKey = HMACSHA256.HashData(authSecret, sharedSecret);
        var ikm = HMACSHA256.HashData(prkKey, keyInfo.Append((byte)1).ToArray());
        var prk = HMACSHA256.HashData(salt, ikm);
        var cek = HMACSHA256.HashData(prk, "Content-Encoding: aes128gcm\0\u0001"u8.ToArray())[..16];
        var nonce = HMACSHA256.HashData(prk, "Content-Encoding: nonce\0\u0001"u8.ToArray())[..12];

        var plaintext = new byte[ciphertext.Length - 16];
        using var aes = new AesGcm(cek, 16);
        aes.Decrypt(nonce, ciphertext.AsSpan(0, plaintext.Length), ciphertext.AsSpan(plaintext.Length), plaintext);

        Assert.Equal(0x02, plaintext[^1]);
        return plaintext[..^1];
    }
}

/// <summary>A pretend push service: records each request (with its body) and answers from a script.</summary>
internal sealed class FakePushService : HttpMessageHandler
{
    public ConcurrentQueue<RecordedRequest> Requests { get; } = new();

    /// <summary>(request, call number) → response. Default: 201 Created with a Location.</summary>
    public Func<RecordedRequest, int, HttpResponseMessage>? Respond { get; set; }

    /// <summary>Throw instead of answering (network failure, timeout).</summary>
    public Func<RecordedRequest, Exception?>? Throw { get; set; }

    public TimeSpan Delay { get; set; }

    private int _calls;
    private int _running;
    private int _maxRunning;

    public int MaxRunning => _maxRunning;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var call = Interlocked.Increment(ref _calls);
        var running = Interlocked.Increment(ref _running);
        InterlockedMax(ref _maxRunning, running);
        try
        {
            var recorded = new RecordedRequest(
                request.Method,
                request.RequestUri!,
                request.Headers.ToDictionary(x => x.Key, x => string.Join(",", x.Value), StringComparer.OrdinalIgnoreCase),
                request.Content!.Headers.ToDictionary(x => x.Key, x => string.Join(",", x.Value), StringComparer.OrdinalIgnoreCase),
                await request.Content.ReadAsByteArrayAsync(cancellationToken));
            Requests.Enqueue(recorded);

            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken);
            }

            if (Throw?.Invoke(recorded) is { } exception)
            {
                throw exception;
            }

            return Respond?.Invoke(recorded, call) ?? Created(call);
        }
        finally
        {
            Interlocked.Decrement(ref _running);
        }
    }

    public static HttpResponseMessage Created(int call)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Created);
        response.Headers.Location = new Uri($"https://fcm.googleapis.com/fcm/message/{call}");
        return response;
    }

    public static HttpResponseMessage Status(HttpStatusCode status) => new(status) { Content = new StringContent("endpoint echoed here") };

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)) &&
               Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }
}

internal sealed record RecordedRequest(
    HttpMethod Method,
    Uri Uri,
    IReadOnlyDictionary<string, string> Headers,
    IReadOnlyDictionary<string, string> ContentHeaders,
    byte[] Body);

internal static class TestHost
{
    /// <summary>One key pair for the whole test run (generating is cheap, but a fixed pair keeps failures readable).</summary>
    public static readonly VapidKeyPair Keys = VapidKeyPair.Generate();

    public static ServiceProvider Build(
        FakePushService pushService,
        Action<WebPushProviderOptions>? configure = null,
        ILoggerFactory? logs = null,
        TimeProvider? timeProvider = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(logs ?? NullLoggerFactory.Instance);
        if (timeProvider is not null)
        {
            services.AddSingleton(timeProvider);
        }

        services.AddPushCampaigns(options =>
            {
                options.Retry.BaseDelay = TimeSpan.FromMilliseconds(1);
                options.Retry.MaxRetryDelay = TimeSpan.FromSeconds(30);
            })
            .AddWebPush(options =>
            {
                options.Subject = "mailto:push@example.com";
                options.PublicKey = Keys.PublicKey;
                options.PrivateKey = Keys.PrivateKey;
                configure?.Invoke(options);
            });
        services.AddHttpClient(WebPushProviderOptions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => pushService);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
    }
}

internal sealed class ListLoggerFactory : ILoggerFactory, ILogger
{
    public ConcurrentQueue<string> Messages { get; } = new();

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
        Messages.Enqueue(formatter(state, exception));
}

/// <summary>A clock tests can move.</summary>
internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;

    public override DateTimeOffset GetUtcNow() => Now;
}
