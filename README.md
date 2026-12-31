# Hexta.PushCampaigns

Provider-agnostic push notification delivery for .NET, with Firebase Cloud Messaging (FCM) and Web Push (browsers,
without Firebase) as providers.

> **0.9.x.** The packages are on nuget.org and npm. The API may still change before 1.0.

**Going to production?** Read [Going to production](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/docs/hosting.md): the secret key, push keys, and where campaign
pictures are stored (a server folder, S3, MinIO, Cloudflare R2 or Azure Blob).

| Package | What it is |
|---|---|
| `Hexta.PushCampaigns` | The core: notification model, targets, results, validation, retry, dependency injection |
| `Hexta.PushCampaigns.Firebase` | The Firebase Cloud Messaging provider, built on the official Firebase Admin SDK |
| `Hexta.PushCampaigns.Campaigns` | Push campaigns driven by configuration: any language, personalisation, audiences, scheduling with quiet hours on each person's clock, weekly caps, opt-out, test sends, delivery reports |
| `Hexta.PushCampaigns.EntityFrameworkCore` | Keeps campaigns, devices, preferences and results in your own database through your own DbContext |
| `Hexta.PushCampaigns.AspNetCore` | Minimal-API endpoints for the campaign editor, apps and browsers ([HTTP API](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/docs/http-api.md)), and a background sender |
| `Hexta.PushCampaigns.Images.SkiaSharp` | Optional: resizes uploaded campaign pictures to 1024 × 512 JPEG |
| `Hexta.PushCampaigns.Images.S3` | Optional: keeps uploaded campaign pictures in Amazon S3, MinIO or Cloudflare R2 |
| `Hexta.PushCampaigns.Images.AzureBlob` | Optional: keeps uploaded campaign pictures in Azure Blob Storage |
| `Hexta.PushCampaigns.WebPush` | The Web Push provider for browsers (VAPID, RFC 8030/8291/8292), built on the .NET base class library with no third-party dependency |
| `hexta_push` (Flutter, git) | The phone side: channels, light and dark big pictures, tap to link, "delivered" and "opened" reports, registration ([clients/flutter/hexta_push](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/clients/flutter/hexta_push/README.md)) |
| `@hexta/push-campaigns-core` (npm) | Framework-free TypeScript for web clients: the HTTP shapes, a fetch client, the editor and report rules, picture planning and cropping, labels, and a browser Web Push subscribe helper ([clients/core](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/clients/core/README.md)) |
| `@hexta/push-campaigns` (npm, Angular) | The campaign pages for Angular: list, editor, delivery report ([clients/angular](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/clients/angular/projects/push-campaigns/README.md)) |
| `@hexta/push-campaigns-react` (npm, React) | The same pages for React 18 and 19, router-agnostic, with hooks ([clients/react](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/clients/react/README.md)) |

Target frameworks: .NET 8, .NET 10 and .NET 11.

## Usage

```csharp
builder.Services.AddPushCampaigns()
    .AddFirebase(builder.Configuration.GetSection("PushCampaigns:Firebase"));

var result = await push.SendAsync(
    PushNotification.ToDevice(deviceToken, title: "Order ready", body: "Your order #1042 is packed"),
    cancellationToken);
```

