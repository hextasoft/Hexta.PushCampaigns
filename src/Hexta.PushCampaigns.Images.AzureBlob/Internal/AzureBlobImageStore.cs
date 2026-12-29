using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Azure.Storage.Sas;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Images.AzureBlob.Internal;

/// <summary>Keeps uploaded pictures in Azure Blob Storage. Thread-safe.</summary>
internal sealed class AzureBlobImageStore : IPushImageStore, IDisposable
{
    // A new delegation key is asked for this often, so an address always works for nearly all of SignedUrlDays.
    private static readonly TimeSpan DelegationKeyReuse = TimeSpan.FromHours(1);

    private readonly AzureBlobImageStoreOptions _options;
    private readonly ILogger<AzureBlobImageStore> _logger;
    private readonly TimeProvider _time;
    private readonly BlobContainerClient _container;
    private readonly SemaphoreSlim _delegationLock = new(1, 1);
    private Delegation? _delegation;

    public AzureBlobImageStore(IOptions<AzureBlobImageStoreOptions> options, ILogger<AzureBlobImageStore> logger, TimeProvider time)
    {
        _options = options.Value;
        _logger = logger;
        _time = time;
        _container = _options.ContainerClient ?? new BlobContainerClient(_options.ConnectionString, _options.Container);
    }

    public async Task<string> SaveAsync(PushImageUpload upload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);
        var key = ImageStoreRules.NewKey(_options.KeyPrefix, upload.Extension, _time.GetUtcNow());
        try
        {
            await _container.GetBlobClient(key).UploadAsync(
                upload.Content,
                new BlobUploadOptions
                {
                    HttpHeaders = new BlobHttpHeaders { ContentType = upload.ContentType, CacheControl = ImageStoreRules.CacheControl },
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested && AzureBlobErrors.From(error) is { } problem)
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

        var blob = _container.GetBlobClient(key);
        if (!ImageStoreRules.IsOwnKey(_options.KeyPrefix, key))
        {
            // Not thrown: one odd key must not stop a campaign or the campaign list. Unsigned, a private file stays private.
            AzureBlobImageStoreLog.NotOwnKey(_logger);
            return new Uri(blob.Uri.GetLeftPart(UriPartial.Path));
        }

        if (blob.CanGenerateSasUri)
        {
            return blob.GenerateSasUri(Sas(key, _time.GetUtcNow().AddDays(_options.SignedUrlDays)));
        }

        // No account key (a managed identity): sign with a key Azure gives to that identity.
        var delegation = await GetDelegationAsync(cancellationToken).ConfigureAwait(false);
        return new BlobUriBuilder(blob.Uri)
        {
            Sas = Sas(key, delegation.ExpiresOn).ToSasQueryParameters(delegation.Key, _container.AccountName),
        }.ToUri();
    }

    /// <summary>
    /// Throws when the container doesn't exist, the credentials are refused or the storage can't be reached. Credentials
    /// that may only upload are not allowed to look at the container; that is logged and is not a failure.
    /// </summary>
    public Task CheckAsync(CancellationToken cancellationToken) => ImageStoreFailures.CheckAsync(
        async limited =>
        {
            try
            {
                await _container.GetPropertiesAsync(cancellationToken: limited).ConfigureAwait(false);
            }
            catch (RequestFailedException error) when (error.ErrorCode is "AuthorizationPermissionMismatch" or "AuthorizationResourceTypeMismatch")
            {
                AzureBlobImageStoreLog.NotChecked(_logger);
            }
            catch (Exception error) when (!limited.IsCancellationRequested && AzureBlobErrors.From(error) is { } problem)
            {
                throw problem;
            }
        },
        AzureBlobErrors.Unavailable,
        cancellationToken);

    public void Dispose() => _delegationLock.Dispose();

    private BlobSasBuilder Sas(string key, DateTimeOffset expiresOn) =>
        new(BlobSasPermissions.Read, expiresOn)
        {
            BlobContainerName = _container.Name,
            BlobName = key,
            Resource = "b",
            Protocol = SasProtocol.Https,
        };

    private async Task<Delegation> GetDelegationAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _delegation) is { } cached && cached.RenewAt > _time.GetUtcNow())
        {
            return cached;
        }

        await _delegationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _time.GetUtcNow();
            if (_delegation is { } current && current.RenewAt > now)
            {
                return current;
            }

            // Starts a little early, in case Azure's clock is behind ours, and is never longer than the 7 days Azure allows.
            var startsOn = now.AddMinutes(-5);
            var expiresOn = startsOn.AddDays(_options.SignedUrlDays);
            var key = await _container.GetParentBlobServiceClient()
                .GetUserDelegationKeyAsync(startsOn, expiresOn, cancellationToken).ConfigureAwait(false);
            var delegation = new Delegation(key.Value, expiresOn, now + DelegationKeyReuse);
            Volatile.Write(ref _delegation, delegation);
            return delegation;
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested && AzureBlobErrors.From(error) is { } problem)
        {
            throw problem;
        }
        finally
        {
            _delegationLock.Release();
        }
    }

    private sealed record Delegation(UserDelegationKey Key, DateTimeOffset ExpiresOn, DateTimeOffset RenewAt);
}

/// <summary>Messages without keys, addresses or credentials.</summary>
internal static partial class AzureBlobImageStoreLog
{
    [LoggerMessage(401, LogLevel.Warning, "Azure Blob picture store: a campaign uses a picture key outside PushCampaigns:Images:AzureBlob:KeyPrefix, so its address was not signed and the picture may not show")]
    public static partial void NotOwnKey(ILogger logger);

    [LoggerMessage(402, LogLevel.Information, "Azure Blob picture store: the start-up check could not look at the container, because the credentials may not read its properties. Uploads can still work")]
    public static partial void NotChecked(ILogger logger);
}
