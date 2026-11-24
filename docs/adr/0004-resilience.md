# ADR 0004: Resilience — a small built-in retry

- Status: Accepted
- Date: 24 Nov 2026

## Context

Requirements: retry only transient failures; exponential backoff with jitter; honour Retry-After; configurable count
and per-attempt timeout; no infinite retries; stop at once on cancellation; **no nested retries that multiply
requests**; at-least-once delivery documented.

What the Firebase Admin SDK already does (verified in the 3.7.1 source, commit `7088f71`):

- `FirebaseMessagingClient` is created with `RetryOptions.Default`: up to **4 retries**, exponential backoff, waiting
  at most **30 s**, for **HTTP 503** and for **any exception except cancellation** (Google API client defaults:
  `DefaultHandleUnsuccessfulResponseFunc = status == 503`).
- It honours `Retry-After`; if the header asks for longer than 30 s it does not retry at all.
- `RetryOptions` is `internal` and `AppOptions` has no retry setting, so it **cannot be turned off or tuned** from
  outside (short of replacing the SDK's HTTP client factory and undoing its initialiser, which depends on SDK
  internals).
- It does **not** retry HTTP 429 (`QUOTA_EXCEEDED`) or 500 (`INTERNAL`), both of which FCM documents as retryable
  ("use exponential backoff with a minimum initial delay of 1 minute" for 429).

What else must be handled that a generic policy doesn't: a multicast to 500 devices returns 500 outcomes; only the
failed, retryable ones should be sent again, as a smaller multicast.

## Decision

A small built-in retry in the core (one internal class, roughly 150 lines with tests), no new dependency.

- The provider classifies each failure (`PushError.IsRetryable`, `RetryAfter`, `ProviderRetried`).
- The core retries a recipient only if `IsRetryable && !ProviderRetried`, and for `Timeout` only when
  `RetryOnTimeout` is on.
- Each retry sends one request containing only the recipients still failing; outcomes are merged back in order.
- Delay: `RetryAfter` when given, else full jitter `random(0, min(MaxRetryDelay, BaseDelay × 2^attempt))`. If
  `RetryAfter > MaxRetryDelay`, no in-process retry: the result keeps `IsRetryable = true` and `RetryAfter` for the
  caller's scheduler.
- Waits use `TimeProvider.Delay(delay, cancellationToken)`; cancellation ends everything immediately.
- Each attempt has its own timeout (`AttemptTimeout`, linked to the caller's token).
- The Firebase provider sets `ProviderRetried = true` for `Unavailable` (503) and transport failures, because the SDK
  has already retried them; `QuotaExceeded` gets `RetryAfter` = header or 60 s (so with default settings it is handed
  back to the caller rather than held in-process for a minute); `Internal` (500) is retried by us.
- Defaults: `MaxRetries = 2`, `BaseDelay = 1 s`, `MaxRetryDelay = 30 s`, `AttemptTimeout = 60 s` (raised to 120 s in
  [ADR 0010](0010-resilience-review.md)),
  `RetryOnTimeout = false`. `MaxRetries` is validated to 0–10.

## Consequences

- Zero extra packages for consumers.
- Worst case for one FCM request on 503: the SDK's 5 tries; we add none. On 500: our 3 tries; the SDK adds none.
  No multiplication.
- No circuit breaker, hedging or rate limiter in v1. A consumer who wants them can wrap `IPushNotificationService`
  with their own decorator or Polly pipeline; the docs will show how.
- Delivery is **at least once**: a timed-out request may have been delivered. Timeouts aren't retried by default;
  `CollapseKey` is documented for callers who enable it.

## Alternatives considered

| | Built-in | Polly v8 (`Polly.Core`) | `Microsoft.Extensions.Resilience` |
|---|---|---|---|
| New packages for consumers | 0 | 1 (`Polly.Core`) | 7+ direct (11.0.1: Microsoft.Extensions.Resilience, Polly.Extensions, Polly.RateLimiting, Microsoft.Extensions.Diagnostics, .Diagnostics.ExceptionSummarization, .Telemetry.Abstractions; Polly.Core 8.9.1 transitively) |
| Per-recipient partial retry | Natural | Possible with a results-based predicate and a closure that shrinks the request; awkward | Same as Polly |
| Retry-After | A few lines | `DelayGenerator` | Same as Polly |
| Respecting the SDK's own retries | Via `ProviderRetried` | Same predicate needed | Same |
| Version coupling | None | Consumers' own Polly version must be compatible | Tied to the Microsoft.Extensions release train (3 lines, see ADR 0001) |
| Features beyond retry (circuit breaker, hedging, rate limiting) | No | Yes | Yes |

Polly is excellent, but the features beyond retry aren't needed, the partial-retry logic is ours either way, and a
public library should not impose a dependency it doesn't need. `Microsoft.Extensions.Http.Resilience` (an
`HttpClient` handler) doesn't apply: the Firebase SDK builds its own HTTP clients and would stack retries on top of
its own. Revisit if v2 needs circuit breaking.