Browsers without Firebase, with Web Push (the device token is the browser's subscription JSON):

```csharp
builder.Services.AddPushCampaigns()
    .AddWebPush(builder.Configuration.GetSection("PushCampaigns:WebPush")); // Subject, PublicKey, PrivateKey (a secret)

var token = new WebPushSubscription(endpoint, p256dh, auth).ToToken();
var result = await push.SendAsync(PushNotification.ToDevice(token, title: "Order ready", body: "Your order #1042 is packed"), cancellationToken);
```

Samples: [Firebase](https://github.com/hextasoft/Hexta.PushCampaigns/tree/main/samples/Hexta.PushCampaigns.Sample.MinimalApi), [Web Push](https://github.com/hextasoft/Hexta.PushCampaigns/tree/main/samples/Hexta.PushCampaigns.Sample.WebPush).

## Web Push keys

Web Push signs every request with a VAPID key pair (`PushCampaigns:WebPush:PublicKey` and `PrivateKey`).

- **Generate a pair once** per environment, with `VapidKeyPair.Generate()` in code or the Web Push sample's
  `dotnet run -- generate-keys`.
- **The private key is a secret.** Put it in a secret store or an environment variable
  (`PushCampaigns__WebPush__PrivateKey`), never in a committed `appsettings` file.
- **The public key also goes to your web app**, which passes it to the browser when subscribing
  (`applicationServerKey`). It is not secret.
- **Keep the same keys.** A browser subscription is tied to the public key it was made with. If you change the keys,
  every existing subscription stops working and each browser has to subscribe again. The push services answer 403.
  The library removes a refused subscription (`ShouldRemoveToken`) only at a push service where your keys have
  already worked since the app started; anywhere else it reports an authentication failure, keeps the subscription
  and logs a warning, so a key mistake can't wipe your list. Use one pair per environment (development, staging,
  production) and keep it.

## Documentation

- [Going to production](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/docs/hosting.md)
- [Architecture](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/docs/architecture.md)
- [Public API design](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/docs/api-design.md)
- [Campaigns design](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/docs/campaigns-design.md) and [HTTP API](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/docs/http-api.md)
- [Architecture decision records](https://github.com/hextasoft/Hexta.PushCampaigns/tree/main/docs/adr)

## Campaigns

```csharp
builder.Services.AddPushCampaigns()
    .AddFirebase(builder.Configuration.GetSection("PushCampaigns:Firebase"))
    .AddCampaigns(builder.Configuration.GetSection("PushCampaigns:Campaigns"))
    .AddAudienceSource<MyAudience>()                 // who your users are and what you know about them
    .AddEntityFrameworkStore<MyDbContext>()          // modelBuilder.ApplyPushCampaigns(this) + a migration in your project
    .AddCampaignEndpoints<MyCallerResolver>()        // who is calling: see "The three classes you write"
    .AddCampaignDispatcherService();
    // Optional, in the same chain:
    // .AddWebPush(builder.Configuration.GetSection("PushCampaigns:WebPush"))   // browsers, without Firebase
    // .AddS3ImageStore(builder.Configuration.GetSection("PushCampaigns:Images:S3")) // picture uploads; every storage: see "Pictures"
    // .AddSkiaSharpImageProcessor()                                            // resizes uploaded pictures

app.MapPushCampaigns("/api/push");
```

`samples/Hexta.PushCampaigns.Sample.Campaigns` runs all of it on SQLite with seeded people and a provider that only
logs, so the Angular or React pages and the apps can be tried without keys: `cd samples/Hexta.PushCampaigns.Sample.Campaigns`,
`dotnet run`, then http://localhost:5180. See its README.

### The three classes you write

The package doesn't know your users, so `MyCallerResolver`, `MyAudience` and `MyDbContext` above are yours.

#### `MyCallerResolver`: who is calling?

`AddCampaignEndpoints<MyCallerResolver>()` registers what `MapPushCampaigns` needs. Your own sign-in runs first; the
resolver then tells the package who the signed-in person is. It has two methods:

| Method | The question | Return | `null` means |
|---|---|---|---|
| `GetSenderAsync` | May this person send campaigns? | `PushSender.Platform(userId)` for your own admins, or `PushSender.Tenant(tenantId, userId)` for a business sending to its customers | No: the editor's routes answer 403 |
| `GetAudienceMemberAsync` | Who is this person when receiving pushes? | `new PushAudienceMember(AudienceScope.Users, userId)`, or `AudienceScope.CustomersOf(tenantId)` for one business's customers | They can't receive: the device routes answer 403 |

```csharp
using System.Security.Claims;
using Hexta.PushCampaigns.AspNetCore;
using Hexta.PushCampaigns.Campaigns;

public sealed class MyCallerResolver : IPushCallerResolver
{
    // The campaign editor: only admins may send.
    public ValueTask<PushSender?> GetSenderAsync(HttpContext context, PushSenderKind? requested, CancellationToken cancellationToken)
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        PushSender? sender = userId is not null && context.User.IsInRole("admin") ? PushSender.Platform(userId) : null;
        return ValueTask.FromResult(sender);
    }

    // Apps and browsers: the signed-in user registers their own devices.
    public ValueTask<PushAudienceMember?> GetAudienceMemberAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        return ValueTask.FromResult(userId is null ? null : new PushAudienceMember(AudienceScope.Users, userId));
    }
}
```

A sender must also meet an authorization policy, `PlatformAdmin` by default (`TenantAdmin` for a tenant). Add it, and
sign-in, before mapping the routes:

```csharp
builder.Services.AddAuthorization(x => x.AddPolicy("PlatformAdmin", p => p.RequireRole("admin")));

app.UseAuthentication();
app.UseAuthorization();
app.MapPushCampaigns("/api/push");
```

- **Take ids from the signed-in user** (claims or your database), never from the request's body, query or headers.
  Otherwise one person could act as another.
- It is created per request, so it can use your DbContext.
- **Businesses that send to their own customers:** see the example with both kinds of sender in the
  [wiki](https://github.com/hextasoft/Hexta.PushCampaigns/wiki/HTTP-API#who-is-calling-the-caller-resolver).

#### `MyAudience`: who can receive campaigns?

It returns your users with their language, time zone and the facts campaigns can filter on. `RecipientId` must be the same
id the resolver returns.

```csharp
using System.Runtime.CompilerServices;
using Hexta.PushCampaigns.Campaigns;

public sealed class MyAudience : IPushAudienceSource
{
    public async IAsyncEnumerable<PushRecipient> GetRecipientsAsync(PushSender sender, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield(); // read your users from your database here
        yield return new PushRecipient(
            "u-1001",                                                    // your user id
            null,                                                        // tenant id (null: your own users)
            "en",                                                        // language
            new Dictionary<string, string?> { ["firstName"] = "Asha" },  // facts
            "Asia/Kolkata");                                             // time zone
    }

    public Task<IReadOnlyList<PushOption>> GetOptionsAsync(string dimensionKey, PushSender sender, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PushOption>>([]);
}
```

#### `MyDbContext`: where campaigns are stored

Your own DbContext with one extra line. Then add a migration: `dotnet ef migrations add AddPushCampaigns`.

```csharp
using Hexta.PushCampaigns.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

public sealed class MyDbContext(DbContextOptions<MyDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyPushCampaigns(this); // table names from PushCampaigns:Campaigns:Storage, or the defaults
    }
}
```

`ApplyPushCampaigns(this)` reads `PushCampaigns:Campaigns:Storage` (schema `push` and prefix `Push` by default) from the
application's settings. The older `ApplyPushCampaigns()` always uses the default names, whatever the settings say.

The whole set-up step by step: [Getting Started](https://github.com/hextasoft/Hexta.PushCampaigns/wiki/Getting-Started).

### The open-token key

Every campaign push carries a signed token so the app can report "opened" before sign-in finishes. Set
`PushCampaigns:Campaigns:Endpoints:OpenTokenKey` to a secret of at least 32 characters (for example
`openssl rand -base64 48`) in a secret store or an environment variable, and never change it once campaigns are out.
Start-up fails without it in every environment except **Development**, where the endpoints package uses a temporary
key for the process and logs a warning (opens of pushes sent before a restart can't be reported then).

### Devices

Apps and browsers register with `PUT /devices`; a registration that leaves out the language or time zone keeps the
stored ones. A browser subscription is always stored in one canonical form (`PushDeviceTokens`), so one browser is one
device. To copy devices from an older table of your own, use `IPushAudienceRegistry.ImportDeviceAsync`: it adds only
tokens it doesn't know and never brings back a device the push service said is gone.

### What a tap opens

Each text of a campaign can have a link: a key from your settings, or any `https` address. The editor offers the keys:

```json
"PushCampaigns": {
  "Campaigns": {
    "Links": [ { "Key": "plan", "Label": "Plan & billing", "Path": "/business/plan" } ],
    "LinkBaseUrl": "https://app.example.com"
  }
}
```

| Tapped on | What happens | What you write |
|---|---|---|
| Android and iPhone (`hexta_push`) | The app opens, also when it was closed, and `onLink` gets the key or address | Which screen each key opens |
| Browser | The push carries the finished address in `data.url`: `LinkBaseUrl` + `Path`, or only the path without `LinkBaseUrl`. When it is a full `https` address (an `https` link, or a key with `LinkBaseUrl` set), it is also the notification's link, so Angular's service worker (`ngsw-worker.js`) and Firebase open it on a tap without any code | One line in your own service worker |

Flutter, with your own router:

```dart
onLink: (link) => router.go(switch (link) {
  'plan' => '/business/plan',
  _ => '/home', // a key this version of the app doesn't know, or an https address
}),
holdLinksUntilReady: true, // the link waits until you call push.ready(), once sign-in and routing are set up
```

Browser, in the service worker:

```js
self.addEventListener('notificationclick', (event) => {
  event.notification.close();
  const data = event.notification.data || {};
  event.waitUntil(self.clients.openWindow(data.url || '/'));
});
```

A complete service worker, which also reports "delivered" and "opened":
[Angular, step 8](https://github.com/hextasoft/Hexta.PushCampaigns/wiki/Angular#8-add-the-service-worker) (the same file works
for React and plain pages). Without a link, the app just opens and the browser opens `/`. Old app versions stay installed
for a long time, so keep a default screen for keys they don't know. In browser pushes, read `data.url`, not `data.link`:
`data.link` holds the key for phones, and in browser pushes with a full address it holds that address instead.

### When a push fails

- **Passing problems** (rate limit, provider outage, network): the library tries again within seconds where that can help.
  If it isn't enough, a campaign keeps those people waiting and tries them again about every 5 minutes, or later when the
  provider asks for it, for up to an hour. The report says `waiting` meanwhile. People who already got the push don't get it
  again.
- **After that hour** they are recorded as failed, with the reason. Change the time with
  `PushCampaigns:Campaigns:Dispatcher:RetryMinutes` (default 60, at most 1,440; 0 records the failure at once).
- **Timeouts are not tried again**, because the push may have arrived.
- **Lasting problems** (a refused key or message) are recorded as failed at once. A device that is no longer
  registered stops getting campaigns until it registers again.

**When the Firebase settings are wrong**

| Mistake | What happens |
|---|---|
| No key, a missing or damaged key file, or the app's `google-services.json` instead of the key | The application stops at start-up, and the message names the setting |
| The key was deleted or disabled, or the server's clock is wrong | `AuthenticationFailed`; the devices are kept |
| The key may not send | `AuthorizationFailed`; the devices are kept |
| The key of another Firebase project | `AuthenticationFailed` (code `SenderIdMismatch`) and one warning in the log. The devices are kept as long as this key hasn't reached any device since start-up |

To find a refused key before the first campaign, set `"CheckOnStart": true` in `PushCampaigns:Firebase`. The application then
asks Firebase at start-up to check a message, without delivering it, and stops if Firebase refuses it or can't be reached.
It can't tell whether your devices belong to the key's project, so send yourself a test too.

For pushes you send yourself with `IPushNotificationService`, check `Error.IsRetryable` and `Error.RetryAfter` on each
delivery: only campaigns keep trying after the call returns.

### Pictures

There are two ways to give a campaign a picture:

- **A web address.** Set `imageUrl` (and `imageUrlDark` for dark mode) to any public `https` address: Cloudflare, MinIO,
  Azure Blob, AWS S3, a CDN or your website. It is sent as it is, and you need no image store.
- **An upload from the campaign editor.** This needs an image store: the place where uploaded pictures are kept.

**How an image store works**

1. An editor uploads a picture (`POST /images`). The server checks its type and size, and resizes it if
   `AddSkiaSharpImageProcessor()` is registered.
2. The store's `SaveAsync` keeps the file and returns a **key**, such as `campaigns/2026/12/9f0c….jpg` for the local
   folder and memory stores, or `push-campaigns/2026/12/9f0c….jpg` for S3 and Azure Blob (their `KeyPrefix`, default
   `push-campaigns`). The campaign remembers the key, not an address.
3. When the campaign is sent, the store's `GetUrlAsync` turns the key into an `https` address, which goes into the push.
   Signed addresses are therefore made fresh for every send.
4. The phone or browser downloads the picture from that address itself, **without signing in**. If it can't, the push
   arrives without the picture.
5. If the store can't give an address when the campaign is due (an outage), the campaign waits and is tried again about
   every 5 minutes within `Dispatcher:RetryMinutes` (default 60). After that, everyone still to receive it is recorded as
   failed with the reason "The picture could not be prepared", and the campaign is finished (log events 109 and 110).

**WebP and iPhones**

iPhones don't show WebP pictures in notifications. Without `AddSkiaSharpImageProcessor()`, the server therefore refuses a
WebP upload for senders whose campaigns reach iPhones (the platform, by default), and `GET /config` leaves `image/webp`
out of `image.types` for them. With the processor, every upload becomes a JPEG, so WebP is fine. A picture given as a web
address isn't checked: use JPEG or PNG for campaigns that reach iPhones.

**Choose a store**

| Where pictures are kept | Register | Included? | How phones reach the picture |
|---|---|---|---|
| A folder on your server | `.AddLocalFolderImageStore(folder, publicBaseUrl)` | Yes | Your application or web server serves the folder at `publicBaseUrl`. Several servers need a shared disk |
| Amazon S3, MinIO, Cloudflare R2 | `.AddS3ImageStore(…)` | Yes, in `Hexta.PushCampaigns.Images.S3`: [settings](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/docs/hosting.md#example-s3-minio-r2) | A public folder or CDN, or a signed address (up to 7 days) |
| Azure Blob Storage | `.AddAzureBlobImageStore(…)` | Yes, in `Hexta.PushCampaigns.Images.AzureBlob`: [settings](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/docs/hosting.md#example-azure-blob-storage) | A public container or CDN, or a signed address (SAS, up to 7 days) |
| Anything else (Google Cloud Storage, a database, …) | `.AddImageStore<MyImageStore>()` | You write it | The `https` address your `GetUrlAsync` returns |
| Memory | `.AddInMemoryImageStore(baseUrl)` | Yes | They can't: for tests only, and lost on restart |

**Examples**

Add one of these to the `AddPushCampaigns()` chain above. The bucket or container must exist already. Keep keys and
connection strings in a secret store or environment variables, for example `PushCampaigns__Images__S3__SecretKey`.

#### Local disk

```csharp
using Hexta.PushCampaigns;
using Microsoft.Extensions.FileProviders;

Directory.CreateDirectory("/var/app/push-pictures");
builder.Services.AddPushCampaigns()
    // ...
    .AddLocalFolderImageStore("/var/app/push-pictures", new Uri("https://example.com/push-pictures/"));

app.UseStaticFiles(new StaticFileOptions // the package saves the files; your application serves them
{
    FileProvider = new PhysicalFileProvider("/var/app/push-pictures"),
    RequestPath = "/push-pictures",
});
```

#### AWS S3, MinIO and Cloudflare R2

The same package and the same line for all three; only the settings differ.

```bash
dotnet add package Hexta.PushCampaigns.Images.S3
```

```csharp
builder.Services.AddPushCampaigns()
    // ...
    .AddS3ImageStore(builder.Configuration.GetSection("PushCampaigns:Images:S3"));
```

**AWS S3**, private bucket. Phones get a signed address, new for every send:

```json
{
  "PushCampaigns": {
    "Images": {
      "S3": {
        "Bucket": "my-bucket",
        "Region": "ap-south-1",
        "AccessKey": "<access key>",
        "SecretKey": "<secret key>"
      }
    }
  }
}
```

**AWS S3 with CloudFront** or another public address, using the server's IAM role instead of keys:

```json
{
  "PushCampaigns": {
    "Images": {
      "S3": {
        "Bucket": "my-bucket",
        "Region": "ap-south-1",
        "PublicBaseUrl": "https://cdn.example.com/"
      }
    }
  }
}
```

**MinIO:**

```json
{
  "PushCampaigns": {
    "Images": {
      "S3": {
        "Bucket": "my-bucket",
        "ServiceUrl": "https://minio.example.com",
        "ForcePathStyle": true,
        "AccessKey": "<access key>",
        "SecretKey": "<secret key>"
      }
    }
  }
}
```

**Cloudflare R2** with a custom domain. Leave `PublicBaseUrl` out for a private bucket with signed addresses:

```json
{
  "PushCampaigns": {
    "Images": {
      "S3": {
        "Bucket": "my-bucket",
        "ServiceUrl": "https://<account id>.r2.cloudflarestorage.com",
        "AccessKey": "<access key>",
        "SecretKey": "<secret key>",
        "PublicBaseUrl": "https://pictures.example.com/"
      }
    }
  }
}
```

A custom domain makes the whole R2 bucket public, so use a bucket that holds only pictures.

#### Azure Blob Storage

```bash
dotnet add package Hexta.PushCampaigns.Images.AzureBlob
```

```csharp
builder.Services.AddPushCampaigns()
    // ...
    .AddAzureBlobImageStore(builder.Configuration.GetSection("PushCampaigns:Images:AzureBlob"));
```

```json
{
  "PushCampaigns": {
    "Images": {
      "AzureBlob": {
        "ConnectionString": "<connection string>",
        "Container": "pictures"
      }
    }
  }
}
```

With a **managed identity** instead of a connection string (add the `Azure.Identity` package):

```csharp
using Azure.Identity;
using Azure.Storage.Blobs;

builder.Services.AddPushCampaigns()
    // ...
    .AddAzureBlobImageStore(x => x.ContainerClient = new BlobContainerClient(
        new Uri("https://example.blob.core.windows.net/pictures"), new DefaultAzureCredential()));
```

#### Any other storage

Write a class with two methods and register it with `.AddImageStore<MyImageStore>()` (`using Hexta.PushCampaigns;`):

```csharp
using Hexta.PushCampaigns.Campaigns;

public sealed class MyImageStore : IPushImageStore
{
    // Keep upload.Content with upload.ContentType, and return a new unique key.
    public Task<string> SaveAsync(PushImageUpload upload, CancellationToken cancellationToken) => ...;

    // Turn the key into the https address phones download from.
    public Task<Uri> GetUrlAsync(string key, CancellationToken cancellationToken) => ...;
}
```

#### When the storage fails

| Problem | What you get |
|---|---|
| A setting is missing or wrong | The application doesn't start. `OptionsValidationException` names the setting, for example "PushCampaigns:Images:S3:Bucket is required." |
| The bucket doesn't exist, access is refused, or the storage is down | `PushImageStoreException`, the same type for S3 and Azure. The message says what to correct and never shows your keys |

The upload route handles it for you: the editor gets a plain message (503 when the storage can't be reached, 502
otherwise) and your server log gets the details. In your own code:

```csharp
using Hexta.PushCampaigns.Campaigns;

try
{
    var key = await store.SaveAsync(upload, cancellationToken); // store is the IPushImageStore
}
catch (PushImageStoreException error) when (error.Reason == PushImageStoreErrorReason.Unavailable)
{
    // The storage is down or busy: try again later.
}
catch (PushImageStoreException error)
{
    // Reason: StorageNotFound, AccessDenied or Unknown.
    // Message: "The S3 bucket was not found. Create it, or correct PushCampaigns:Images:S3:Bucket."
    // ErrorCode: "NoSuchBucket". InnerException: the AWS or Azure error.
}
```

**Find mistakes at start-up:** set `"CheckOnStart": true` next to `Bucket` or `Container`. The application then stops at
start-up if the bucket doesn't exist, the keys are refused or the storage can't be reached. It is off by default, so a
short storage outage can't keep your application from starting.

**Your own store** can throw `PushImageStoreException` too, and gets the same handling.

**Good to know**

- **One store at a time.** If you register several, the last one is used. Before you change stores, copy the pictures to
  the new one under the same keys, or campaigns that still use them lose their pictures.
- **Without a store**, `POST /images` answers 501 and web addresses still work.
- **Pictures are never deleted** by the package.
- **Your own store must sign only its own keys**, because keys come back from the campaign editor.

Bucket access, firewalls and signed addresses: [Going to production](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/docs/hosting.md#pictures-pick-your-storage).

### Pictures on Linux

`Hexta.PushCampaigns.Images.SkiaSharp` uses SkiaSharp (MIT). Its native library comes in a separate package: on Linux
containers add `SkiaSharp.NativeAssets.Linux.NoDependencies` (no system fontconfig needed) to the application; Windows
and macOS get theirs with SkiaSharp.

## Building

```bash
dotnet build
dotnet test

# Line coverage of the core (Cobertura report)
dotnet test --project tests/Hexta.PushCampaigns.Tests -f net10.0 -- --coverage --coverage-output-format cobertura
```

The SDK version is pinned in `global.json` (see [ADR 0007](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/docs/adr/0007-sdk-and-ci-toolchain.md)).

## Support

Questions and bug reports: open an issue on GitHub, or email support@hextasoft.com.
Contributing: see [CONTRIBUTING.md](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/CONTRIBUTING.md); every change updates the wiki and docs too.
Please report security problems privately to the same address, not in a public issue.

## Licence

[MIT](https://github.com/hextasoft/Hexta.PushCampaigns/blob/main/LICENSE). Copyright (c) 2026 HextaSoft Digital Solutions.
