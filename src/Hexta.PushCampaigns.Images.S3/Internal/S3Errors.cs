using Amazon.Runtime;
using Amazon.S3;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.Internal;

namespace Hexta.PushCampaigns.Images.S3.Internal;

/// <summary>Turns the AWS SDK's errors into <see cref="PushImageStoreException"/>, with messages that name the setting to correct.</summary>
internal static class S3Errors
{
    private const string Section = S3ImageStoreOptions.SectionName;

    /// <summary>The storage's error, or null when it is not one (a programming mistake keeps its own type).</summary>
    public static PushImageStoreException? From(Exception error)
    {
        if (error is AmazonServiceException { ErrorCode: { Length: > 0 } code } service)
        {
            return FromCode(code, (int)service.StatusCode, service);
        }

        if (ImageStoreFailures.IsConnectionProblem(error) || error is AmazonServiceException { StatusCode: 0 })
        {
            return Unavailable(error);
        }

        return error switch
        {
            AmazonServiceException other => FromCode(null, (int)other.StatusCode, other),
            AmazonClientException => New(
                PushImageStoreErrorReason.AccessDenied,
                $"No usable AWS credentials were found. Set {Section}:AccessKey and {Section}:SecretKey, or give the server an IAM role or profile.",
                null,
                error),
            _ => null,
        };
    }

    public static PushImageStoreException Unavailable(Exception error) => New(
        PushImageStoreErrorReason.Unavailable,
        $"The S3 storage could not be reached. Check that it is running and that {Section}:ServiceUrl or {Section}:Region is right.",
        null,
        error);

    private static PushImageStoreException FromCode(string? code, int status, Exception error) => code switch
    {
        "NoSuchBucket" => New(
            PushImageStoreErrorReason.StorageNotFound,
            $"The S3 bucket was not found. Create it, or correct {Section}:Bucket.",
            code,
            error),
        "InvalidBucketName" => New(
            PushImageStoreErrorReason.StorageNotFound,
            $"That is not a valid S3 bucket name. Correct {Section}:Bucket.",
            code,
            error),
        "InvalidAccessKeyId" or "SignatureDoesNotMatch" => New(
            PushImageStoreErrorReason.AccessDenied,
            $"S3 refused the keys. Correct {Section}:AccessKey and {Section}:SecretKey.",
            code,
            error),
        "ExpiredToken" or "InvalidToken" or "TokenRefreshRequired" => New(
            PushImageStoreErrorReason.AccessDenied,
            "S3 refused the temporary AWS credentials: they have ended or are not valid. Renew them.",
            code,
            error),
        "RequestTimeTooSkewed" => New(
            PushImageStoreErrorReason.AccessDenied,
            "S3 refused the request because this server's clock is wrong. Correct the server's time.",
            code,
            error),
        "PermanentRedirect" or "TemporaryRedirect" or "AuthorizationHeaderMalformed" or "IllegalLocationConstraintException" => New(
            PushImageStoreErrorReason.Unknown,
            $"The S3 bucket is in another region. Correct {Section}:Region.",
            code,
            error),
        "SlowDown" or "RequestTimeout" => Busy(code, error),
        _ when status is 401 or 403 => New(
            PushImageStoreErrorReason.AccessDenied,
            "S3 refused access to the bucket. Allow the credentials s3:PutObject and s3:GetObject on the picture folder.",
            code,
            error),
        _ when ImageStoreFailures.IsUnavailable(status) => Busy(code, error),
        _ => New(PushImageStoreErrorReason.Unknown, $"S3 refused the request ({code ?? "no code"}, HTTP {status}).", code, error),
    };

    private static PushImageStoreException Busy(string? code, Exception error) =>
        New(PushImageStoreErrorReason.Unavailable, "The S3 storage is busy or has an outage. Try again later.", code, error);

    private static PushImageStoreException New(PushImageStoreErrorReason reason, string message, string? code, Exception error) =>
        new(reason, message, error) { Store = "S3", ErrorCode = code };
}
