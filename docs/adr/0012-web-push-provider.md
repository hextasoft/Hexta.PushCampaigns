# ADR 0012: Web Push provider — built on the base class library

- Status: Accepted (1 Dec 2026, Velkumar)
- Date: 1 Dec 2026

## Context

Phase 6 adds `Hexta.PushCampaigns.WebPush`: push to browsers through the standard Web Push protocol, without Firebase.
Three RFCs define it:

- **RFC 8030** (protocol): the application server POSTs the encrypted message to the subscription's endpoint URL with
  `TTL`, and optionally `Urgency` and `Topic` headers. The push service answers 201 Created (with a `Location` for the
  message), 404/410 when the subscription is gone, 413 when the payload is too large, 429 when rate limited.
- **RFC 8291** (message encryption): ECDH on P-256 between a fresh application-server key and the browser's `p256dh`
  key, HKDF-SHA-256 with the 16-byte `auth` secret, AES-128-GCM, the `aes128gcm` content coding of RFC 8188 (a header
  of salt, record size, key id; one record; a 0x02 padding delimiter).
- **RFC 8292** (VAPID): an ES256 JWT (`aud` = the endpoint's origin, `exp` at most 24 hours ahead, `sub` = a `mailto:`
  or `https:` contact) sent as `Authorization: vapid t=<jwt>, k=<public key>`.

A browser subscription is three values (endpoint URL, `p256dh`, `auth`); the core's targets carry one string token
([ADR 0005](0005-target-modelling.md)).

The [campaigns design](../campaigns-design.md) section 2 left open whether to use the `WebPush` NuGet package or a
small built-in encryptor. Facts checked on 1 Dec 2026 (nuget.org registration and the GitHub repository):

| | `WebPush` 1.0.13 (web-push-libs/web-push-csharp) | Built on the BCL |
|---|---|---|
| Licence | **MPL-2.0** (the repository's licence; the package declares only a licence URL). The campaigns design said MIT, which is wrong | MIT (ours) |
| Maintenance | 1.0.12 (July 2021) to 1.0.13 (28 Apr 2026): one release in almost five years; 22 open issues | Ours |
| Targets | `net8.0`, `net9.0`, `net10.0`, `netstandard2.1`, `net48`. No `net11.0` build (it would use `net10.0`, which works) | Whatever we target |
| Dependencies | `Portable.BouncyCastle` 1.9.0 — a package its authors deprecated in favour of `BouncyCastle.Cryptography`, with published advisories against the 1.9.x line | None beyond the core |
| API fit | Its own `WebPushClient` owns an `HttpClient`, throws `WebPushException` per failure, takes `VapidDetails` | We shape it to the provider contract and results |

Everything the protocol needs is in `System.Security.Cryptography` on every framework we target (net8.0 and later):
`ECDiffieHellman` with `DeriveRawSecretAgreement` (added in .NET 8), `HKDF`, `AesGcm` with an explicit tag size, and
`ECDsa.SignData`, whose default signature format is the IEEE P1363 `r || s` that JWS ES256 requires. The encryption is
about 60 lines, and RFC 8291 Appendix A gives a full test vector.

## Decisions

1. **Implement encryption and VAPID ourselves on the BCL; no third-party package.** The package adds an MPL-2.0
   dependency to an MIT library, pulls in a deprecated BouncyCastle build that security scanners flag, and is barely
   maintained; the BCL code is short and is checked byte for byte against the RFC 8291 test vector and by verifying
   our own VAPID signatures. A new ephemeral key and a random 16-byte salt are used for every message.
2. **The device target is the subscription, encoded as one token string; no core change.** A `DeviceTarget` /
   `DeviceListTarget` token is the subscription's compact JSON — exactly what the browser's
   `JSON.stringify(subscription)` gives: `{"endpoint":"https://…","keys":{"p256dh":"…","auth":"…"}}` (other members,
   such as `expirationTime`, are ignored). It has no spaces, is well under the core's 4,096-character token limit, and
   comes back unchanged as `PushDelivery.Recipient`, so the caller knows which stored subscription to delete. A public
   `WebPushSubscription` record builds and parses the token for applications that store the three values separately.
   A token that does not parse, or has keys of the wrong size, fails as `InvalidToken` for that recipient only (no
   request is made, and the token is not flagged for removal). Topics and conditions are not supported (Web Push has
   no server-side fan-out); the core returns `NotSupported` for them from the declared capabilities.
3. **Endpoints are limited to known push services by default.** The endpoint comes from a browser, so it is untrusted
   input: without a check, anyone who can register a subscription could make the server POST to an internal address.
   Only `https` endpoints whose host is, or ends with, one of `fcm.googleapis.com`, `push.services.mozilla.com`,
   `notify.windows.com` or `push.apple.com` are sent to; others fail as `InvalidToken`. Applications can replace the
   list (`AllowedEndpointHosts`). Decided: the allow-list stays on by default.
4. **HTTP through `IHttpClientFactory`** (a named client, `Hexta.PushCampaigns.WebPush`), so connections are pooled and
   DNS changes are picked up, and applications can add handlers or a proxy. This adds `Microsoft.Extensions.Http` (one
   version line per framework, like the other Microsoft.Extensions packages) to this package only; the core keeps its
   "no `Microsoft.Extensions.Http`" rule. Tests replace the primary handler with
   `ConfigurePrimaryHttpMessageHandler`. The client has no retry handler: the core retries, so failures are reported
   with `ProviderRetried = false`.
5. **Payload: one JSON shape that Angular's service worker shows as is and any service worker can read.**
   `{"notification":{"title","body","icon","image","badge","tag","requireInteraction","data":{…}}}`; `data` holds the
   notification's data, `link` (the core's `LinkDataKey`) and, when there is a link,
   `onActionClick.default = {"operation":"navigateLastFocusedOrOpen","url":…}` so a tap opens the page with no custom
   code. A data-only notification is `{"data":{…}}` with no `notification` member, so nothing is shown. The data key
   `onActionClick` is reserved. `Link` must be `https` (or `http` on loopback for local testing): browsers can't open
   app links. Decided: this is the only payload shape (no flat or configurable format).
