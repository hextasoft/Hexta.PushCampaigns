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

        try
        {
            await _s3.PutObjectAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested && S3Errors.From(error) is { } problem)
        {
            throw problem;
        }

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
        var signed = await SignAsync(key, cancellationToken).ConfigureAwait(false);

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

    /// <summary>
    /// Throws when the bucket doesn't exist, the keys are refused or the storage can't be reached. Lists one picture,
    /// which credentials that may only upload are not allowed to do; that is logged and is not a failure.
    /// </summary>
    public Task CheckAsync(CancellationToken cancellationToken) => ImageStoreFailures.CheckAsync(
        async limited =>
        {
            try
            {
                await _s3.ListObjectsV2Async(
                    new ListObjectsV2Request { BucketName = _options.Bucket, Prefix = _options.KeyPrefix.Trim('/') + "/", MaxKeys = 1 },
                    limited).ConfigureAwait(false);
            }
            catch (AmazonS3Exception error) when (error.ErrorCode == "AccessDenied")
            {
                S3ImageStoreLog.NotChecked(_logger);
            }
            catch (Exception error) when (!limited.IsCancellationRequested && S3Errors.From(error) is { } problem)
            {
                throw problem;
            }
        },
        S3Errors.Unavailable,
        cancellationToken);

    public void Dispose()
    {
        if (_options.Client is null)
        {
            _s3.Dispose();
        }
    }

    private async Task<Uri> SignAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            return new Uri(await _s3.GetPreSignedURLAsync(new GetPreSignedUrlRequest
            {
                BucketName = _options.Bucket,
                Key = key,
                Verb = HttpVerb.GET,
                Protocol = Protocol.HTTPS,
                // A little under the limit, so a small clock difference can't take it over the 7 days S3 allows.
                Expires = _time.GetUtcNow().UtcDateTime.AddDays(_options.SignedUrlDays).AddMinutes(-5),
            }).ConfigureAwait(false));
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested && S3Errors.From(error) is { } problem)
        {
            throw problem;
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

        try
        {
            return string.IsNullOrWhiteSpace(options.AccessKey)
                ? new AmazonS3Client(config)
                : new AmazonS3Client(new BasicAWSCredentials(options.AccessKey.Trim(), options.SecretKey!.Trim()), config);
        }
        catch (AmazonClientException) when (region is null && options.ServiceUrl is null)
        {
            // Only the SDK knows whether AWS_REGION, a profile or the server gives a region, so the validator can't check it.
            throw new OptionsValidationException(
                Options.DefaultName,
                typeof(S3ImageStoreOptions),
                [$"{S3ImageStoreOptions.SectionName}:Region is required for Amazon S3, because no usual AWS setting (AWS_REGION, a profile) gives one. For MinIO, R2 or other storage set {S3ImageStoreOptions.SectionName}:ServiceUrl."]);
        }
    }
}

/// <summary>Messages without keys, addresses or credentials.</summary>
internal static partial class S3ImageStoreLog
{
    [LoggerMessage(301, LogLevel.Warning, "S3 picture store: picture addresses are signed with temporary AWS credentials (an IAM role). They stop working when those credentials end, often within hours, and are long. Set PushCampaigns:Images:S3:PublicBaseUrl, or sign with a long-lived access key")]
    public static partial void TemporaryCredentials(ILogger logger);

    [LoggerMessage(302, LogLevel.Warning, "S3 picture store: a campaign uses a picture key outside PushCampaigns:Images:S3:KeyPrefix, so its address was not signed and the picture may not show")]
    public static partial void NotOwnKey(ILogger logger);

    [LoggerMessage(303, LogLevel.Information, "S3 picture store: the start-up check could not look into the bucket, because the credentials may not list it (s3:ListBucket). Uploads can still work")]
    public static partial void NotChecked(ILogger logger);
}
