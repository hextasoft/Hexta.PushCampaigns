using System.Security.Cryptography;
using Amazon.Runtime;
using Amazon.S3;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.S3.Internal;
using Hexta.PushCampaigns.Images.Tests;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Images.S3.Tests;

public sealed class S3ImageStoreTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Settings_come_from_configuration_and_the_store_replaces_an_earlier_one()
    {
        await using var services = Services(new()
        {
            ["Bucket"] = "pictures",
            ["ServiceUrl"] = "https://minio.example.com",
            ["ForcePathStyle"] = "true",
            ["AccessKey"] = "key",
            ["SecretKey"] = "secret",
        });

        var store = Assert.IsType<S3ImageStore>(services.GetRequiredService<IPushImageStore>());
        var url = await store.GetUrlAsync("push-campaigns/2026/12/a.jpg", Ct);

        Assert.StartsWith("https://minio.example.com/pictures/push-campaigns/2026/12/a.jpg?", url.AbsoluteUri, StringComparison.Ordinal);
        Assert.Contains("X-Amz-Signature=", url.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_public_address_is_used_as_it_is()
    {
        foreach (var address in new[] { "https://cdn.example.com/pictures", "https://cdn.example.com/pictures/" })
        {
            var store = Store(x => x.PublicBaseUrl = new Uri(address));
            Assert.Equal("https://cdn.example.com/pictures/push-campaigns/a.jpg", (await store.GetUrlAsync("push-campaigns/a.jpg", Ct)).AbsoluteUri);
        }
    }

    [Theory]
    [InlineData(7)]
    [InlineData(1)]
    public async Task A_private_bucket_gets_a_signed_address_just_under_the_days_asked_for(int days)
    {
        var url = await Store(x => x.SignedUrlDays = days).GetUrlAsync("push-campaigns/a.jpg", Ct);

        Assert.Equal(Uri.UriSchemeHttps, url.Scheme);
        var seconds = int.Parse(url.Query.Split("X-Amz-Expires=")[1].Split('&')[0], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(seconds, (days * 86400) - 330, (days * 86400) - 270);
        Assert.True(url.AbsoluteUri.Length < 1000);
    }

    [Theory]
    [InlineData("invoices/2026/secret.jpg")]
    [InlineData("push-campaigns-private/secret.jpg")]
    [InlineData("secret.jpg")]
    public async Task A_key_outside_the_stores_folder_is_never_signed(string key)
    {
        var logger = new RecordingLogger<S3ImageStore>();
        var url = await Store(logger: logger).GetUrlAsync(key, Ct);

        Assert.Empty(url.Query);
        Assert.EndsWith("/" + key, url.AbsolutePath, StringComparison.Ordinal);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(302, entry.Id);
        Assert.DoesNotContain("secret", entry.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/push-campaigns/a.jpg")]
    [InlineData("push-campaigns/../a.jpg")]
    public async Task A_text_that_is_not_a_key_is_refused(string key) =>
        await Assert.ThrowsAsync<ArgumentException>(() => Store().GetUrlAsync(key, Ct));

    [Fact]
    public async Task Temporary_credentials_are_warned_about_once()
    {
        var logger = new RecordingLogger<S3ImageStore>();
        using var client = new AmazonS3Client(new SessionAWSCredentials("key", "secret", "token"), new AmazonS3Config { RegionEndpoint = Amazon.RegionEndpoint.APSouth1 });
        var store = Store(x => x.Client = client, logger);

        await store.GetUrlAsync("push-campaigns/a.jpg", Ct);
        await store.GetUrlAsync("push-campaigns/b.jpg", Ct);

        Assert.Equal(301, Assert.Single(logger.Entries).Id);
    }

    [Theory]
    [InlineData("https://account.r2.cloudflarestorage.com")]
    [InlineData("http://minio.internal:9000")]
    public async Task Other_storage_gets_a_whole_picture_signature_that_R2_accepts(string serviceUrl)
    {
        var handler = new RecordingHandler();
        using var client = Client(handler, new AmazonS3Config { ServiceURL = serviceUrl, ForcePathStyle = true });
        var key = await Store(x => x.Client = client).SaveAsync(TestPictures.Upload(), Ct);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal("/pictures/" + key, request.Uri.AbsolutePath);
        Assert.Equal(TestPictures.Bytes, request.Body);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(TestPictures.Bytes)).ToLowerInvariant(), request.Headers["x-amz-content-sha256"]);
        Assert.DoesNotContain(request.Headers.Keys, x => x.StartsWith("x-amz-checksum", StringComparison.OrdinalIgnoreCase) || x.Equals("x-amz-trailer", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("image/jpeg", request.Headers["Content-Type"]);
        Assert.Contains("max-age=31536000", request.Headers["Cache-Control"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task R2_requests_are_signed_for_the_region_auto()
    {
        var store = Store(x =>
        {
            x.ServiceUrl = new Uri("https://account.r2.cloudflarestorage.com");
            x.Region = null;
        });
        Assert.Contains("%2Fauto%2Fs3%2F", (await store.GetUrlAsync("push-campaigns/a.jpg", Ct)).AbsoluteUri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Keys_are_new_dated_and_accepted_by_campaigns()
    {
        using var client = Client(new RecordingHandler(), new AmazonS3Config { RegionEndpoint = Amazon.RegionEndpoint.APSouth1 });
        var store = Store(x =>
        {
            x.Client = client;
            x.KeyPrefix = "/shop/pictures/";
        });
        var first = await store.SaveAsync(TestPictures.Upload(".png"), Ct);
        var second = await store.SaveAsync(TestPictures.Upload(".exe"), Ct);

        Assert.Matches("^shop/pictures/2026/01/[0-9a-f]{32}\\.png$", first);
        Assert.EndsWith(".bin", second, StringComparison.Ordinal);
        Assert.True(PushImageKeys.IsValid(first));
        Assert.NotEmpty((await store.GetUrlAsync(first, Ct)).Query);
    }

    [Fact]
    public async Task Your_own_client_is_not_disposed()
    {
        using var client = Client(new RecordingHandler(), new AmazonS3Config { RegionEndpoint = Amazon.RegionEndpoint.APSouth1 });
        Store(x => x.Client = client).Dispose();
        await Store(x => x.Client = client).SaveAsync(TestPictures.Upload(), Ct);
    }

    [Theory]
    [InlineData("Bucket", null, "Bucket is required")]
    [InlineData("SecretKey", null, "go together")]
    [InlineData("ServiceUrl", "http://minio.internal:9000", "https only")]
    [InlineData("ServiceUrl", "ftp://minio.example.com", "ServiceUrl must be")]
    [InlineData("PublicBaseUrl", "http://cdn.example.com", "PublicBaseUrl must be")]
    [InlineData("PublicBaseUrl", "https://cdn.example.com/?a=b", "PublicBaseUrl must be")]
    [InlineData("KeyPrefix", "/", "KeyPrefix must be")]
    [InlineData("KeyPrefix", "a/../b", "KeyPrefix must be")]
    [InlineData("SignedUrlDays", "8", "SignedUrlDays must be")]
    [InlineData("SignedUrlDays", "0", "SignedUrlDays must be")]
    public async Task A_wrong_setting_is_named_without_showing_secrets(string setting, string? value, string message)
    {
        var values = new Dictionary<string, string?> { ["Bucket"] = "pictures", ["Region"] = "ap-south-1", ["AccessKey"] = "the-access-key", ["SecretKey"] = "the-secret-key" };
        values[setting] = value;
        await using var services = Services(values);

        var error = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IPushImageStore>());
        Assert.Contains(message, Assert.Single(error.Failures), StringComparison.Ordinal);
        Assert.Contains("PushCampaigns:Images:S3:", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("the-", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Storage_on_a_private_network_may_be_http_when_the_public_address_is_https()
    {
        var options = new S3ImageStoreOptions { Bucket = "pictures", ServiceUrl = new Uri("http://minio.internal:9000"), PublicBaseUrl = new Uri("https://cdn.example.com") };
        Assert.True(new S3ImageStoreOptionsValidator().Validate(null, options).Succeeded);
    }

    private static S3ImageStore Store(Action<S3ImageStoreOptions>? configure = null, RecordingLogger<S3ImageStore>? logger = null)
    {
        var options = new S3ImageStoreOptions { Bucket = "pictures", Region = "ap-south-1", AccessKey = "key", SecretKey = "secret" };
        configure?.Invoke(options);
        // Signed addresses are measured against the SDK's own clock, so those tests use the real time.
        TimeProvider time = options.KeyPrefix.Contains("shop", StringComparison.Ordinal) ? new KeyClock() : TimeProvider.System;
        return new S3ImageStore(Options.Create(options), logger ?? new RecordingLogger<S3ImageStore>(), time);
    }

    private static AmazonS3Client Client(RecordingHandler handler, AmazonS3Config config)
    {
        config.HttpClientFactory = new HandlerFactory(handler);
        return new AmazonS3Client(new BasicAWSCredentials("key", "secret"), config);
    }

    private static ServiceProvider Services(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(x => S3ImageStoreOptions.SectionName + ":" + x.Key, x => x.Value)).Build();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<IPushImageStore>(new EarlierStore());
        services.AddPushCampaigns().AddS3ImageStore(configuration.GetSection(S3ImageStoreOptions.SectionName));
        return services.BuildServiceProvider();
    }

    private sealed class EarlierStore : IPushImageStore
    {
        public Task<string> SaveAsync(PushImageUpload upload, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Uri> GetUrlAsync(string key, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}

/// <summary>January first (so a key's month has a zero in front), then the real time for signing.</summary>
internal sealed class KeyClock : TimeProvider
{
    private int _calls;

    public override DateTimeOffset GetUtcNow() =>
        Interlocked.Increment(ref _calls) <= 2 ? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) : DateTimeOffset.UtcNow;
}

internal sealed class HandlerFactory(HttpMessageHandler handler) : HttpClientFactory
{
    public override HttpClient CreateHttpClient(IClientConfig clientConfig) => new(handler, disposeHandler: false);

    public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;
}