6. **Size limit checked exactly.** RFC 8030 requires push services to accept 4,096 bytes of encrypted body; the
   `aes128gcm` overhead is 86 bytes of header, 1 delimiter byte and a 16-byte tag, so the JSON payload may be at most
   **3,993 bytes**. A validator builds the real payload and measures it, so unlike the Firebase estimate
   ([ADR 0010](0010-resilience-review.md)) a passing notification always fits.
7. **Header mapping.** `TTL` = `TimeToLive` or the configured default (4 weeks), in whole seconds. `Urgency` =
   `high`/`normal` from `Priority`, else the configured default (`very-low`, `low`, `normal`, `high`), else no header.
   `Topic` = `CollapseKey` when it is a valid Web Push topic (1–32 URL-safe base64 characters), else the configured
   default; `CollapseKey` is also the notification `tag`, so the browser replaces an older notification with the
   same key.
8. **Error mapping.**

   | Response | Category | Notes |
   |---|---|---|
   | 201/202/200 | success | `MessageId` = the `Location` header, if any |
   | 404, 410 | `TokenNotRegistered` | Subscription expired or the user unsubscribed: delete it |
   | 413 | `ProviderRejected` (`PayloadTooLarge`) | Message refused; subscription kept |
   | 429 | `RateLimited` | `RetryAfter` from the header (seconds or a date); none → 60 seconds, as the Firebase provider assumes |
   | 500–599 | `ProviderUnavailable` | `RetryAfter` from the header; retried by the core |
   | 400 | `ProviderRejected` (`BadRequest`) | Invalid request; subscription kept |
   | 401 | `AuthenticationFailed` | This server's VAPID authorization was refused; subscription kept |
   | 403 | `TokenNotRegistered` | The subscription was made with a different VAPID public key, so it can never receive our messages (like Firebase's `SenderIdMismatch`): delete it. Exceptions below |
   | other 4xx | `ProviderRejected` | |
   | anything else | `Unknown` | |
   | `HttpRequestException` | `NetworkFailure` | Retried by the core |
   | timeout of the HTTP client (caller did not cancel) | `Timeout` | |

   **Guard against our own misconfiguration.** If the server's keys are wrong, every browser answers 403, and
   removing on 403 would wipe every stored subscription. So a 403 is an authentication failure (`AuthenticationFailed`,
   subscription kept) instead when either:

   - every recipient that got an answer in one provider call (at least 2) was refused with 401 or 403; or
   - the answer names the JWT itself (the first 1 KB of a 401/403 body contains "JWT", as in Apple's `BadJwtToken` and
     `ExpiredJwtToken`).

   Either case logs one warning per call (push-service host and count or status only, never keys or the answer text).

   **Amended in 0.9.2: a 403 removes only at a push service that has accepted our keys.** A single-recipient call has
   no other recipients to compare with, and campaigns send one notification per person, so the all-refused rule never
   applied to them: after a key change every campaign browser was removed. Now the provider remembers, for the life of
   the process, each push-service host that has answered 2xx to this server. A plain 403 (not naming the JWT) is
   `TokenNotRegistered` only at such a host; anywhere else it is `AuthenticationFailed` (code `Forbidden`, not
   retryable), the subscription is kept, and one warning per call names the host and count. Changing the keys needs a
   restart (the signer reads them once), so a restart with new keys starts with no proven hosts and removes nothing;
   once some browsers subscribed with the new keys succeed at a host, older subscriptions there that answer 403 are
   removed, because they can never receive this server's messages. A host where no subscription ever succeeds keeps
   its 403 subscriptions; they are counted as failed, not removed. The start-up check (decision 10) still catches keys
   that are malformed or don't belong together.

   Messages are fixed library text; the response body (which may echo the endpoint) is never put in results or logs,
   and it is read only for that 1 KB "JWT" check.
9. **VAPID tokens** live 12 hours and are cached per push-service origin until one hour before they expire, so a large
   send signs a handful of JWTs, not one per recipient. The cache holds at most 64 origins.
10. **Keys from configuration, never logged.** `PublicKey` (65-byte uncompressed P-256 point) and `PrivateKey` (32-byte
    scalar), both base64url — the format every Web Push library and the browser's `applicationServerKey` use.
    Start-up validation checks the subject, both key sizes and that the two keys belong together (sign and verify),
    naming the setting but never its value. `VapidKeyPair.Generate()` makes a new pair.
11. **Concurrency.** Each provider call sends at most `MaxConcurrentRequests` requests at once (default 10, 1–64), in
    calls of at most 100 subscriptions; with the core's default `MaxConcurrency` of 2, at most 20 requests are in
    flight. Decided: keep 10.

## Consequences

- No new third-party dependency; the package depends on the core and `Microsoft.Extensions.Http` only.
- We own the cryptography code. It is small, uses only BCL primitives, and is pinned by the RFC test vector; a mistake
  in it would show as every browser rejecting the message, not as a silent weakness.
- A product that stores subscriptions as three columns converts them with `WebPushSubscription.ToToken()`.
- **One provider per container** (architecture.md decision 3) held when this was written, so one host couldn't send
  through Firebase and Web Push at the same time. *Superseded on 1 Dec 2026 by
  [ADR 0015](0015-several-providers-and-routing.md):* several providers may be registered when
  `PushCampaigns:DefaultProvider` is set, each recipient names its provider, and `AddWebPush` registers its limits with
  `AddProviderValidator<WebPushProvider, WebPushLimitsValidator>()` so its https-only link rule applies to browser
  recipients only. The campaigns engine maps each device kind to a provider (`Campaigns:Providers`, for example
  `"Browser": "WebPush"`), so one campaign reaches phones and browsers.
- Angular's service worker needs no custom code; other service workers read `event.data.json().notification`.

## Alternatives considered

- **The `WebPush` package.** Rejected for the licence, the deprecated BouncyCastle dependency and the maintenance
  record (table above).
- **`Lib.Net.Http.WebPush`** (MIT, BCL-based on .NET 5+). Better than `WebPush`, but still a dependency for 200 lines of
  code, with its own client type and exceptions to translate. Rejected for the same reason the core has no JSON or
  resilience library.
- **A new `WebSubscriptionTarget` in the core.** Typed, but a core public-API change and a third type for "one
  device"; the token string already round-trips through `PushDelivery.Recipient`. Revisit if other providers need
  structured targets.
- **Our own `HttpClient` with `SocketsHttpHandler.PooledConnectionLifetime`.** No extra package, but applications could
  not plug in handlers or proxies the usual way.
- **A flat payload (`{"title","body",…}`).** Slightly smaller, but Angular's service worker would show nothing without
  custom code.
