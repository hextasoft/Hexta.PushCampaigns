# 0015. Several providers in one container, each recipient routed to its provider

Date: 1 Dec 2026. Status: accepted and merged 1 Dec 2026 (written by the Dev team as ADR 0014 on the `core-routing`
branch and renumbered on merge, because phase 7 took 0014). Question 2 was answered yes by the owner and built;
questions 1, 3 and 4 are still open.

## Context

Until now the core allowed exactly one provider per container (architecture.md section 13, decision 3): registering
a second, different provider failed at start-up. That was enough while Firebase was the only provider. The Web Push
provider (branch `phase6-webpush`, ADR 0012) changes this: a product's platform sender has to send **one campaign to
phones (Firebase) and browsers (Web Push) at once**. The product already knows which kind of device each token came
from, because it records the platform with the token when the device registers.

Constraints:

- Today's single-provider registration and behaviour must not change: same public API (source and binary
  compatible), same results, same start-up errors; existing tests pass untouched.
- Providers stay unaware of each other. A provider still receives a plain `DeviceTarget` or `DeviceListTarget` of its
  own tokens, as before.
- One provider's limits must not reject what another provider would send. Today each provider package registers its
  limits as a global `IPushNotificationValidator`; with two providers, the Web Push rule "browsers open https links
  only" would reject an app link meant for phones, and the FCM payload estimate would be applied to browser messages.
- Core conventions: no third-party JSON or Polly, options validated at start-up, nothing sensitive in logs or messages.

## Options considered

1. **Recognise the token by its shape** (a Web Push token is JSON that starts with `{`; an FCM token is not). Needs
   nothing from the caller, but FCM tokens are opaque and could change shape, a third provider may not be
   recognisable at all, and a wrong guess sends a token to the wrong service. Rejected as the main mechanism.
2. **A provider name on the notification** (one notification per provider). Smallest change, but the caller has to
   split the audience, send two notifications and merge two results; a campaign is no longer "one send".
3. **A provider name on each recipient**, with a default provider for recipients that name none. The caller already
   has the platform for each token; the core does the splitting and merging. **Chosen.**

## Decision

1. **Registration.** Any number of different providers may be added with `AddProvider<TProvider>()` (unchanged
   method). With more than one, `PushCampaignsOptions.DefaultProvider` is required; without it start-up fails with a
   message that names the providers and says to set `PushCampaigns:DefaultProvider`. With one provider nothing changes
   and `DefaultProvider` is optional (if set, it must name that provider).
2. **Names.** Recipients route by `IPushNotificationProvider.Name` ("Firebase", "WebPush"), matched ignoring case.
   When routing is in use (several providers, or `DefaultProvider` set), start-up validation creates the providers to
   read their names and fails if a name is empty, if two providers share a name, or if `DefaultProvider` matches none.
   With a single provider and no default, providers are not created at start-up, exactly as before. Because providers
   may be created during options validation, a provider must not read `IOptions<PushCampaignsOptions>.Value` in its
   constructor (neither Firebase nor Web Push does).
3. **Recipients name their provider.** New public API:
   - `DeviceToken(string token, string? provider)`, a token with its provider name (null = default).
   - `PushTarget.RoutedDevices(IEnumerable<DeviceToken>)` returns a `DeviceListTarget` whose new `Providers` list
     holds a provider name per token (null for a target built from plain tokens).
   - `PushTarget.Device(string token, string? provider)` and `DeviceTarget(string token, string? provider)`, with a
     new `DeviceTarget.Provider` property.
   - Plain tokens, topics and conditions go to the default provider (with one provider: that provider).
   - New names rather than overloads of `PushTarget.Devices` / `PushNotification.ToDevices`, so existing calls such as
     `ToDevices(null!)` don't become ambiguous.
