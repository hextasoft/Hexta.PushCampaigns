using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Images.S3.Internal;

/// <summary>Keeps uploaded pictures in S3-compatible storage. Thread-safe.</summary>
internal sealed class S3ImageStore : IPushImageStore, IDisposable
{
    private readonly S3ImageStoreOptions _options;
    private readonly ILogger<S3ImageStore> _logger;
    private readonly TimeProvider _time;
    private readonly IAmazonS3 _s3;
    private int _temporaryWarned;

    public S3ImageStore(IOptions<S3ImageStoreOptions> options, ILogger<S3ImageStore> logger, TimeProvider time)
    {
        _options = options.Value;
        _logger = logger;
        _time = time;
        _s3 = _options.Client ?? CreateClient(_options);
    }

    public async Task<string> SaveAsync(PushImageUpload upload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);
        var key = ImageStoreRules.NewKey(_options.KeyPrefix, upload.Extension, _time.GetUtcNow());
        var request = new PutObjectRequest
        {
            BucketName = _options.Bucket,
            Key = key,
            InputStream = upload.Content,
            ContentType = upload.ContentType,
            AutoCloseStream = false,
        };
        request.Headers.CacheControl = ImageStoreRules.CacheControl;
        if (!string.IsNullOrEmpty(_s3.Config.ServiceURL))
        {
            // Cloudflare R2 and some other S3-compatible storage refuse the SDK's streamed signature and its trailing
            // checksum. The whole picture is signed instead, which every S3 storage accepts and which also protects it.
            request.UseChunkEncoding = false;
            request.DisableDefaultChecksumValidation = true;
        }

        await _s3.PutObjectAsync(request, cancellationToken).ConfigureAwait(false);
        return key;
    }

    public async Task<Uri> GetUrlAsync(string key, CancellationToken cancellationToken)
    {
        if (!PushImageKeys.IsValid(key))
        {
            throw new ArgumentException("Not a picture key.", nameof(key));
        }

        if (_options.PublicBaseUrl is { } publicBaseUrl)
        {
            return ImageStoreRules.PublicUrl(publicBaseUrl, key);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var signed = new Uri(await _s3.GetPreSignedURLAsync(new GetPreSignedUrlRequest
        {
            BucketName = _options.Bucket,
            Key = key,
            Verb = HttpVerb.GET,
            Protocol = Protocol.HTTPS,
            // A little under the limit, so a small clock difference can't take it over the 7 days S3 allows.
            Expires = _time.GetUtcNow().UtcDateTime.AddDays(_options.SignedUrlDays).AddMinutes(-5),
        }).ConfigureAwait(false));

        if (!ImageStoreRules.IsOwnKey(_options.KeyPrefix, key))
        {
            // Not thrown: one odd key must not stop a campaign or the campaign list. Unsigned, a private file stays private.
            S3ImageStoreLog.NotOwnKey(_logger);
            return new Uri(signed.GetLeftPart(UriPartial.Path));
        }

        if (signed.Query.Contains("X-Amz-Security-Token", StringComparison.OrdinalIgnoreCase)
            && Interlocked.Exchange(ref _temporaryWarned, 1) == 0)
        {
            S3ImageStoreLog.TemporaryCredentials(_logger);
        }

        return signed;
    }

    public void Dispose()
    {
        if (_options.Client is null)
        {
            _s3.Dispose();
        }
    }

    private static AmazonS3Client CreateClient(S3ImageStoreOptions options)
    {
        var config = new AmazonS3Config { ForcePathStyle = options.ForcePathStyle };
        var region = string.IsNullOrWhiteSpace(options.Region) ? null : options.Region.Trim();
        if (options.ServiceUrl is { } serviceUrl)
        {
            config.ServiceURL = serviceUrl.AbsoluteUri;
            config.AuthenticationRegion = region
                ?? (serviceUrl.Host.EndsWith(".r2.cloudflarestorage.com", StringComparison.OrdinalIgnoreCase) ? "auto" : "us-east-1");
        }
        else if (region is not null)
        {
            config.RegionEndpoint = RegionEndpoint.GetBySystemName(region);
        }

        return string.IsNullOrWhiteSpace(options.AccessKey)
            ? new AmazonS3Client(config)
            : new AmazonS3Client(new BasicAWSCredentials(options.AccessKey.Trim(), options.SecretKey!.Trim()), config);
    }
}

/// <summary>Messages without keys, addresses or credentials.</summary>
internal static partial class S3ImageStoreLog
{
    [LoggerMessage(301, LogLevel.Warning, "S3 picture store: picture addresses are signed with temporary AWS credentials (an IAM role). They stop working when those credentials end, often within hours, and are long. Set PushCampaigns:Images:S3:PublicBaseUrl, or sign with a long-lived access key")]
    public static partial void TemporaryCredentials(ILogger logger);

    [LoggerMessage(302, LogLevel.Warning, "S3 picture store: a campaign uses a picture key outside PushCampaigns:Images:S3:KeyPrefix, so its address was not signed and the picture may not show")]
    public static partial void NotOwnKey(ILogger logger);
}
