# Hexta.PushCampaigns

Provider-agnostic push notification delivery for .NET, with Firebase Cloud Messaging (FCM) and Web Push (browsers,
without Firebase) as providers.

> **Pre-release.** Nothing is published yet and the API may still change. The packages are not on nuget.org.

| Package | What it is |
|---|---|
| `Hexta.PushCampaigns` | The core: notification model, targets, results, validation, retry, dependency injection |
| `Hexta.PushCampaigns.Firebase` | The Firebase Cloud Messaging provider, built on the official Firebase Admin SDK |
| `Hexta.PushCampaigns.WebPush` | The Web Push provider for browsers (VAPID, RFC 8030/8291/8292), built on the .NET base class library with no third-party dependency |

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
  every existing subscription stops working and each browser has to subscribe again. The push services answer 403:
  where some recipients of a send still succeed, the refused ones are flagged for removal (`ShouldRemoveToken`);
  where every recipient of a send is refused, the library reports an authentication failure and keeps them, so a key
  mistake can't wipe your list — delete them yourself if the change was deliberate. Use one pair per environment
  (development, staging, production) and keep it.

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
