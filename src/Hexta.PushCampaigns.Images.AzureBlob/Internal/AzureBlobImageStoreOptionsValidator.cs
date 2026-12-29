using Azure.Storage.Blobs;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.Internal;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Images.AzureBlob.Internal;

/// <summary>Checks <see cref="AzureBlobImageStoreOptions"/> at start-up, without calling the storage.</summary>
internal sealed class AzureBlobImageStoreOptionsValidator : IValidateOptions<AzureBlobImageStoreOptions>
{
    private const string Section = AzureBlobImageStoreOptions.SectionName;

    public ValidateOptionsResult Validate(string? name, AzureBlobImageStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var failures = new List<string>();
        var client = options.ContainerClient;
        if (client is null)
        {
            if (string.IsNullOrWhiteSpace(options.ConnectionString))
            {
                failures.Add($"{Section}:ConnectionString is required, or set ContainerClient in code (for example with a managed identity).");
            }

            if (string.IsNullOrWhiteSpace(options.Container))
            {
                failures.Add($"{Section}:Container is required.");
            }

            if (failures.Count == 0)
            {
                client = Parse(options);
                if (client is null)
                {
                    failures.Add($"{Section}:ConnectionString is not a valid Azure Storage connection string.");
                }
                else if (options.PublicBaseUrl is null && !client.CanGenerateSasUri)
                {
                    failures.Add($"{Section}:ConnectionString has no account key, so picture addresses can't be signed. Use one with AccountKey, or set {Section}:PublicBaseUrl.");
                }
            }
        }

        if (client is not null && options.PublicBaseUrl is null && client.Uri.Scheme != Uri.UriSchemeHttps)
        {
            failures.Add($"{Section}: the storage address is http, but phones download pictures over https only. Use https, or set {Section}:PublicBaseUrl to the container's public https address.");
        }

        ImageStoreRules.Check(failures, Section, options.PublicBaseUrl, options.KeyPrefix, options.SignedUrlDays, PushImageKeys.IsValid);
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static BlobContainerClient? Parse(AzureBlobImageStoreOptions options)
    {
        try
        {
            return new BlobContainerClient(options.ConnectionString, options.Container);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or InvalidOperationException)
        {
            return null; // the SDK's message can repeat parts of the connection string, so it isn't passed on
        }
    }
}