4. **One send, one result.** When every recipient resolves to the same provider, the send takes exactly the existing
   path (same validation order, same `Rejected` result, same chunking). When recipients go to several providers, the
   core:
   - runs the shared rules (core checks and the application's global validators) on the whole notification; a failure
     rejects it before any provider call, as today;
   - groups the distinct valid tokens by provider (a token is de-duplicated per provider, so the same string listed
     for two providers is sent to both);
   - checks each provider's capabilities and its own validators against its share; a failure there fails only that
     provider's recipients (per-recipient `PushDelivery` failures), and the rest are still sent;
   - chunks each share by that provider's `MaxDevicesPerRequest` and `ChunkSize`, sends all chunks under the one
     concurrency limit and retry policy, and fills the deliveries **in the original input order**.
   `PushSendResult.Provider` is then the providers reached, in order of first appearance, joined with ", " (for
   example "Firebase, WebPush"), or "none" when no recipient reached a registered provider.
5. **Unknown provider = per-recipient failure.** A recipient naming a provider that is not registered gets a failed
   delivery with category `NotSupported` ("The recipient names a push provider that is not registered (registered:
   Firebase, WebPush). Nothing was sent to it."). Not retryable, `ShouldRemoveToken` false, and the other recipients
   are still sent. The message lists the registered names and never repeats the token or the name the caller gave.
6. **Provider-scoped validators.** New `PushCampaignsBuilder.AddProviderValidator<TProvider, TValidator>()` registers
   a rule that runs only for recipients sent through `TProvider`. `AddValidator<TValidator>()` keeps its meaning (runs
   for every send) and is what applications use for their own rules. The Firebase package now registers
   `FirebaseLimitsValidator` this way; with one provider the effect is the same as before.
7. **Diagnostics.** Logs keep to names, counts and categories (one new debug message: "N recipients for P rejected
   before sending: Category"). The `hexta.push.deliveries` counter is tagged with each real provider for a split send
   (unknown-provider failures under "none"); the duration histogram and the activity use the joined label.

## Consequences

- A product registers both providers and sets the default, then sends one notification per campaign:

  ```csharp
  services.AddPushCampaigns(configuration.GetSection("PushCampaigns"))   // "DefaultProvider": "Firebase"
      .AddFirebase(configuration.GetSection("PushCampaigns:Firebase"))
      .AddWebPush(configuration.GetSection("PushCampaigns:WebPush"));

  var devices = rows.Select(x => new DeviceToken(x.Token, x.Platform == "web" ? "WebPush" : null));
  var result = await push.SendAsync(new PushNotification(PushTarget.RoutedDevices(devices)) { Title = "…", Body = "…" });
  ```

- **Merge step for the Web Push branch:** `AddWebPush` must register its limits with
  `.AddProviderValidator<WebPushProvider, WebPushLimitsValidator>()` instead of `.AddValidator<…>()`, or its https-only
  link rule will reject phone recipients of a mixed send. Its ADR 0012 "one provider per container" consequence and
  the sample are updated at the same time.
- The campaigns engine (`Hexta.PushCampaigns.Campaigns`) still builds plain token lists, so campaign sends went to the
  default provider until it mapped each device's kind (Android, iPhone, browser) to a provider name (question 2, built
  on merge with `Campaigns:Providers`).
- Results for a split send are new in one way only: a provider's own rule can now fail some recipients instead of
  rejecting the whole notification. Single-provider callers see no difference.
- Several Firebase projects in one container (decision 3 in section 13) are still out of scope: each provider type is
  registered once.

## Open questions for the owner

1. **Category for an unknown provider name.** We chose `NotSupported` (nothing was sent; fix the configuration or the
   stored platform). `InvalidRequest` is the alternative.
2. **Campaign routing.** *Answered yes (owner, 1 Dec 2026) and built: `PushCampaigns:Campaigns:Providers` maps a
   device kind to a provider name; see campaigns-design.md.* Should the campaigns package map `PushDeviceKind` to a provider name through configuration
   (for example `PushCampaigns:Campaigns:Providers: { "Browser": "WebPush" }`, others to the default)? We suggest yes,
   as the next small change, so HextaBook's platform campaigns reach browsers.
3. **Shape fallback.** Should a provider be able to claim tokens by shape (Web Push JSON) for recipients that name no
   provider, so stored tokens without a platform still route correctly? Not built; explicit names only for now.
4. **Topics through a named provider.** Topics and conditions always go to the default provider. A per-notification
   provider name could be added later if a second topic-capable provider appears.
