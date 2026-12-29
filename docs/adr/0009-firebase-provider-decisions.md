# ADR 0009: Firebase provider decisions

- Status: Accepted
- Date: 24 Nov 2026

## Context

Phase 2 ended with four open questions about the Firebase Cloud Messaging provider. The maintainer answered them
before phase 3. Facts that shaped the answers (checked in the FirebaseAdmin 3.7.1 source):

- `FirebaseMessagingException` has only internal constructors, so tests can't create one through the public API.
- Inside `SendEachForMulticastAsync`, the SDK catches **every** exception per message, including cancellation, and
  turns it into a failed response with `ErrorCode.Unknown`. A cancelled multicast therefore returns "failures", not an
  `OperationCanceledException`.
- Network failures arrive as a `FirebaseMessagingException` with no messaging error code and an inner
  `HttpRequestException`; the SDK has already retried them.

## Decisions

1. **`SenderIdMismatch` is treated as not registered** (`TokenNotRegistered`, so `ShouldRemoveToken` is true). The token
   was issued for a different Firebase project, so it can never receive this project's messages; keeping it only
   produces the same failure on every send. This differs from `InvalidArgument`, which FCM also returns for a bad
   payload: removing tokens on `InvalidArgument` could wipe valid tokens because of a bug in the message, so that
   stays `ProviderRejected` and the token is kept. `ProviderCode` still says `SenderIdMismatch`, so an application
   that suspects it is using the wrong project can tell the two apart. *Limited on 29 Dec 2026 by
   [ADR 0020](0020-wrong-firebase-settings.md): the token is kept until the key has reached a device.*
2. **Testing through a thin internal seam.** The provider calls Firebase only through an internal interface with two
   methods (single send and multicast send) that returns library-level outcomes. The real implementation turns each
   `FirebaseMessagingException` into a neutral failure record (messaging code, platform code, HTTP status,
   Retry-After, transport flag); error mapping, message mapping, chunk handling and lifecycle are unit-tested with
   fakes. The adapter itself is tested against the real SDK with a fake HTTP handler (genuine FCM error responses,
   parsed offline), and the exception conversion also directly, by building SDK exceptions through their internal
   constructor with reflection (tests only). An optional integration test talks to real Firebase only when
   environment variables are set, uses validate-only (dry run) sends, and is skipped otherwise (locally and in CI).
3. **Credentials: exactly one source.** Service-account JSON (plain or base64), a key file path, Application Default
   Credentials, or a `GoogleCredential` / existing `FirebaseApp` given in code. Checked at start-up
   (`ValidateOnStart`): exactly one source, the JSON parses as a service-account key, the file exists. Error messages
   name the setting, never its value; nothing about credentials is logged.
4. **HTTP 429 without Retry-After: assume 60 seconds** (FCM asks for at least one minute). With the default
   `MaxRetryDelay` of 30 seconds the library does not wait in-process: the delivery comes back as `RateLimited`,
   `IsRetryable = true`, `RetryAfter = 60 s`, for the caller's scheduler to retry later.

Also fixed by this phase:

- After a multicast call returns, the provider checks the cancellation token and throws
  `OperationCanceledException` if it was cancelled, so SDK-swallowed cancellations are not reported as `Unknown`
  failures (and the core's per-attempt timeout is reported as `Timeout`).
- Registration tokens use the SDK's deprecated `Message.Token` / `MulticastMessage.Tokens` (ADR 0008, decision 2),
  inside one small method with a scoped `#pragma warning disable CS0618` and a comment giving the reason.

## Consequences

- Applications delete tokens on `SenderIdMismatch` automatically if they follow `ShouldRemoveToken`. If a server is
  pointed at the wrong Firebase project by mistake, every token looks unregistered; the start-up log line with the
  project id and the `SenderIdMismatch` provider code make that visible.
- The seam adds one internal interface and one small adapter class; nothing public.

## Alternatives considered

- `SenderIdMismatch` as `InvalidToken` (kept): safer against a misconfigured project, but leaves dead tokens forever.
- Faking the SDK's HTTP layer (`HttpClientFactory`) to test real exceptions: tests the SDK more than this library and
  depends on its retry internals. Kept for the optional integration test only.
- Waiting 60 s in-process on 429: holds a request open for a minute; a caller's scheduler handles it better.
