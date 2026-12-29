# Going to production

The package keeps no files and runs no web server of its own. Before you send campaigns to real phones and browsers,
your application provides three things.

## In short

1. **An open-token key.** Set `PushCampaigns:Campaigns:Endpoints:OpenTokenKey` to a random secret of 32+ characters
   (`openssl rand -base64 48`). Keep it in a secret store or an environment variable and never change it.
   [Why](../README.md#the-open-token-key)
2. **Push keys.** Firebase credentials for phones, and a Web Push key pair for browsers.
   [Web Push keys](../README.md#web-push-keys)
3. **A place for pictures** (only if campaigns have pictures). Each picture needs a public **https** address that a
   phone can download **without signing in**. Pick your storage below.

If a picture can't be downloaded, nothing fails: the push simply arrives without it. So test one real push with a
picture before your first campaign.

## Pictures: pick your storage

**Pictures already online?** Then you need no store: give the campaign the picture's https address (`imageUrl`), from
any storage or CDN. The store below is for uploads from the editor.

| Your storage | What to do |
|---|---|
| A folder on your server | `.AddLocalFolderImageStore("/var/app/push-pictures", new Uri("https://example.com/push-pictures/"))` and serve that folder at that address (`app.UseStaticFiles`, nginx, …). Several servers: use a shared disk |
| Amazon S3, MinIO, Cloudflare R2, or any S3-compatible storage | Copy the [S3 example](#example-s3-minio-r2) and register it with `.AddImageStore<S3PushImageStore>()` |
| Azure Blob Storage | Copy the [Azure example](#example-azure-blob-storage) and register it with `.AddImageStore<AzureBlobPushImageStore>()` |
| Anything else (Google Cloud Storage, a database, …) | Implement `IPushImageStore`: two methods, `SaveAsync` (keep the picture, return a key) and `GetUrlAsync` (key → https address) |

Then make the pictures reachable, in one of two ways:

- **Public folder:** make only the picture folder publicly readable (S3/MinIO bucket policy on that prefix, a
  pictures-only Azure container with anonymous *blob* access, or a CDN in front). Keep everything else private.
- **Signed addresses:** keep the storage private and return a pre-signed URL or SAS from `GetUrlAsync`, valid for
  about 7 days. A new one is made for every send.

- **Signed addresses are long, and a push may only have about 4 KB.** Keep each under about 1,000 characters. Addresses
  signed with temporary AWS credentials (an IAM role) can be much longer and also stop working when the credentials
  end, so use a public folder or CDN, or sign with a long-lived key.
- **Signed R2 addresses** work only on `<account id>.r2.cloudflarestorage.com`, never on a custom domain.

**Behind a firewall, CDN or WAF that only allows listed paths?** Add the picture folder to it. Check with a missing
picture address: **404** means it gets through, **403** means it is still blocked.

> Cloudflare R2 with a custom domain makes the **whole bucket** public. Add a WAF rule that blocks every path except
> your picture folder (and any other public folders), and keep the bucket's `r2.dev` address disabled.

## Rules every picture store follows

- Addresses are **https**, absolute, and need no cookies or headers.
- The `Content-Type` is the picture's type (`upload.ContentType`), not `application/octet-stream`.
- Keys are unique per upload (a new GUID), at most 200 characters of letters, digits and `/ _ - .`
  (`PushImageKeys.IsValid` checks). Never build them from campaign text.
- Pictures are kept as long as campaigns use them. The package never deletes them.

## Example: S3, MinIO, R2

With the `AWSSDK.S3` package.

```csharp
using Amazon.S3;
using Amazon.S3.Model;
using Hexta.PushCampaigns.Campaigns;

public sealed record S3PushImageOptions(string Bucket, Uri? PublicBaseUrl); // PublicBaseUrl: https, ends with "/"

public sealed class S3PushImageStore(IAmazonS3 s3, S3PushImageOptions options) : IPushImageStore
{
    public async Task<string> SaveAsync(PushImageUpload upload, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var key = $"push-campaigns/{now:yyyy}/{now:MM}/{Guid.NewGuid():N}{upload.Extension}";
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = options.Bucket,
            Key = key,
            InputStream = upload.Content,
            ContentType = upload.ContentType,
            AutoCloseStream = false,
            DisablePayloadSigning = true,            // needed by Cloudflare R2 (https only)
            DisableDefaultChecksumValidation = true, // needed by Cloudflare R2
        }, cancellationToken);
        return key;
    }

    public Task<Uri> GetUrlAsync(string key, CancellationToken cancellationToken)
    {
        if (options.PublicBaseUrl is { } publicBaseUrl)
        {
            return Task.FromResult(new Uri(publicBaseUrl, key)); // public folder or CDN
        }

        var url = s3.GetPreSignedURL(new GetPreSignedUrlRequest // private bucket: signed for 7 days (the S3 maximum)
        {
            BucketName = options.Bucket,
            Key = key,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.AddDays(7),
        });
        return Task.FromResult(new Uri(url));
    }
}
```

Register the client for your storage:

```csharp
// Amazon S3: credentials and region from the usual AWS settings
builder.Services.AddSingleton<IAmazonS3>(new AmazonS3Client());

// MinIO
builder.Services.AddSingleton<IAmazonS3>(new AmazonS3Client(accessKey, secretKey,
    new AmazonS3Config { ServiceURL = "https://minio.example.com", ForcePathStyle = true }));

// Cloudflare R2
builder.Services.AddSingleton<IAmazonS3>(new AmazonS3Client(accessKey, secretKey,
    new AmazonS3Config { ServiceURL = "https://<account id>.r2.cloudflarestorage.com" }));

builder.Services.AddSingleton(new S3PushImageOptions("my-bucket", new Uri("https://cdn.example.com/")));
```

## Example: Azure Blob Storage

With the `Azure.Storage.Blobs` package and a container used only for campaign pictures.

```csharp
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using Hexta.PushCampaigns.Campaigns;

public sealed class AzureBlobPushImageStore(BlobContainerClient container) : IPushImageStore
{
    public async Task<string> SaveAsync(PushImageUpload upload, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var key = $"push-campaigns/{now:yyyy}/{now:MM}/{Guid.NewGuid():N}{upload.Extension}";
        await container.GetBlobClient(key).UploadAsync(upload.Content, new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = upload.ContentType },
        }, cancellationToken);
        return key;
    }

    // Anonymous blob read on the container: return container.GetBlobClient(key).Uri instead.
    // Private container (client made with the account key): a read-only SAS for 7 days.
    public Task<Uri> GetUrlAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(container.GetBlobClient(key).GenerateSasUri(BlobSasPermissions.Read, DateTimeOffset.UtcNow.AddDays(7)));
}
```

These examples are starting points, not part of the package. Add retries and logging as your application needs.
