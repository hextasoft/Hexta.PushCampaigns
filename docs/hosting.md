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
| A folder on your server | [`.AddLocalFolderImageStore(…)`](../README.md#local-disk) and serve that folder at that address (`app.UseStaticFiles`, nginx, …). Several servers: use a shared disk |
| Amazon S3, MinIO, Cloudflare R2, or any S3-compatible storage | Add the package `Hexta.PushCampaigns.Images.S3` and call `.AddS3ImageStore(…)`: [how](#example-s3-minio-r2) |
| Azure Blob Storage | Add the package `Hexta.PushCampaigns.Images.AzureBlob` and call `.AddAzureBlobImageStore(…)`: [how](#example-azure-blob-storage) |
| Anything else (Google Cloud Storage, a database, …) | Implement `IPushImageStore`: two methods, `SaveAsync` (keep the picture, return a key) and `GetUrlAsync` (key → https address) |

Then make the pictures reachable, in one of two ways:

- **Public folder:** make only the picture folder publicly readable (S3/MinIO bucket policy on that prefix, a
  pictures-only Azure container with anonymous *blob* access, or a CDN in front). Keep everything else private.
- **Signed addresses:** keep the storage private and give each send an address that works for up to 7 days. The S3 and
  Azure packages do this when `PublicBaseUrl` is not set; a store of your own returns one from `GetUrlAsync`.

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
- **Sign only your own keys.** Keys come back from the campaign editor, so a store that signs any key could give out a
  link to another private file. Check that the key starts with your picture folder (the S3 and Azure packages do).
- Pictures are kept as long as campaigns use them. The package never deletes them.

## Example: S3, MinIO, R2

From version 0.10.0. The bucket must exist already.

```bash
dotnet add package Hexta.PushCampaigns.Images.S3
```

```csharp
builder.Services.AddPushCampaigns()
    // ...
    .AddS3ImageStore(builder.Configuration.GetSection("PushCampaigns:Images:S3"));
```

Settings under `PushCampaigns:Images:S3`:

```jsonc
// Amazon S3. Without AccessKey and SecretKey, the usual AWS credentials are used (environment, profile, IAM role)
{ "Bucket": "my-bucket", "Region": "ap-south-1", "PublicBaseUrl": "https://cdn.example.com/" }

// MinIO
{ "Bucket": "my-bucket", "ServiceUrl": "https://minio.example.com", "ForcePathStyle": true, "AccessKey": "…", "SecretKey": "…" }

// Cloudflare R2
{ "Bucket": "my-bucket", "ServiceUrl": "https://<account id>.r2.cloudflarestorage.com", "AccessKey": "…", "SecretKey": "…",
  "PublicBaseUrl": "https://pictures.example.com/" }
```

| Setting | Default | What it does |
|---|---|---|
| `Bucket` | required | The bucket |
| `Region` | the usual AWS settings | The region of an Amazon S3 bucket. Required when AWS_REGION, a profile or the server doesn't give one |
| `ServiceUrl` | Amazon S3 | The address of MinIO, R2 or other storage |
| `ForcePathStyle` | `false` | `true` for MinIO |
| `AccessKey`, `SecretKey` | the usual AWS credentials | Set both or neither. Keep `SecretKey` in a secret store or an environment variable |
| `PublicBaseUrl` | none | The bucket's public https address. Without it, the bucket stays private and each send gets a signed address |
| `KeyPrefix` | `push-campaigns` | The picture folder. Only pictures in it get signed addresses |
| `SignedUrlDays` | 7 | How long a signed address works, 1 to 7 |
| `CheckOnStart` | `false` | `true` stops the application at start-up when the bucket doesn't exist, the keys are refused or the storage can't be reached |

- **Permissions:** `s3:PutObject` on the picture folder, and `s3:GetObject` for signed addresses.
- **IAM roles:** signed addresses stop working when the role's temporary credentials end, so set `PublicBaseUrl`. The
  package logs a warning.
- **MinIO on a private network** may use an `http` `ServiceUrl` if `PublicBaseUrl` is https.
- **Your own client:** `.AddS3ImageStore(x => { x.Bucket = "my-bucket"; x.Client = myClient; })`.

## Example: Azure Blob Storage

From version 0.10.0. The container must exist already.

```bash
dotnet add package Hexta.PushCampaigns.Images.AzureBlob
```

```csharp
builder.Services.AddPushCampaigns()
    // ...
    .AddAzureBlobImageStore(builder.Configuration.GetSection("PushCampaigns:Images:AzureBlob"));
```

| Setting under `PushCampaigns:Images:AzureBlob` | Default | What it does |
|---|---|---|
| `ConnectionString` | required | The storage account's connection string, with its account key. Keep it in a secret store or an environment variable |
| `Container` | required | The container |
| `PublicBaseUrl` | none | The container's public https address. Without it, the container stays private and each send gets a signed address (SAS) |
| `KeyPrefix` | `push-campaigns` | The picture folder. Only pictures in it get signed addresses |
| `SignedUrlDays` | 7 | How long a signed address works, 1 to 7 |
| `CheckOnStart` | `false` | `true` stops the application at start-up when the container doesn't exist, the credentials are refused or the storage can't be reached |

**With a managed identity** (no stored key), add the `Azure.Identity` package and pass your own client:

```csharp
.AddAzureBlobImageStore(x => x.ContainerClient = new BlobContainerClient(
    new Uri("https://example.blob.core.windows.net/pictures"), new DefaultAzureCredential()))
```

Give the identity the roles **Storage Blob Data Contributor** (on the container) and, for signed addresses, **Storage Blob
Delegator** (on the storage account).

## When the storage fails

Missing or wrong settings stop the application at start-up with an `OptionsValidationException` that names the setting.
Everything the storage itself refuses is a `PushImageStoreException`, for S3 and Azure alike:

| `Reason` | Usual cause | Editor's answer |
|---|---|---|
| `StorageNotFound` | The bucket or container doesn't exist, or its name is wrong | 502 |
| `AccessDenied` | Wrong or ended keys, missing permissions, a firewall, a wrong server clock | 502 |
| `Unavailable` | No connection, a wrong address, an outage | 503 |
| `Unknown` | Anything else, such as a wrong region. See the message and `ErrorCode` | 502 |

- **Where to look:** log event 220 (error) says what to correct. The editor shows only a plain message.
- **Campaigns stay usable.** While the storage fails, campaigns can still be saved and read; an address that can't be made
  is left out (log event 221).
- **A campaign that is due** and can't get its picture address is not sent without the picture. It waits and is tried
  again about every 5 minutes within `Campaigns:Dispatcher:RetryMinutes` (default 60; log event 109). After that,
  everyone still to receive it is recorded as failed ("The picture could not be prepared", with the store's reason) and
  the campaign is finished (log event 110), so it never stays "sending". This can only happen with a managed identity,
  an IAM role or a store of your own; other addresses are made without asking anyone.
- **`CheckOnStart`** lists one picture (S3) or reads the container's properties (Azure). Credentials that may only upload
  can't do that; the check then logs event 303 or 402 and the application starts.

## Moving from the examples in 0.9.3 and earlier

Version 0.9.3 had S3 and Azure classes to copy. They keep working. To use a package instead, replace
`.AddImageStore<…>()` with the line above and delete the class. The picture folder is the same (`push-campaigns/`; the
local folder and memory stores use `campaigns/` instead), so no
file has to move. If you changed the folder in your copy, set `KeyPrefix` to it.
