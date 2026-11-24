using System.Net;
using System.Text;
using FirebaseAdmin;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Http;
using Hexta.PushCampaigns.Firebase.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hexta.PushCampaigns.Firebase.Tests;

/// <summary>
/// Runs the real Firebase Admin SDK against a fake HTTP endpoint, so the adapter is tested with the SDK's own
/// requests, responses and exceptions, without network access. The fake answers by the token in the request.
/// </summary>
public sealed class SdkAdapterTests : IDisposable
{
    private readonly FirebaseApp _app;
    private readonly FakeFcmHandler _handler = new();

    public SdkAdapterTests()
    {
        _app = FirebaseApp.Create(
            new AppOptions
            {
                Credential = GoogleCredential.FromAccessToken("offline-test-access-token"),
                ProjectId = "demo-project",
                HttpClientFactory = new FakeHttpClientFactory(_handler),
            },
            "sdk-test-" + Guid.NewGuid().ToString("N"));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _app.Delete();
        _handler.Dispose();
    }

    private IPushNotificationService Service(bool dryRun = false)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddPushCampaigns(options => options.Retry.MaxRetries = 0).AddFirebase(_app, options => options.DryRun = dryRun);
        return services.BuildServiceProvider().GetRequiredService<IPushNotificationService>();
    }

    [Fact]
    public async Task Single_send_returns_firebase_message_id()
    {
        var result = await Service().SendAsync(PushNotification.ToDevice("ok-1", "Hi"), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal("projects/demo-project/messages/ok-1", result.Deliveries[0].MessageId);
        Assert.Contains("\"token\":\"ok-1\"", _handler.Bodies.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dry_run_sets_validate_only_on_the_request()
    {
        await Service(dryRun: true).SendAsync(PushNotification.ToTopic("news", "Hi"), Ct);

        Assert.Contains("\"validate_only\":true", _handler.Bodies.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Single_send_error_becomes_a_mapped_failure()
    {
        var result = await Service().SendAsync(PushNotification.ToDevice("unregistered-1", "Hi"), Ct);

        var delivery = Assert.Single(result.Deliveries);
        Assert.Equal(PushErrorCategory.TokenNotRegistered, delivery.Error!.Category);
        Assert.Equal("Unregistered", delivery.Error.ProviderCode);
        Assert.True(delivery.ShouldRemoveToken);
    }

    [Fact]
    public async Task Multicast_maps_each_token_including_retry_after_from_the_header()
    {
        var result = await Service().SendAsync(
            PushNotification.ToDevices(["ok-1", "unregistered-1", "quota-1", "invalid-1", "internal-1", "mismatch-1"], "Hi"), Ct);

        Assert.True(result.Deliveries[0].Succeeded);
        Assert.Equal(PushErrorCategory.TokenNotRegistered, result.Deliveries[1].Error!.Category);
        Assert.Equal(PushErrorCategory.RateLimited, result.Deliveries[2].Error!.Category);
        Assert.Equal(TimeSpan.FromSeconds(7), result.Deliveries[2].Error!.RetryAfter);
        Assert.Equal(PushErrorCategory.ProviderRejected, result.Deliveries[3].Error!.Category);
        Assert.False(result.Deliveries[3].ShouldRemoveToken);
        Assert.Equal(PushErrorCategory.ProviderUnavailable, result.Deliveries[4].Error!.Category);
        Assert.True(result.Deliveries[5].ShouldRemoveToken);
        Assert.Equal(6, _handler.Bodies.Count);
    }

    [Fact]
    public async Task The_messaging_client_is_reused_across_sends()
    {
        var service = Service();

        await service.SendAsync(PushNotification.ToDevice("ok-1", "Hi"), Ct);
        await service.SendAsync(PushNotification.ToDevice("ok-2", "Hi"), Ct);

        Assert.Equal(2, _handler.Bodies.Count);
    }

    private sealed class FakeHttpClientFactory(HttpMessageHandler handler) : HttpClientFactory
    {
        protected override HttpMessageHandler CreateHandler(CreateHttpClientArgs args) => handler;
    }

    private sealed class FakeFcmHandler : HttpMessageHandler
    {
        private static readonly string[] KnownTokens = ["ok-1", "ok-2", "unregistered-1", "quota-1", "invalid-1", "internal-1", "mismatch-1"];

        public System.Collections.Concurrent.ConcurrentQueue<string> Bodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Bodies.Enqueue(body);
            var recipient = KnownTokens
                .FirstOrDefault(token => body.Contains(token, StringComparison.Ordinal)) ?? "topic";

            return recipient switch
            {
                "unregistered-1" => Error(HttpStatusCode.NotFound, "NOT_FOUND", "UNREGISTERED"),
                "quota-1" => Error(HttpStatusCode.TooManyRequests, "RESOURCE_EXHAUSTED", "QUOTA_EXCEEDED", retryAfterSeconds: 7),
                "invalid-1" => Error(HttpStatusCode.BadRequest, "INVALID_ARGUMENT", "INVALID_ARGUMENT"),
                "internal-1" => Error(HttpStatusCode.InternalServerError, "INTERNAL", "INTERNAL"),
                "mismatch-1" => Error(HttpStatusCode.Forbidden, "PERMISSION_DENIED", "SENDER_ID_MISMATCH"),
                _ => Json(HttpStatusCode.OK, $"{{\"name\":\"projects/demo-project/messages/{recipient}\"}}"),
            };
        }

        private static HttpResponseMessage Error(HttpStatusCode status, string grpcStatus, string fcmCode, int? retryAfterSeconds = null)
        {
            var response = Json(
                status,
                $"{{\"error\":{{\"code\":{(int)status},\"message\":\"Error for a token\",\"status\":\"{grpcStatus}\"," +
                $"\"details\":[{{\"@type\":\"type.googleapis.com/google.firebase.fcm.v1.FcmError\",\"errorCode\":\"{fcmCode}\"}}]}}}}");
            if (retryAfterSeconds is { } seconds)
            {
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
            }

            return response;
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
