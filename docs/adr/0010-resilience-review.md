# ADR 0010: Resilience review (phase 4)

- Status: Accepted
- Date: 24 Nov 2026

## Context

Phase 4 reviews the resilience defaults set in [ADR 0004](0004-resilience.md) and [ADR 0008](0008-phase-1-decisions.md)
now that the Firebase provider exists. The maintainer answered five questions. Facts that shaped the answers (checked
in the FirebaseAdmin 3.7.1 source and the FCM documentation):

- Inside one multicast call the SDK starts one HTTP request per token (`Task.WhenAll` over the chunk), so the requests
  in flight to FCM are at most `MaxConcurrency × ChunkSize`.
- On HTTP 503 and on network failures the SDK retries by itself, up to 5 tries with exponential backoff that honours
  `Retry-After`. A slow chunk can therefore spend well over a minute inside the SDK before it returns.
- A per-attempt timeout that fires while the SDK is still retrying reports the whole chunk as `Timeout`. Timeouts are
  not retried by default (the message may already have been delivered), so a timeout that is too short turns slow
  but successful sends into failures the caller can't tell apart.
- FCM is the final judge of payload size; it refuses messages over 4,096 bytes (2,048 for topic sends) with
  `InvalidArgument`, which the library already reports as `ProviderRejected`.

## Decisions

1. **`AttemptTimeout` default raised from 60 s to 120 s.** This leaves room for the SDK to finish its own 503 and
   network retries for a whole chunk before the library gives up on it. The range stays 100 ms to 10 minutes, and the
   caller's cancellation token still stops everything at once, so a stuck call can't hold a request open longer than
   the caller allows.
2. **`ChunkSize` default lowered from 500 to 250.** With `MaxConcurrency = 2`, at most 500 requests are in flight to
   FCM instead of 1,000, which is gentler on the connection pool of a small server and on the project's FCM quota. A
   chunk that times out or fails affects 250 tokens, not 500. The cost is twice as many provider calls, which is
   negligible at the sizes small businesses send (hundreds to a few thousand tokens). The provider's maximum (500 for
   Firebase) still caps any larger value an application sets.
3. **No circuit breaker in v1.** Retries are already bounded (`MaxRetries` 0–10, default 2, and never on top of the
   SDK's own retries), and a long `Retry-After` is handed back to the caller instead of being waited out. A breaker is
   per-process state that would duplicate what the caller's scheduler (Hangfire, a queue, a hosted service) already
   does, and its thresholds depend on the application's traffic. Applications that want one wrap
   `IPushNotificationService` with their own decorator or a Polly pipeline, as ADR 0004 says. We revisit this if
   production metrics (`hexta.push.deliveries` by `push.error.category`) show sustained `ProviderUnavailable` periods that waste
   work.
4. **The payload size check stays an estimate.** The library adds up the UTF-8 bytes of the title, body, image URL,
   data and link and refuses anything over the FCM limit before sending, which catches the common mistake (a large
   data payload) cheaply. It does not rebuild FCM's exact JSON: that would copy the SDK's encoding and drift when it
   changes. A message just under the limit can still be refused by FCM because of JSON overhead; that comes back as
   `ProviderRejected` with the token kept, and the docs say so.
5. **A live test against a real Firebase project waits for a test project from the maintainer.** It runs only when
   the environment variables are set, uses dry-run (`validate_only`) so no device receives anything, and never runs
   in CI without them.

## Consequences

- Applications that relied on the old defaults get smaller chunks and a longer timeout without changing anything.
  Both are configuration values, so one that wants the old behaviour sets `ChunkSize = 500` and
  `AttemptTimeout = 00:01:00`.
- A send of 1,200 tokens now makes 5 provider calls (250, 250, 250, 250, 200) instead of 3.
- Nothing new to install, and no new public API.

## Alternatives considered

- Keep 60 s: risks reporting a chunk as `Timeout` while the SDK is still retrying a 503, and those timeouts are not
  retried by default.
- A built-in circuit breaker (Polly or our own): extra state and tuning in a library, for a failure pattern the
  caller's scheduler handles better.
- Serialising the exact FCM message to measure it: precise, but couples the library to the SDK's encoding.
