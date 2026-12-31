# Architecture

Status: **designed in phase 1; core built in phase 2, the Firebase provider in phase 3 and the resilience review in
phase 4 (24 Nov 2026, [ADR 0010](adr/0010-resilience-review.md)); the campaigns engine
(`Hexta.PushCampaigns.Campaigns`, in-memory store) in phase 5 (1 Dec 2026, [campaigns-design.md](campaigns-design.md),
[ADR 0011](adr/0011-campaign-engine-in-the-package.md)); the Web Push provider in phase 6 (1 Dec 2026,
[ADR 0012](adr/0012-web-push-provider.md)); several providers in one container with each recipient routed to its
provider (1 Dec 2026, [ADR 0015](adr/0015-several-providers-and-routing.md), section 3a); the Entity Framework Core
store, the endpoints, the SkiaSharp picture processor and the campaigns sample host in phase 7 (1 Dec 2026,
[ADR 0014](adr/0014-phase-7-storage-endpoints-and-campaign-rules.md), [http-api.md](http-api.md)); the Angular pages
and the Flutter package in phase 8 (1 Dec 2026, [ADR 0013](adr/0013-flutter-client.md)); the React pages on a shared
framework-free client core (1 Dec 2026, [ADR 0016](adr/0016-react-client-and-shared-core.md), section 2a).** Next: the HextaBook adapter
(phase 9). The public API is specified in [api-design.md](api-design.md); decisions are recorded in [adr/](adr/).

## 1. What the library is

Hexta.PushCampaigns sends push notifications from .NET applications. An application builds a `PushNotification`
(content plus one target: a device, a list of devices, a topic or a condition), calls `IPushNotificationService`, and
gets back a result with one entry per recipient. A provider package does the actual delivery; Firebase Cloud
Messaging (FCM) is the first. Several providers can be registered together (Firebase for phones, Web Push for
browsers); each recipient names its provider and one send reaches all of them (section 3a).

The core is a **delivery** library. Audiences, scheduling, quiet hours, frequency caps, device and preference
storage and open tracking live in the optional `Hexta.PushCampaigns.Campaigns` package, driven by configuration, with
the application supplying its recipients through one adapter (`IPushAudienceSource`).

## 2. Packages

| Package | Contains | Depends on |
|---|---|---|
| `Hexta.PushCampaigns` | Public contracts **and** the core: notification model, targets, results and errors, validation, chunking, bounded concurrency, retry, options, DI registration, logging, tracing and metrics | `Microsoft.Extensions.DependencyInjection.Abstractions`, `.Logging.Abstractions`, `.Options`, `.Options.ConfigurationExtensions` |
| `Hexta.PushCampaigns.Firebase` | The FCM provider: options, credential loading, Firebase app lifecycle, mapping to and from Firebase types, FCM validation rules, error mapping | `Hexta.PushCampaigns`, `FirebaseAdmin` |
| `Hexta.PushCampaigns.Campaigns` | Campaigns (phases 5 and 7): configuration with start-up validation, content per language (BCP 47, any script), personalisation, light and dark pictures by key, audience dimensions and hint, estimate, scheduling with quiet hours on each person's clock, weekly (per audience kind) and per-tenant caps, opt-out and opt-in, test sends, dispatcher with leases and resume, signed open tokens, delivery report and archiving, built-in Indian states and festival calendar, storage abstraction with an in-memory store, picture store and processor abstractions | `Hexta.PushCampaigns` and the same Microsoft.Extensions abstractions |
| `Hexta.PushCampaigns.EntityFrameworkCore` | The store in the application's own database: `ApplyPushCampaigns(this)` on its DbContext (schema and prefix from the configured `Storage`), conditional updates for status and leases; the application adds migrations | Campaigns, `Microsoft.EntityFrameworkCore.Relational` 8.0.x / 10.0.x / 11.0.x by framework |
| `Hexta.PushCampaigns.AspNetCore` | Minimal-API endpoints of [http-api.md](http-api.md), caller resolver, picture upload with header checks, local-folder and in-memory picture stores, receipt rate limit, background dispatcher service | Campaigns, ASP.NET Core shared framework |
| `Hexta.PushCampaigns.Images.SkiaSharp` | Optional picture processor: EXIF orientation, 1024 × 512 fill and crop, JPEG within 1 MB | Campaigns, `SkiaSharp` 4.153.1 (MIT; Linux containers add `SkiaSharp.NativeAssets.Linux.NoDependencies`) |
| `Hexta.PushCampaigns.Images.S3` | Optional picture store: Amazon S3, MinIO, Cloudflare R2; public or signed addresses ([ADR 0017](adr/0017-picture-store-packages.md)) | Campaigns, `AWSSDK.S3` 4.0.x (Apache-2.0) |
| `Hexta.PushCampaigns.Images.AzureBlob` | Optional picture store: Azure Blob Storage; public or signed addresses, account key or managed identity ([ADR 0017](adr/0017-picture-store-packages.md)) | Campaigns, `Azure.Storage.Blobs` 12.30.2 (MIT) |
| `Hexta.PushCampaigns.WebPush` | The Web Push (browser) provider: VAPID (RFC 8292), message encryption (RFC 8291), delivery (RFC 8030), subscription tokens, payload and size validation, error mapping. Cryptography from the base class library only ([ADR 0012](adr/0012-web-push-provider.md)) | `Hexta.PushCampaigns`, `Microsoft.Extensions.Http` |

No `Hexta.PushCampaigns.Abstractions` package in v1 ([ADR 0002](adr/0002-package-split.md)). The contracts a provider
author needs (`IPushNotificationProvider`, the model, `PushError`) live in the core package, which is small and
pulls in only the Microsoft.Extensions abstractions every provider needs anyway. If a split is needed later, the
types move with their namespaces unchanged and the core type-forwards them, so no consumer breaks.

### 2a. Web clients (npm)

