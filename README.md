# Hexta.PushCampaigns

Provider-agnostic push notification delivery for .NET, with Firebase Cloud Messaging (FCM) as the first provider.

> **Pre-release.** Nothing is published yet and the API may still change. The packages are not on nuget.org.

| Package | What it is |
|---|---|
| `Hexta.PushCampaigns` | The core: notification model, targets, results, validation, retry, dependency injection |
| `Hexta.PushCampaigns.Firebase` | The Firebase Cloud Messaging provider, built on the official Firebase Admin SDK |
| `Hexta.PushCampaigns.Campaigns` | Push campaigns driven by configuration: any language, personalisation, audiences, scheduling with quiet hours on each person's clock, weekly caps, opt-out, test sends, delivery reports |
| `Hexta.PushCampaigns.EntityFrameworkCore` | Keeps campaigns, devices, preferences and results in your own database through your own DbContext |
| `Hexta.PushCampaigns.AspNetCore` | Minimal-API endpoints for the campaign editor, apps and browsers ([HTTP API](docs/http-api.md)), and a background sender |
| `Hexta.PushCampaigns.Images.SkiaSharp` | Optional: resizes uploaded campaign pictures to 1024 × 512 JPEG |

Target frameworks: .NET 8, .NET 10 and .NET 11.

## Planned usage

```csharp
builder.Services.AddPushCampaigns()
    .AddFirebase(builder.Configuration.GetSection("PushCampaigns:Firebase"));

var result = await push.SendAsync(
    PushNotification.ToDevice(deviceToken, title: "Order ready", body: "Your order #1042 is packed"),
    cancellationToken);
```

## Documentation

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
logs, so the Angular pages and the apps can be tried without keys: `cd samples/Hexta.PushCampaigns.Sample.Campaigns`,
`dotnet run`, then http://localhost:5180. See its README.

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

Questions and bug reports: open an issue on GitHub once the repository is public, or email support@hextasoft.com.
Please report security problems privately to the same address, not in a public issue.

## Licence

[MIT](LICENSE). Copyright (c) 2026 HextaSoft Digital Solutions.
