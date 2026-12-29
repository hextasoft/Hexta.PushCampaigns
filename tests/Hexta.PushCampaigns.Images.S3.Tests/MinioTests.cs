#if NET10_0 // one framework is enough: the storage is what is being checked
using System.Net;
using Amazon.S3;
using DotNet.Testcontainers.Builders;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.S3.Internal;
using Hexta.PushCampaigns.Images.Tests;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Images.S3.Tests;

/// <summary>Real uploads and signed downloads against MinIO in Docker.</summary>
public sealed class MinioTests
{
    [Fact]
    public async Task A_picture_is_uploaded_and_downloaded_from_its_signed_address()
    {
        var ct = TestContext.Current.CancellationToken;
        // MinIO's own images are no longer on Docker Hub or Quay. Chainguard builds MinIO from source; only "latest" is free.
        await using var minio = await TestContainers.StartAsync(new ContainerBuilder("cgr.dev/chainguard/minio:latest")
            .WithEnvironment("MINIO_ROOT_USER", "test-access-key")
            .WithEnvironment("MINIO_ROOT_PASSWORD", "test-secret-key")
            .WithCommand("server", "/data")
            .WithPortBinding(9000, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(x => x.ForPort(9000).ForPath("/minio/health/ready"))));

        // The container speaks http, which start-up refuses for signed addresses; the store itself is what is tested here.
        var options = new S3ImageStoreOptions
        {
            Bucket = "pictures",
            ServiceUrl = new Uri($"http://{minio.Hostname}:{minio.GetMappedPublicPort(9000)}"),
            ForcePathStyle = true,
            AccessKey = "test-access-key",
            SecretKey = "test-secret-key",
        };
        using var admin = new AmazonS3Client(options.AccessKey, options.SecretKey, new AmazonS3Config { ServiceURL = options.ServiceUrl.AbsoluteUri, ForcePathStyle = true });
        await admin.PutBucketAsync("pictures", ct);
        using var store = new S3ImageStore(Options.Create(options), new RecordingLogger<S3ImageStore>(), TimeProvider.System);

        var key = await store.SaveAsync(TestPictures.Upload(), ct);
        var url = await store.GetUrlAsync(key, ct);
        Assert.Equal(Uri.UriSchemeHttps, url.Scheme);

        using var http = new HttpClient();
        var reachable = new Uri("http" + url.AbsoluteUri["https".Length..]); // the signature covers the host, not the scheme
        using var response = await http.GetAsync(reachable, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(TestPictures.Bytes, await response.Content.ReadAsByteArrayAsync(ct));

        using var unsigned = await http.GetAsync(new Uri(reachable.GetLeftPart(UriPartial.Path)), ct);
        Assert.Equal(HttpStatusCode.Forbidden, unsigned.StatusCode);

        // What goes wrong in practice, with the storage's own answers.
        await store.CheckAsync(ct);
        await FailsAsync(x => x.Bucket = "no-such-bucket", PushImageStoreErrorReason.StorageNotFound, "NoSuchBucket");
        await FailsAsync(x => x.SecretKey = "wrong-secret-key", PushImageStoreErrorReason.AccessDenied, "SignatureDoesNotMatch");
        await FailsAsync(x => x.AccessKey = "wrong-access-key", PushImageStoreErrorReason.AccessDenied, "InvalidAccessKeyId");
        await FailsAsync(x => x.ServiceUrl = new Uri("http://127.0.0.1:1"), PushImageStoreErrorReason.Unavailable, null);

        async Task FailsAsync(Action<S3ImageStoreOptions> change, PushImageStoreErrorReason reason, string? code)
        {
            var wrong = new S3ImageStoreOptions
            {
                Bucket = options.Bucket,
                ServiceUrl = options.ServiceUrl,
                ForcePathStyle = true,
                AccessKey = options.AccessKey,
                SecretKey = options.SecretKey,
            };
            change(wrong);
            using var failing = new S3ImageStore(Options.Create(wrong), new RecordingLogger<S3ImageStore>(), TimeProvider.System);
            foreach (var act in new Func<Task>[] { () => failing.SaveAsync(TestPictures.Upload(), ct), () => failing.CheckAsync(ct) })
            {
                var error = await Assert.ThrowsAsync<PushImageStoreException>(act);
                Assert.Equal((reason, code), (error.Reason, error.ErrorCode));
                Assert.DoesNotContain("-key", error.ToString(), StringComparison.Ordinal);
            }
        }
    }
}
#endif
