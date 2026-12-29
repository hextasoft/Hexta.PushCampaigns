using System.Net;
using System.Net.Sockets;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.S3.Internal;
using Hexta.PushCampaigns.Images.Tests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Images.S3.Tests;

public sealed class S3ErrorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(404, "NoSuchBucket", PushImageStoreErrorReason.StorageNotFound, "PushCampaigns:Images:S3:Bucket")]
    [InlineData(400, "InvalidBucketName", PushImageStoreErrorReason.StorageNotFound, "PushCampaigns:Images:S3:Bucket")]
    [InlineData(403, "InvalidAccessKeyId", PushImageStoreErrorReason.AccessDenied, "PushCampaigns:Images:S3:AccessKey")]
    [InlineData(403, "SignatureDoesNotMatch", PushImageStoreErrorReason.AccessDenied, "PushCampaigns:Images:S3:SecretKey")]
    [InlineData(400, "ExpiredToken", PushImageStoreErrorReason.AccessDenied, "temporary AWS credentials")]
    [InlineData(403, "RequestTimeTooSkewed", PushImageStoreErrorReason.AccessDenied, "clock")]
    [InlineData(403, "AccessDenied", PushImageStoreErrorReason.AccessDenied, "s3:PutObject")]
    [InlineData(400, "AuthorizationHeaderMalformed", PushImageStoreErrorReason.Unknown, "PushCampaigns:Images:S3:Region")]
    [InlineData(503, "SlowDown", PushImageStoreErrorReason.Unavailable, "Try again later")]
    [InlineData(500, "InternalError", PushImageStoreErrorReason.Unavailable, "Try again later")]
    [InlineData(400, "EntityTooLarge", PushImageStoreErrorReason.Unknown, "EntityTooLarge, HTTP 400")]
    public async Task An_answer_from_the_storage_becomes_one_exception_that_says_what_to_correct(int status, string code, PushImageStoreErrorReason reason, string says)
    {
        using var client = Client(_ => Refused(status, code));
        var error = await Assert.ThrowsAsync<PushImageStoreException>(() => Store(client).SaveAsync(TestPictures.Upload(), Ct));

        Assert.Equal((reason, "S3", code), (error.Reason, error.Store, error.ErrorCode));
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("text-from-the-storage", error.Message, StringComparison.Ordinal);
        Assert.IsType<AmazonS3Exception>(error.InnerException);
    }

    [Fact]
    public async Task No_connection_is_unavailable()
    {
        using var client = Client(_ => throw new HttpRequestException("refused", new SocketException()));
        var error = await Assert.ThrowsAsync<PushImageStoreException>(() => Store(client).SaveAsync(TestPictures.Upload(), Ct));

        Assert.Equal(PushImageStoreErrorReason.Unavailable, error.Reason);
        Assert.Contains("PushCampaigns:Images:S3:ServiceUrl", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_AWS_credentials_are_named()
    {
        var config = new AmazonS3Config { RegionEndpoint = Amazon.RegionEndpoint.APSouth1 };
        using var client = new AmazonS3Client(new NoCredentials(), config);
        foreach (var act in new Func<S3ImageStore, Task>[] { x => x.SaveAsync(TestPictures.Upload(), Ct), x => x.GetUrlAsync("push-campaigns/a.jpg", Ct) })
        {
            var error = await Assert.ThrowsAsync<PushImageStoreException>(() => act(Store(client)));
            Assert.Equal(PushImageStoreErrorReason.AccessDenied, error.Reason);
            Assert.Contains("No usable AWS credentials", error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_missing_region_stops_the_application_at_start_up_and_is_named()
    {
        // Nothing on this computer may give a region: no variable, no profile, no cloud server.
        foreach (var (name, value) in new[] { ("AWS_REGION", null), ("AWS_DEFAULT_REGION", null), ("AWS_CONFIG_FILE", "none"), ("AWS_SHARED_CREDENTIALS_FILE", "none"), ("AWS_EC2_METADATA_DISABLED", "true") })
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => StartAsync(null, checkOnStart: false));
        Assert.Contains("PushCampaigns:Images:S3:Region is required", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cancelled_upload_stays_a_cancellation()
    {
        using var stop = new CancellationTokenSource();
        using var client = Client(_ =>
        {
            stop.Cancel();
            throw new OperationCanceledException(stop.Token);
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store(client).SaveAsync(TestPictures.Upload(), stop.Token));
    }

    [Fact]
    public async Task The_start_up_check_runs_only_when_it_is_asked_for()
    {
        var handler = new RecordingHandler(_ => Refused(404, "NoSuchBucket"));
        using var client = Client(handler);
        await StartAsync(client, checkOnStart: false);
        Assert.Empty(handler.Requests);

        var error = await Assert.ThrowsAsync<PushImageStoreException>(() => StartAsync(client, checkOnStart: true));
        Assert.Equal(PushImageStoreErrorReason.StorageNotFound, error.Reason);
    }

    [Fact]
    public async Task The_start_up_check_passes_for_credentials_that_may_only_upload()
    {
        var logger = new RecordingLogger<S3ImageStore>();
        using var client = Client(_ => Refused(403, "AccessDenied"));
        await Store(client, logger).CheckAsync(Ct);
        Assert.Equal(303, Assert.Single(logger.Entries).Id);
    }

    [Fact]
    public async Task The_start_up_check_does_not_run_when_another_store_replaced_this_one()
    {
        var handler = new RecordingHandler();
        using var client = Client(handler);
        await StartAsync(client, checkOnStart: true, x => x.AddSingleton<IPushImageStore>(new OtherStore()));
        Assert.Empty(handler.Requests);
    }

    private static async Task StartAsync(AmazonS3Client? client, bool checkOnStart, Action<IServiceCollection>? more = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddPushCampaigns().AddS3ImageStore(x =>
        {
            x.Bucket = "pictures";
            x.Client = client;
            x.CheckOnStart = checkOnStart;
        });
        more?.Invoke(services);
        await using var provider = services.BuildServiceProvider();
        foreach (var service in provider.GetServices<IHostedService>().OfType<IHostedLifecycleService>())
        {
            await service.StartingAsync(Ct);
        }
    }

    private static S3ImageStore Store(IAmazonS3 client, RecordingLogger<S3ImageStore>? logger = null) =>
        new(Options.Create(new S3ImageStoreOptions { Bucket = "pictures", Client = client }), logger ?? new RecordingLogger<S3ImageStore>(), TimeProvider.System);

    private static AmazonS3Client Client(Func<HttpRequestMessage, HttpResponseMessage> answer) => Client(new RecordingHandler(answer));

    private static AmazonS3Client Client(RecordingHandler handler) => new(
        new BasicAWSCredentials("key", "secret"),
        new AmazonS3Config { ServiceURL = "https://minio.example.com", ForcePathStyle = true, MaxErrorRetry = 0, HttpClientFactory = new HandlerFactory(handler) });

    private static HttpResponseMessage Refused(int status, string code) => new((HttpStatusCode)status)
    {
        Content = new StringContent($"<?xml version=\"1.0\"?><Error><Code>{code}</Code><Message>text-from-the-storage</Message></Error>", Encoding.UTF8, "application/xml"),
    };

    private sealed class NoCredentials : AWSCredentials
    {
        public override ImmutableCredentials GetCredentials() => throw new AmazonClientException("Failed to resolve AWS credentials.");
    }

    private sealed class OtherStore : IPushImageStore
    {
        public Task<string> SaveAsync(PushImageUpload upload, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Uri> GetUrlAsync(string key, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