| Package | Contains | Depends on |
|---|---|---|
| `@hexta/push-campaigns-core` (`clients/core`) | HTTP shapes, `PushCampaignsClient` over `fetch`, settings and labels, the editor, audience, festival, time-zone, text and report rules, picture planning and canvas cropping, the Web Push subscribe helper | nothing |
| `@hexta/push-campaigns` (`clients/angular`) | The Angular pages; `HttpClient` with the core's routes | the core; Angular 22 (peers); built-in cropper |
| `@hexta/push-campaigns-react` (`clients/react`) | The React pages, components, hooks and provider; built-in cropper; no router | the core; React 18.2+ or 19 (peers) |

Both UI libraries follow the HTTP contract through the core, so a rule changes in one place. `core` and `react` share
an npm workspace (`clients/package.json`); the Angular workspace links the core with `file:../core`.

### Dependency map

```
 Application
   │  references
   ▼
 Hexta.PushCampaigns.Firebase ──────────► FirebaseAdmin 3.7.1 ──► Google.Apis.Auth, Google.Api.Gax.Rest
   │  references                                                   (Apache-2.0, Google)
   │
 Hexta.PushCampaigns.WebPush ───────────► Microsoft.Extensions.Http (IHttpClientFactory)
   │  references                           (cryptography: System.Security.Cryptography only)
   ▼
 Hexta.PushCampaigns ───────────────────► Microsoft.Extensions.DependencyInjection.Abstractions
                                          Microsoft.Extensions.Logging.Abstractions
                                          Microsoft.Extensions.Options
                                          Microsoft.Extensions.Options.ConfigurationExtensions
 (base class library only: System.Diagnostics.ActivitySource, System.Diagnostics.Metrics, TimeProvider)
```

Rules the build enforces by structure:

- The core never references the Firebase package or any provider SDK. Firebase types never appear in the core's
  public API.
- The Firebase package's public API may expose Firebase or Google types only where they are the natural input
  (a `GoogleCredential`, an existing `FirebaseApp`), never in results.
- No Polly, no `Microsoft.Extensions.Resilience`, no `Microsoft.Extensions.Http`, no JSON library
  ([ADR 0004](adr/0004-resilience.md)) in the core. The Web Push package takes `Microsoft.Extensions.Http` for its
  pooled `HttpClient` and uses `System.Text.Json` (part of the framework) for its payload and VAPID token; it adds no
  retry handler, because the core retries ([ADR 0012](adr/0012-web-push-provider.md)).

Microsoft.Extensions versions follow the target framework: 8.0.x for net8.0, 10.0.x for net10.0, 11.0.x for net11.0
(conditional groups in `Directory.Packages.props`). The 11.0 packages no longer contain a net8.0 build, and a
net8.0 consumer should not be pushed onto 11.x packages by a library.

### Target frameworks

`net8.0;net10.0;net11.0` for every package and its tests ([ADR 0001](adr/0001-target-frameworks.md)). All
dependencies resolve for all three: `FirebaseAdmin` 3.7.1 ships `lib/net6.0` (plus `netstandard2.0`, `net462`), which
each of the three uses; the Microsoft.Extensions packages ship per-framework builds. Verified by restoring and
building all three on 24 Nov 2026 with SDK 11.0.100 and zero warnings.

.NET 8 reached end of support on 10 Nov 2026; ADR 0001 records the recommendation to drop net8.0 before 1.0.0.

## 3. Components and flow

```
IPushNotificationService (PushNotificationService, internal)
  1. Argument checks ─────────────── null → ArgumentNullException (programming error)
  2. Routing ─────────────────────── each recipient to the provider it names, or the default provider
                                     (one provider: always that one; several: section 3a)
  3. Validation ──────────────────── built-in rules + the application's IPushNotificationValidators +
                                     the provider's own validators (Firebase registers FCM's limits
                                     with AddProviderValidator) → InvalidRequest result, no provider call
     Capability check ────────────── target not supported by the provider → NotSupported result
  4. Planning ───────────────────── device lists: drop empty/duplicate tokens (reported per token),
                                     split into chunks of min(options.ChunkSize, provider.MaxDevicesPerRequest)
  5. Execution ──────────────────── chunks and batch items run with bounded concurrency
                                     (SemaphoreSlim, options.MaxConcurrency), each attempt with a timeout
  6. Retry ──────────────────────── only failed recipients whose error is retryable and not already
                                     retried by the provider; backoff with jitter, Retry-After honoured
  7. Result ─────────────────────── PushSendResult with one PushDelivery per recipient, in input order
  8. Logging / tracing / metrics ── summary per send; never tokens or content
              │
              ▼
IPushNotificationProvider (FirebasePushProvider, internal)
  maps PushNotification → FirebaseAdmin.Messaging.Message / MulticastMessage
  calls SendAsync / SendEachForMulticastAsync
  maps each response or FirebaseMessagingException → PushDelivery / PushError
```

