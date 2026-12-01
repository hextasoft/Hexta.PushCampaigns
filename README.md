# Hexta.PushCampaigns

Provider-agnostic push notification delivery for .NET, with Firebase Cloud Messaging (FCM) as the first provider.

> **Pre-release.** Nothing is published yet and the API may still change. The packages are not on nuget.org.

| Package | What it is |
|---|---|
| `Hexta.PushCampaigns` | The core: notification model, targets, results, validation, retry, dependency injection |
| `Hexta.PushCampaigns.Firebase` | The Firebase Cloud Messaging provider, built on the official Firebase Admin SDK |
| `Hexta.PushCampaigns.Campaigns` | Push campaigns driven by configuration: languages, audiences, scheduling with quiet hours, weekly caps, opt-out, test sends, results and opens |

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
- [Architecture decision records](docs/adr/)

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
