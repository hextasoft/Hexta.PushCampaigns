using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.Internal;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Images.S3.Internal;

/// <summary>Checks <see cref="S3ImageStoreOptions"/> at start-up, without calling the storage.</summary>
internal sealed class S3ImageStoreOptionsValidator : IValidateOptions<S3ImageStoreOptions>
{
    private const string Section = S3ImageStoreOptions.SectionName;

    public ValidateOptionsResult Validate(string? name, S3ImageStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(options.Bucket))
        {
            failures.Add($"{Section}:Bucket is required.");
        }

        if (string.IsNullOrWhiteSpace(options.AccessKey) != string.IsNullOrWhiteSpace(options.SecretKey))
        {
            failures.Add($"{Section}:AccessKey and {Section}:SecretKey go together: set both, or neither to use the usual AWS credentials.");
        }

        if (options.ServiceUrl is { } serviceUrl)
        {
            if (!serviceUrl.IsAbsoluteUri || (serviceUrl.Scheme != Uri.UriSchemeHttps && serviceUrl.Scheme != Uri.UriSchemeHttp))
            {
                failures.Add($"{Section}:ServiceUrl must be an absolute https address, such as \"https://minio.example.com\".");
            }
            else if (serviceUrl.Scheme == Uri.UriSchemeHttp && options.PublicBaseUrl is null && options.Client is null)
            {
                failures.Add($"{Section}:ServiceUrl is http, but phones download pictures over https only. Use an https address, or set {Section}:PublicBaseUrl to the bucket's public https address.");
            }
        }

        ImageStoreRules.Check(failures, Section, options.PublicBaseUrl, options.KeyPrefix, options.SignedUrlDays, PushImageKeys.IsValid);
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
