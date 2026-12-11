# Hexta.PushCampaigns

Provider-agnostic push notification delivery for .NET, with Firebase Cloud Messaging (FCM) and Web Push (browsers,
without Firebase) as providers.

> **0.9.x.** The packages are on nuget.org and npm. The API may still change before 1.0.

**Going to production?** Read [Going to production](docs/hosting.md): the secret key, push keys, and where campaign
pictures are stored (a server folder, S3, MinIO, Cloudflare R2 or Azure Blob).

| Package | What it is |
|---|---|
| `Hexta.PushCampaigns` | The core: notification model, targets, results, validation, retry, dependency injection |
| `Hexta.PushCampaigns.Firebase` | The Firebase Cloud Messaging provider, built on the official Firebase Admin SDK |
| `Hexta.PushCampaigns.Campaigns` | Push campaigns driven by configuration: any language, personalisation, audiences, scheduling with quiet hours on each person's clock, weekly caps, opt-out, test sends, delivery reports |
| `Hexta.PushCampaigns.EntityFrameworkCore` | Keeps campaigns, devices, preferences and results in your own database through your own DbContext |
| `Hexta.PushCampaigns.AspNetCore` | Minimal-API endpoints for the campaign editor, apps and browsers ([HTTP API](docs/http-api.md)), and a background sender |
| `Hexta.PushCampaigns.Images.SkiaSharp` | Optional: resizes uploaded campaign pictures to 1024 × 512 JPEG |
| `Hexta.PushCampaigns.WebPush` | The Web Push provider for browsers (VAPID, RFC 8030/8291/8292), built on the .NET base class library with no third-party dependency |
| `hexta_push` (Flutter, git) | The phone side: channels, light and dark big pictures, tap to link, "delivered" and "opened" reports, registration ([clients/flutter/hexta_push](clients/flutter/hexta_push/README.md)) |
| `@hexta/push-campaigns-core` (npm) | Framework-free TypeScript for web clients: the HTTP shapes, a fetch client, the editor and report rules, picture planning and cropping, labels, and a browser Web Push subscribe helper ([clients/core](clients/core/README.md)) |
| `@hexta/push-campaigns` (npm, Angular) | The campaign pages for Angular: list, editor, delivery report ([clients/angular](clients/angular/projects/push-campaigns/README.md)) |
| `@hexta/push-campaigns-react` (npm, React) | The same pages for React 18 and 19, router-agnostic, with hooks ([clients/react](clients/react/README.md)) |

Target frameworks: .NET 8, .NET 10 and .NET 11.

## Planned usage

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

Samples: [Firebase](samples/Hexta.PushCampaigns.Sample.MinimalApi), [Web Push](samples/Hexta.PushCampaigns.Sample.WebPush).

## Web Push keys

Web Push signs every request with a VAPID key pair (`PushCampaigns:WebPush:PublicKey` and `PrivateKey`).

- **Generate a pair once** per environment, with `VapidKeyPair.Generate()` in code or the Web Push sample's
  `dotnet run -- generate-keys`.
- **The private key is a secret.** Put it in a secret store or an environment variable
  (`PushCampaigns__WebPush__PrivateKey`), never in a committed `appsettings` file.
- **The public key also goes to your web app**, which passes it to the browser when subscribing
  (`applicationServerKey`). It is not secret.
- **Keep the same keys.** A browser subscription is tied to the public key it was made with. If you change the keys,
  every existing subscription stops working and each browser has to subscribe again. The push services answer 403,
  and a refused subscription is flagged for removal (`ShouldRemoveToken`). One guard: when a single send has at least
  two recipients that got an answer and every one of them was refused, the library treats it as a problem with your
  keys, reports an authentication failure and keeps them. A send to one browser at a time (campaigns send one
  notification per person) doesn't get that guard, so after a key change those browsers are removed. Use one pair per
  environment
  (development, staging, production) and keep it.

## Documentation

- [Going to production](docs/hosting.md)
- [Architecture](docs/architecture.md)
- [Public API design](docs/api-design.md)
- [Campaigns design](docs/campaigns-design.md) and [HTTP API](docs/http-api.md)
- [Architecture decision records](docs/adr/)

## Campaigns

```csharp
builder.Services.AddPushCampaigns()
    .AddFirebase(builder.Configuration.GetSection("PushCampaigns:Firebase"))
    .AddCampaigns(builder.Configuration.GetSection("PushCampaigns:Campaigns"))
    .AddAudienceSource<MyAudience>()                 // who your users are and what you know about them
    .AddEntityFrameworkStore<MyDbContext>()          // modelBuilder.ApplyPushCampaigns() + a migration in your project
    .AddCampaignEndpoints<MyCallerResolver>()
    .AddCampaignDispatcherService();

app.MapPushCampaigns("/api/push");
```

`samples/Hexta.PushCampaigns.Sample.Campaigns` runs all of it on SQLite with seeded people and a provider that only
logs, so the Angular or React pages and the apps can be tried without keys: `cd samples/Hexta.PushCampaigns.Sample.Campaigns`,
`dotnet run`, then http://localhost:5180. See its README.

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
tokens it doesn't know and never brings back a device the push service said is gone. Browser pushes carry the page to
open in `data.url` (set `LinkBaseUrl` to get absolute addresses).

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

The SDK version is pinned in `global.json` (see [ADR 0007](docs/adr/0007-sdk-and-ci-toolchain.md)).

## Support

Questions and bug reports: open an issue on GitHub, or email support@hextasoft.com.
Contributing: see [CONTRIBUTING.md](CONTRIBUTING.md); every change updates the wiki and docs too.
Please report security problems privately to the same address, not in a public issue.

## Licence

[MIT](LICENSE). Copyright (c) 2026 HextaSoft Digital Solutions.