The provider contract is one method. Batches of different notifications are fanned out by the core, not by the
provider: in the current Firebase Admin SDK a "batch" (`SendEachAsync`) is one HTTP request per message
(the single-request `SendAllAsync` is obsolete), so a provider-level batch method would add surface without saving
requests. Multicast stays in the contract because other providers (and FCM's own `SendEachForMulticastAsync`)
can take many devices in one call.

## 3a. Several providers and recipient routing ([ADR 0015](adr/0015-several-providers-and-routing.md))

A product's platform sender sends one campaign to phones (Firebase) and browsers (Web Push) at once. The product
records the platform with each token, so the recipient carries the provider name; the core splits and merges.

```
PushTarget.RoutedDevices([ (t1, "Firebase"), (b1, "WebPush"), (t2, null), (x1, "Huawei") ])
  │
  ├─ shared rules (core + application validators) on the whole notification ── fail → Rejected, nothing sent
  ├─ route: name → registered provider (ignoring case); null → DefaultProvider; unknown → that recipient fails
  │         NotSupported ("not registered"), nothing sent to it
  ├─ per provider: de-duplicate, capability check + that provider's validators on its share
  │         fail → only its recipients fail; the other providers still send
  ├─ chunk each share by min(ChunkSize, that provider's MaxDevicesPerRequest); all chunks share one
  │         MaxConcurrency limit, one retry policy and the per-attempt timeout
  └─ PushSendResult: deliveries in the input order; Provider = "Firebase, WebPush"
```

- **Registration.** `AddProvider<T>()` for each provider. With more than one, `PushCampaigns:DefaultProvider` is
  required (topics, conditions, plain token lists and devices that name no provider go there). Start-up validation
  then creates the providers to check their names: non-empty, distinct ignoring case, and one of them is the default.
- **Single provider unchanged.** With one provider and no default, nothing is created at start-up and every send takes
  the original path. A routed send whose recipients all resolve to one provider also takes that path, so results
  (including a whole-notification `Rejected`) are the same as before.
- **Provider-scoped validators.** `AddProviderValidator<TProvider, TValidator>()` runs a rule only for that
  provider's recipients, so Web Push's "https links only" can't reject an app link meant for phones, and FCM's
  payload estimate isn't applied to browsers. `AddValidator<T>()` still runs for every send (application rules).
- **Providers stay unaware of each other.** A provider receives only its own tokens as a plain `DeviceTarget` or
  `DeviceListTarget`.

## 4. Lifetimes and ownership

| Service | Lifetime | Why |
|---|---|---|
| `IPushNotificationService` → `PushNotificationService` | Singleton | Stateless; holds only the providers (with their own validators), the shared validators, options, logger and `TimeProvider`. No request data kept between calls |
| `IPushNotificationProvider` → `FirebasePushProvider` | Singleton | Holds the one Firebase client for the configuration; creating it per request would re-read credentials and leak HTTP clients |
| `FirebaseClientHolder` (internal) | Singleton, `IDisposable` | Owns the `FirebaseApp` it creates; the container disposes it at shutdown |
| `IPushNotificationValidator` implementations | Singleton (`TryAddEnumerable`) | Pure functions of the notification |
| `IOptions<PushCampaignsOptions>`, `IOptions<FirebasePushOptions>` | Options pattern | Read once; `ValidateOnStart` |
| `TimeProvider` | `TryAddSingleton(TimeProvider.System)` | Tests replace it to run retries without real waits |
| `WebPushProvider` (internal) | Singleton | Builds the payload once per notification, encrypts per subscription; gets an `HttpClient` from the factory per call |
| `VapidSigner` (internal) | Singleton, `IDisposable` | Owns the imported VAPID private key and a small per-origin token cache (at most 64 origins); the container disposes it |
| Named `HttpClient` `Hexta.PushCampaigns.WebPush` | `IHttpClientFactory` | Pooled handlers, DNS refresh; applications can add handlers or a proxy |

Ownership rules:

- The library disposes only what it created. A `FirebaseApp` the library created (from credentials in options) is
  deleted when the container is disposed. A `FirebaseApp` the application passes in is never deleted by the library.
- No static mutable state. The Firebase SDK keeps a process-wide registry of apps by name; the library creates its
  app under a name that is unique per container ([ADR 0006](adr/0006-firebase-client-lifecycle.md)), so two hosts in
  one process (integration tests, `WebApplicationFactory`) never collide, and it never touches
  `FirebaseApp.DefaultInstance`.
- Registrations use `TryAdd*`, so calling `AddPushCampaigns()` twice is harmless. Registering a second, different
  provider without `PushCampaigns:DefaultProvider` fails at start-up with a clear message; with it, both are used and
  each recipient is routed to its provider (section 3a). Each provider type is registered once, so several Firebase
  projects in one container are still not supported (decision 3 in section 13).
- `IOptions` (not `IOptionsMonitor`): credentials are read once. Rotating a service-account key needs an application
  restart; Application Default Credentials and workload identity rotate on their own.

## 5. Threading and concurrency model

- Every public operation is `async`, returns `Task<T>`, and takes a `CancellationToken`. No `ValueTask` (no measured
  benefit), no `Task.Run`, no blocking on async code, no fire-and-forget tasks, no timers, no background threads.
- Shared services are immutable after construction and safe to call from many threads at once.
- **Bounded concurrency.** One `SemaphoreSlim` per call (not shared, not static) limits how many provider calls run
  at once (`MaxConcurrency`, default 2). The total number of in-flight HTTP requests to FCM is at most
  `MaxConcurrency × ChunkSize`, because the Firebase SDK starts one request per token inside a multicast call
  (`Task.WhenAll` over the chunk, verified in the SDK source). With defaults (2 × 250) that is 500; applications
  that need less lower either value. This is documented next to the options.
- No unbounded collections: the result list is sized to the input; chunks are created lazily as slots free up.
  Inputs are capped (`MaxDevicesPerSend`, `MaxNotificationsPerBatch`) so a single call cannot allocate without limit.
- Firebase client creation is lazy and thread-safe (a lock with a double-checked field): many first sends at
  once create exactly one app. If creation fails, nothing is cached (unlike `Lazy<T>`, which would keep the
  exception for ever); the next send tries again, and each failure is logged ([ADR 0006](adr/0006-firebase-client-lifecycle.md)).

## 6. Error taxonomy

Expected outcomes are results; programming and configuration errors are exceptions; cancellation is
`OperationCanceledException` ([ADR 0003](adr/0003-results-vs-exceptions.md)).

| Situation | Surfaces as |
|---|---|
| `null` argument | `ArgumentNullException` |
| Invalid options (missing credentials, bad numbers) | `OptionsValidationException` at start-up (`ValidateOnStart`) |
| No provider registered; two providers without `DefaultProvider`; clashing or empty provider names; a `DefaultProvider` no provider has | `OptionsValidationException` at start-up (the core options validator checks the registered providers) |
| A recipient names a provider that is not registered | That recipient's result, category `NotSupported`; others still sent (ADR 0015) |
| A provider's own rule or capability fails in a send split across providers | That provider's recipients fail with the rule's category; the other providers still send (ADR 0015) |
| Notification fails validation (too long, bad topic, reserved data key, payload too big) | Result, category `InvalidRequest` |
| Target type the provider cannot send to | Result, category `NotSupported` |
| One token empty/duplicate/malformed inside a list | That recipient's result, category `InvalidToken`; others still sent |
| Provider rejects a recipient (unregistered token, quota, unavailable…) | That recipient's result with a mapped category |
| Caller cancels | `OperationCanceledException` (sends already finished are not reported) |
| Per-attempt timeout (caller did not cancel) | Result, category `Timeout` |
| Unexpected exception from the provider SDK that is not a provider error | Propagates (never hidden) |

Error categories (`PushErrorCategory`) and their defaults:

| Category | `IsRetryable` | Retried in-process by default |
|---|---|---|
| `InvalidRequest` | No | No |
| `NotSupported` | No | No |
| `AuthenticationFailed` | No | No |
| `AuthorizationFailed` | No | No |
| `InvalidToken` | No | No |
| `TokenNotRegistered` | No | No |
| `RateLimited` | Yes | Yes, if the wait (Retry-After) is within `MaxRetryDelay` |
| `ProviderUnavailable` | Yes | Yes, unless the provider already retried it |
| `NetworkFailure` | Yes | Yes, unless the provider already retried it |
| `Timeout` | Yes | Only if `RetryOnTimeout` is on (off by default: the message may have been delivered) |
| `ProviderRejected` | No | No |
| `Unknown` | No | No |

`PushDelivery.ShouldRemoveToken` is true only for `TokenNotRegistered`, so the caller knows which stored
tokens to delete. `InvalidToken` (an empty or malformed token) is reported but not
flagged for removal: it can come from a bug in the caller rather than a dead device.

Firebase mapping (verified against the SDK's `MessagingErrorCode` and the FCM error-code page):

| FCM | HTTP | Category | Notes |
|---|---|---|---|
| `Unregistered` | 404 | `TokenNotRegistered` | App uninstalled or token expired: delete it |
| `SenderIdMismatch` | 403 | `TokenNotRegistered` | Token was issued for another Firebase project, so it can never receive this project's messages: delete it ([ADR 0009](adr/0009-firebase-provider-decisions.md)) — **unless** the key has not reached a device since start-up: then `AuthenticationFailed`, kept, one warning ([ADR 0020](adr/0020-wrong-firebase-settings.md)) |
| No access token (Google refused the key) | 4xx from the token server | `AuthenticationFailed` | `ProviderCode` is Google's code, such as `invalid_grant`. A 408, 429 or 5xx is `ProviderUnavailable` (ADR 0020) |
| `InvalidArgument` | 400 | `ProviderRejected` | Could be a bad token or a bad payload; FCM does not say which in a structured way, so tokens are **not** marked for removal (removing on a payload bug would wipe valid tokens) |
| `QuotaExceeded` | 429 | `RateLimited` | `RetryAfter` = header, or 60 s if absent (FCM asks for at least 1 minute) |
| `Unavailable` | 503 | `ProviderUnavailable` | SDK already retried up to 4 times → `ProviderRetried = true` |
| `Internal` | 500 | `ProviderUnavailable` | SDK does **not** retry 500 → eligible for our retry |
| `ThirdPartyAuthError` | 401 | `AuthenticationFailed` | APNs certificate or Web Push key missing/invalid in the Firebase project |
| No messaging code, HTTP 401/403 | | `AuthenticationFailed` / `AuthorizationFailed` | Service account wrong or lacks permission |
| Transport failure (`HttpRequestException` inside) | | `NetworkFailure` | SDK already retried → `ProviderRetried = true` |
| Transport timeout (socket timed out) | | `Timeout` | SDK already retried → `ProviderRetried = true` |
| No messaging code (other API errors) | 4xx/5xx | by platform code | `InvalidArgument`/`NotFound`/`FailedPrecondition`… → `ProviderRejected`; `Unauthenticated` → `AuthenticationFailed`; `PermissionDenied` → `AuthorizationFailed`; `ResourceExhausted` → `RateLimited` (60 s default wait); `Unavailable` → `ProviderUnavailable` (already retried if HTTP 503); `Internal`/`DataLoss`/`Aborted` → `ProviderUnavailable`; `DeadlineExceeded` → `Timeout`; anything else → `Unknown` |

Inside `SendEachForMulticastAsync` the SDK turns **every** exception, including cancellation, into a per-token failure
with code `Unknown`. When such a failure has no cause, the provider sends one validate-only message to find out whether Google refused the
key (ADR 0020). It also checks the cancellation token after each multicast call and throws
`OperationCanceledException`, so a cancelled or timed-out attempt is reported as such (ADR 0009).

### How a notification maps to an FCM message (phase 3)

| `PushNotification` | FCM v1 message |
|---|---|
| `DeviceTarget` / `TopicTarget` / `ConditionTarget` | `message.token` / `topic` / `condition` (one `SendAsync`) |
| `DeviceListTarget` (≤ 500 tokens) | `MulticastMessage.tokens` (one `SendEachForMulticastAsync`) |
| `Title`, `Body`, `ImageUrl` | `notification.title/body/image`; no `notification` block for data-only messages |
| `Data` | `data`; plus `data["link"]` = `Link` when set |
| `Link` | also `webpush.fcm_options.link`, **only if https** (Firebase accepts only https there; app links reach apps through `data["link"]`) |
| `Priority` | `android.priority`, `apns-priority` (10 high / 5 normal), Web Push `Urgency` |
| `TimeToLive` | `android.ttl`, `apns-expiration` (now + TTL, Unix seconds), Web Push `TTL` |
| `CollapseKey` | `android.collapse_key`, `apns-collapse-id`, Web Push `Topic` (only if 1–32 URL-safe characters, the Web Push rule) |
| `Sound` | `android.notification.sound`, `aps.sound` (not for data-only) |
| `AndroidPushOptions` | `android.notification.channel_id/tag/color/icon/click_action` |
| `ApplePushOptions` | `aps.badge/category/thread-id/content-available/mutable-content`; `mutable-content` is set automatically when there is an image |
| Data-only + `ContentAvailable` | Apple background push: `apns-priority` 5 and `apns-push-type: background`, as Apple requires |
| `WebPushOptions` | `webpush.notification.icon/badge/requireInteraction` |
| `FirebasePushOptions.DryRun` | `validate_only: true` (Firebase checks, nobody receives) |

FCM limits checked before sending (`FirebaseLimitsValidator`): topic name characters (`[a-zA-Z0-9-_.~%]`, optional
`/topics/` prefix), reserved data keys (`from`, `message_type`, `google.*`, `gcm.*`), time to live at most 4 weeks,
collapse key at most 64 bytes (APNs), and an estimate of the payload (UTF-8 bytes of title, body, image URL, data and
link) of at most 4,096 bytes, or 2,048 for topic and condition sends. Firebase stays the final judge: anything it
still refuses comes back as `ProviderRejected`.

### Web Push (phase 6)

Device tokens are browser subscriptions in the browser's own JSON form,
`{"endpoint":"https://…","keys":{"p256dh":"…","auth":"…"}}` (`WebPushSubscription` builds and reads them). Each
subscription is one encrypted POST to its endpoint; a list is sent `MaxConcurrentRequests` (default 10) at a time,
in calls of at most 100 subscriptions. Topics and conditions are `NotSupported`.

| `PushNotification` | Web Push |
|---|---|
| `Title`, `Body`, `ImageUrl` | `notification.title/body/image` in the JSON payload; none of them → data-only `{"data":{…}}` |
| `Data` | `notification.data` (or top-level `data` when data-only) |
| `Link` (https; http only on loopback) | `data.link` and `data.onActionClick.default` = `navigateLastFocusedOrOpen` to the link (Angular's service worker opens it on tap) |
| `CollapseKey` | `notification.tag`; also the `Topic` header when it is 1–32 URL-safe base64 characters |
| `Priority` | `Urgency: high` / `normal`; unset → `DefaultUrgency` or no header |
| `TimeToLive` | `TTL` header in seconds; unset → `DefaultTimeToLive` (28 days) |
| `WebPushOptions` | `notification.icon/badge/requireInteraction` |
| `Sound`, `AndroidPushOptions`, `ApplePushOptions` | ignored (browsers have no equivalent) |

Checked before sending (`WebPushLimitsValidator`): the payload JSON, built exactly as it will be sent, is at most
3,993 bytes (4,096 encrypted, the size every push service must accept); `Link` is a web address; the data key
`onActionClick` is reserved. Per subscription, before any request: the token parses, the endpoint is https on an
allowed push-service host (Google, Mozilla, Microsoft, Apple by default; `AllowedEndpointHosts` replaces the list),
and the browser key is a point on P-256 — otherwise that recipient fails as `InvalidToken`.

| Push service answer | Category | Notes |
|---|---|---|
| 2xx | success | `MessageId` = `Location` header |
| 404 / 410 | `TokenNotRegistered` | Expired or unsubscribed: delete it |
| 413 | `ProviderRejected` (`PayloadTooLarge`) | Subscription kept |
| 429 | `RateLimited` | `RetryAfter` from the header (seconds or date); none → 60 s, as for Firebase |
| 5xx | `ProviderUnavailable` | `RetryAfter` from the header; not retried by the HTTP client, so the core retries |
| 400 / other 4xx | `ProviderRejected` | Subscription kept |
| 401 | `AuthenticationFailed` | Our VAPID authorization refused; subscription kept |
| 403 | `TokenNotRegistered` | Subscription made with a different VAPID key: delete it (like Firebase `SenderIdMismatch`) — **unless** every recipient that answered in the call (at least 2) got 401/403, or the answer names the JWT: then `AuthenticationFailed`, kept, one warning ([ADR 0012](adr/0012-web-push-provider.md), decision 8) |
| `HttpRequestException` | `NetworkFailure` | Retried by the core |
| `HttpClient.Timeout` | `Timeout` | Not retried by default |


Error messages in results are fixed, safe strings chosen by the library (for example "The device token is no longer
registered."). They never contain tokens, credentials, payload content or raw exception text. The provider's own
code (`"Unregistered"`) is kept in `PushError.ProviderCode` for diagnostics.

## 7. Resilience

Details and the comparison with Polly are in [ADR 0004](adr/0004-resilience.md). In short:

- A small built-in retry in the core (one internal class), no new dependency.
- Retries **only failed recipients**, not the whole multicast, so successful devices never get a second copy.
- Retries only errors that are `IsRetryable` and not `ProviderRetried`. The Firebase Admin SDK already retries
  HTTP 503 and low-level I/O errors up to 4 times with exponential backoff, honouring `Retry-After` up to 30 s (verified
  in its source, `RetryOptions.Default`; not configurable from outside the SDK). The Firebase provider marks those
  failures `ProviderRetried`, so requests are never multiplied (4 × ours).
- Exponential backoff with full jitter: `delay = random(0, min(MaxRetryDelay, BaseDelay × 2^attempt))`; when the
  provider gives `RetryAfter`, wait exactly that instead. If `RetryAfter` is longer than `MaxRetryDelay`, don't retry
  in-process: return the result with `IsRetryable = true` and `RetryAfter` set, so a scheduler can try later.
- Defaults: `MaxRetries = 2`, `BaseDelay = 1 s`, `MaxRetryDelay = 30 s`, `AttemptTimeout = 120 s` (long enough to let the SDK finish its own 503 retries for a whole chunk; [ADR 0010](adr/0010-resilience-review.md)), `RetryOnTimeout =
  false`. `MaxRetries = 0` turns retry off. No infinite retries (validated range 0–10).
- Waits use `TimeProvider` and the caller's token: cancellation stops waiting and retrying at once.
- **At-least-once delivery.** A timeout or a dropped connection can mean the message was delivered. The library does
  not retry timeouts by default and documents that callers who turn it on should set `CollapseKey` (Android
  `collapse_key`, APNs `apns-collapse-id`, Web Push `Topic`) so a duplicate replaces the first on the device.

## 8. Validation

Two layers, both before any provider call:

1. **Core rules** (provider-neutral): a target is present; token strings are not empty or whitespace and have no
   control characters; device lists are within `MaxDevicesPerSend` and are de-duplicated (duplicates reported, not
   sent twice); topic names are not empty; data keys are not empty; data values are not null; `TimeToLive` is not
   negative; `ImageUrl` and `Link` are absolute `https` URIs; a notification has a title or body, or data, or is explicitly data-only.
2. **Provider rules** via `IPushNotificationValidator`, registered with `AddProviderValidator<TProvider, TValidator>()`
   so they apply only to that provider's recipients (ADR 0015). The Firebase package registers one for FCM's limits:
   payload at most 4,096 bytes (2,048 for topic sends, per the FCM error-code page), reserved data keys (`from`,
   `message_type`, keys starting with `google.` or `gcm.`), topic name pattern `^[a-zA-Z0-9-_.~%]+$` (the SDK's own
   check), TTL at most 4 weeks, condition syntax not empty.

Applications can register their own `IPushNotificationValidator` (for example "titles must be in the approved
list"). No validation framework is used: the rules are a few dozen lines and FluentValidation would add a
dependency to every consumer.

## 9. Provider extension points

- A new provider implements `IPushNotificationProvider` (one method, three properties) and adds a
  `PushCampaignsBuilder` extension method that calls `builder.AddProvider<TProvider>()` and registers its limits with
  `builder.AddProviderValidator<TProvider, TValidator>()`. Nothing in the core changes.
- `Name` is the routing key when several providers are registered: non-empty, unique ignoring case, and stable,
  because products store it with tokens. A provider must not read `IOptions<PushCampaignsOptions>.Value` in its
  constructor, since start-up validation may create it to read its name (ADR 0015).
- Capabilities are declared, not discovered by failure: `PushProviderCapabilities` (flags: `Devices`, `DeviceLists`,
  `Topics`, `Conditions`) and `MaxDevicesPerRequest`. The core returns `NotSupported` for a target the provider can't
  send to; it never silently drops.
- Provider-wide settings that don't belong in the shared model (credentials, dry run)
  go in the provider's own options class. A per-notification escape hatch for FCM fields the shared model doesn't
  cover (a callback that edits the built Firebase message) is **not** in v1: the SDK builds a different type for
  multicast sends, so the hook would either be two callbacks or force one-request-per-token building. Added only if
  a real need appears (decision 7).

## 10. Logging and observability

- `Microsoft.Extensions.Logging` with source-generated `[LoggerMessage]` methods (no boxing, no string formatting when
  the level is off). Category names: `Hexta.PushCampaigns`, `Hexta.PushCampaigns.Firebase` and
  `Hexta.PushCampaigns.WebPush`. The Web Push provider logs per request only at `Trace` (push-service host and status
  code, never the endpoint path, which identifies a browser), and removes `IHttpClientFactory`'s default request
  logging from its client, because that logs full URLs. One `Warning` per provider call when the push service refuses
  this server's VAPID authorization (host and count or status only).
- What is logged: provider name, operation (`device`, `devices`, `topic`, `condition`, `batch`), counts (recipients,
  succeeded, failed by category), retry attempts and waits, duration, Firebase app creation and deletion.
- Levels: `Debug` per send summary; `Information` per batch summary; `Warning` when some recipients failed or retries
  were exhausted; `Error` for unexpected exceptions and Firebase initialisation failures. No per-recipient logs above
  `Trace`.
- **Never logged:** device tokens, topic and condition strings (they can be personal, such as `user-123`), credentials,
  access tokens, titles, bodies, data values. Exceptions from the SDK are logged with their type and the FCM error code,
  not the message text, because FCM messages can echo the token.
- Tracing: one `ActivitySource` named `Hexta.PushCampaigns`; one activity per `SendAsync`/`SendBatchAsync` with tags
  `push.provider`, `push.target.kind`, `push.recipients`, `push.failed`. Costs nothing when nobody listens.
- Metrics: one `Meter` named `Hexta.PushCampaigns`: counter `hexta.push.deliveries` (tags: provider, outcome,
  error category), counter `hexta.push.retries`, histogram `hexta.push.send.duration` (seconds). Created through
  `IMeterFactory` when the container has one (so meters are disposed with the container), otherwise not recorded.
- A send split across providers (section 3a) logs and traces with the joined name ("Firebase, WebPush"); the
  deliveries counter is tagged with each real provider, and recipients naming an unregistered provider are counted
  under `none`. Provider names come from configuration and code, never from tokens.
- Both live in the base class library, so OpenTelemetry stays optional: consumers add
  `.AddSource("Hexta.PushCampaigns")` / `.AddMeter("Hexta.PushCampaigns")`.

## 11. Security

- No credentials in code or the repository. The Firebase provider takes credentials from options bound to
  configuration (service-account JSON from a secret store or environment variable, or a file path), from a
  `GoogleCredential` given in code, or from Application Default Credentials. Documented: use a service account with
  only the **Firebase Cloud Messaging API Admin** role (`roles/firebasecloudmessaging.admin`), rotate keys, prefer
  workload identity where available.
- Credential JSON is parsed once into a `GoogleCredential` and the string is not kept by the library; options classes
  override nothing that would print it, and validation messages never include it.
- Inputs are capped (token count, payload size) before any allocation proportional to them.
- The Web Push private key is read from options (a secret store or environment variable), imported once into an
  `ECDsa` owned by a singleton, and its decoded bytes are zeroed; validation messages and `VapidKeyPair.ToString()` never
  include it. Subscription endpoints are untrusted browser input: only https endpoints on allowed push-service hosts
  are called; the push service's answer is never logged or put in results (only the first 1 KB of a 401/403 answer is
  read, to see whether it names the JWT).
- No deserialisation of external data. Data payload values are strings; the library never serialises arbitrary
  objects.
- Results carry safe messages only; raw SDK exceptions are not exposed in results.

## 12. Testing approach (phases 2–7)

- Core: unit tests against a small hand-written fake provider that records calls and the highest number running at
  once. Retry tests use millisecond delays and a real clock (no fake clock was needed).
- Firebase: the provider talks to the SDK through one internal seam (`IFirebaseMessagingClient`, two methods
  mirroring `SendAsync` and `SendEachForMulticastAsync`) that returns library-level outcomes, so mapping, error
  handling and chunk results are tested with a fake. The seam's real implementation is tested against the real
  Firebase Admin SDK with a fake HTTP handler (`AppOptions.HttpClientFactory`), so genuine FCM error responses and
  SDK exceptions are parsed offline. Firebase app lifecycle is tested with real `FirebaseApp` instances and an
  offline access-token credential.
- Integration tests with a real Firebase project are off by default, enabled only by the environment variables
  `HEXTA_PUSH_FIREBASE_CREDENTIAL_FILE` (and optionally `HEXTA_PUSH_FIREBASE_TEST_TOKEN`), and always use
  `DryRun = true` (FCM validates but delivers nothing). Without the variables they are reported as skipped.
- Campaigns (phases 5 and 7): the engine wired by hand over the in-memory store with a hand-moved clock and a recording  delivery service. Storage: one set of store contract tests runs against the in-memory store and the Entity Framework  Core store on SQLite in memory (products use PostgreSQL; the store uses only portable LINQ, conditional  `ExecuteUpdate` and UTC `DateTime` columns), plus the whole engine on SQLite through dependency injection.  Endpoints: an ASP.NET Core TestServer application with header-based test sign-in, every route of http-api.md,  and pictures made with SkiaSharp. All test projects run on net8.0, net10.0 and net11.0.
- Web Push (phase 6): the encryptor reproduces the RFC 8291 Appendix A test vector byte for byte; a separate test
  decryptor (HMAC-based, written apart from the library's HKDF code) reads that vector and every message the provider
  sends, so payloads are checked end to end. VAPID tokens are checked for shape, claims, caching and an ES256 signature
  that verifies with the public key. HTTP behaviour (headers, concurrency, order, error mapping, Retry-After, network
  failure, timeout, cancellation, endpoint allow-list, the 403 rule and its all-refused and JWT guards, the 60 s default
  for 429, logs) runs through the real service and provider with a fake
  `HttpMessageHandler` as the named client's primary handler. No test calls a real push service.

## 13. Decisions taken after phase 1 (24 Nov 2026)

The phase 1 open questions were answered by the maintainer:

| # | Question | Decision |
|---|---|---|
| 1 | Drop net8.0? | **Keep net8.0 for all 1.x releases**; drop it only in a future 2.0 ([ADR 0001](adr/0001-target-frameworks.md)) |
| 2 | Firebase installation IDs (FIDs) | **Registration tokens in v1.** An installation-ID target type comes later in a minor version (the closed target hierarchy allows it); the provider suppresses the SDK's CS0618 deprecation warning with a written reason |
| 3 | Several Firebase projects in one application | **One Firebase project per container in v1**; no named configurations |
| 4 | Deep links | **`Link` maps to the Web Push link field and is also copied into the data payload under `link`.** When `Link` is set, `link` is a reserved data key: a notification with both `Link` and `Data["link"]` is rejected |
| 5 | FCM `InvalidArgument` | **Message rejected; the token is kept.** `ShouldRemoveToken` is true only for not-registered tokens (`TokenNotRegistered`) |
| 6 | Default concurrency | **`MaxConcurrency = 2`**, `ChunkSize = 500` (at most 1,000 requests in flight to FCM); both configurable. *Chunk lowered to 250 in phase 4 (question 14)* |
| 7 | Per-message raw Firebase hook | **Not in v1** |
| 8 | Public result factories | **Yes**: `PushSendResult.Create` / `Rejected`, `PushBatchResult.Create`, `PushDelivery.Success` / `Failure`, so consumers can unit-test |

Details in [ADR 0008](adr/0008-phase-1-decisions.md).

Answered before phase 3 ([ADR 0009](adr/0009-firebase-provider-decisions.md)):

| # | Question | Decision |
|---|---|---|
| 9 | FCM `SenderIdMismatch` | **Not registered** (`ShouldRemoveToken` = true): the token can never receive this project's messages. Unlike `InvalidArgument`, it can't be caused by a bad payload |
| 10 | Testing the provider | Thin internal seam around the Firebase calls, unit-tested with fakes; optional real-Firebase integration test only when environment variables are set, dry run only |
| 11 | Credentials | Exactly one of: service-account JSON (plain or base64), key file, Application Default Credentials, or a `GoogleCredential` / `FirebaseApp` in code. Checked at start-up; never logged |
| 12 | 429 without Retry-After | Assume 60 s. With the 30 s default cap the delivery returns to the caller as retryable with `RetryAfter` = 60 s; no in-process wait |

Answered in phase 4, the resilience review ([ADR 0010](adr/0010-resilience-review.md)):

| # | Question | Decision |
|---|---|---|
| 13 | Per-attempt timeout | **120 s** (was 60 s), so the SDK can finish its own 503 and network retries for a chunk before it is reported as `Timeout` |
| 14 | Default chunk size | **250** (was 500): at most 500 requests in flight with the default concurrency, and a failed chunk affects fewer tokens |
| 15 | Circuit breaker | **Not in v1.** Retries are bounded and long waits are handed to the caller; wrap the service with Polly if needed. Revisit if metrics show long provider outages |
| 16 | Payload size check | **Stays an estimate** (UTF-8 bytes of the content). FCM stays the final judge; a refusal comes back as `ProviderRejected` and the token is kept |
| 17 | Live test against Firebase | **Waits for a test Firebase project** from the maintainer; dry run only, and only when its environment variables are set |

Decided in phase 6, the Web Push provider ([ADR 0012](adr/0012-web-push-provider.md), accepted 1 Dec 2026 by Velkumar):

| # | Question | Decision |
|---|---|---|
| 18 | `WebPush` package or our own code | **Our own, on the base class library**: the package is MPL-2.0, depends on a deprecated BouncyCastle build and had one release in almost five years; the BCL has every primitive, and the RFC 8291 test vector pins the result |
| 19 | How a browser subscription becomes a target | **A device token holding the subscription JSON**; no core change. `WebPushSubscription` converts to and from it |
| 20 | Which endpoints to call | **Known push services only, on by default** (Google, Mozilla, Microsoft, Apple), replaceable in options, so browser-supplied URLs can't aim the server at internal addresses |
| 21 | Payload shape | **Angular service worker shape** (`{"notification":{…}}`, tap via `data.onActionClick`), readable by any service worker; the only shape (no flat or configurable format) |
| 22 | Web Push 403 | **Not registered** (subscription removed), like FCM `SenderIdMismatch`; kept as `AuthenticationFailed` with one warning when every recipient of a call (2 or more) is refused with 401/403 or the answer names the JWT, so wrong server keys can't wipe the subscriptions |
| 23 | Web Push 429 without Retry-After | **60 seconds**, as for Firebase |
| 24 | Web Push concurrency | **10** requests at once per provider call (20 in flight with the core defaults) |

Phones and browsers in one send ([ADR 0015](adr/0015-several-providers-and-routing.md), section 3a, 1 Dec 2026).
Decision 3 (one Firebase project per container) still holds; the one-provider rule is relaxed:

| # | Question | Decision |
|---|---|---|
| 25 | Several providers in one container | **Allowed** when `DefaultProvider` is set; each recipient names its provider (`DeviceToken`, `PushTarget.RoutedDevices`, `PushTarget.Device(token, provider)`) |
| 26 | Recipient naming an unregistered provider | **That recipient fails**, `NotSupported`, not retryable, token kept; the rest are sent. Owner to confirm the category (ADR 0015, question 1) |
| 27 | Provider limits in a mixed send | **Scoped to the provider** (`AddProviderValidator`); they fail only that provider's recipients. Firebase and Web Push both register theirs this way |
| 28 | Campaigns reaching browsers | **Approved by the owner, built 1 Dec 2026**: `Campaigns:Providers` maps each `PushDeviceKind` to a provider name (for example `"Browser": "WebPush"`); kinds not listed go to the default provider |

## 14. Sources (checked 24 Nov 2026)

- FirebaseAdmin package versions and contents: https://api.nuget.org/v3-flatcontainer/firebaseadmin/index.json and
  the 3.7.1 `.nuspec` / `.nupkg` (latest stable **3.7.1**, published 11–12 Nov 2026; `lib/net462`, `lib/net6.0`,
  `lib/netstandard2.0`; Apache-2.0; depends on Google.Api.Gax.Rest 4.15.2, Google.Apis.Auth 1.77.0)
- Firebase Admin .NET release notes: https://firebase.google.com/support/release-notes/admin/dotnet
  (3.7.1: 11 Nov 2026; 3.7.0: topic management moved to the v1 API; 3.6.0: `Token`/`Tokens` deprecated, `Fid`/`Fids`
  added; 3.4.0: net6.0/7.0 support deprecated; 2.4.0: `SendEachAsync`/`SendEachForMulticastAsync` added as
  replacements for `SendAllAsync`/`SendMulticastAsync`; 1.9.1: automatic retries for I/O errors and HTTP 503)
- Sending with the Admin SDK (500 messages / 500 tokens per call): https://firebase.google.com/docs/cloud-messaging/send/admin-sdk
- FCM error codes, HTTP statuses and retry guidance (Retry-After, at least 1 minute for 429, payload 4,096 / 2,048 bytes):
  https://firebase.google.com/docs/cloud-messaging/error-codes
- FCM v1 message resource (reserved data keys, TTL max 4 weeks, at most 4 collapse keys, `fid` field, `token`
  deprecated): https://firebase.google.com/docs/reference/fcm/rest/v1/projects.messages
- Firebase Admin .NET source at the 3.7.1 commit `7088f71`:
  https://github.com/firebase/firebase-admin-dotnet — `FirebaseApp.cs` (process-wide app registry under a lock,
  `ArgumentException` on duplicate names, `Delete()`), `Messaging/FirebaseMessagingClient.cs` (500-message limit,
  `Task.WhenAll` per message, `RetryOptions.Default`), `Util/RetryOptions.cs` (internal; 4 retries, 30 s max wait),
  `Util/RetryHttpClientInitializer.cs` (Retry-After aware), `Messaging/FirebaseMessaging.cs` (`[Obsolete]` on
  `SendAllAsync`/`SendMulticastAsync`), `Messaging/Message.cs` (topic pattern)
- Google API client default retry predicates (503 only; all exceptions except cancellation):
  https://github.com/googleapis/google-api-dotnet-client/blob/main/Src/Support/Google.Apis.Core/Http/BackOffHandler.cs
- .NET support dates: https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core

Web Push (checked 1 Dec 2026):

- RFC 8030 (Generic Event Delivery Using HTTP Push), RFC 8291 (Message Encryption for Web Push, Appendix A test
  vector), RFC 8292 (VAPID), RFC 8188 (aes128gcm content coding): https://www.rfc-editor.org/
- `WebPush` package: https://api.nuget.org/v3/registration5-gz-semver2/webpush/index.json (1.0.13, 28 Apr 2026;
  previous 1.0.12, Jul 2021; depends on `Portable.BouncyCastle` 1.9.0) and
  https://github.com/web-push-libs/web-push-csharp (MPL-2.0)
- Angular service worker push payload (`notification`, `data.onActionClick`): https://angular.dev/ecosystem/service-workers/push-notifications
