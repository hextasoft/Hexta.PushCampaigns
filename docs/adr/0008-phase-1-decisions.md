# ADR 0008: Decisions on the phase 1 open questions

- Status: Accepted
- Date: 24 Nov 2026

## Context

Phase 1 ended with eight open questions (architecture.md section 13). The maintainer answered them before the core
was built. This ADR records the answers that are not already covered by another ADR, and what each changes.

## Decisions

1. **Target frameworks.** net8.0 stays in every 1.x release, next to net10.0 and net11.0. See ADR 0001.
2. **Registration tokens in v1.** `DeviceTarget` and `DeviceListTarget` carry FCM registration tokens. Firebase
   installation IDs (the SDK's `Fid`/`Fids`, added in FirebaseAdmin 3.6.0) come later as a new target type in a minor
   version; the closed target hierarchy (ADR 0005) makes that non-breaking. The Firebase provider uses the deprecated
   `Token`/`Tokens` properties with a scoped `#pragma warning disable CS0618` and a comment giving this reason.
3. **One Firebase project per container in v1.** No named providers, no resolver.
4. **Links.** `PushNotification.Link` maps to the Web Push link field (`webpush.fcm_options.link`) and is also copied
   into the data payload under the key `link`, where mobile apps read it. When `Link` is set, `link` is a reserved
   data key: the core validator rejects a notification that has both `Link` and `Data["link"]`, so the two can never
   disagree. The key is fixed (not an option), which keeps every app on the same convention.
5. **Token removal.** `PushDelivery.ShouldRemoveToken` is true only for `TokenNotRegistered`. FCM `InvalidArgument`
   means "message rejected" (`ProviderRejected`) and the token is kept; `InvalidToken` (empty or malformed) is
   reported but not flagged for removal, because it can come from a caller bug rather than a dead device. (FCM
   `SenderIdMismatch` was later classed as not registered: ADR 0009.)
6. **Concurrency defaults.** `MaxConcurrency = 2` provider calls at once per send or batch, `ChunkSize = 500`
   tokens per call. Both configurable.
7. **No per-message Firebase hook** (a callback editing the built SDK message) in v1.
8. **Public result factories.** `PushSendResult.Create` and `Rejected`, `PushBatchResult.Create`,
   `PushDelivery.Success` and `Failure` are public so applications can build results in their own tests.

## Consequences

- The Firebase provider will carry one documented deprecation suppression until installation IDs are supported.
- Applications must treat `InvalidToken` and `ProviderRejected` as "investigate", not "delete".
- Defaults are conservative (at most 1,000 requests in flight to FCM); high-volume senders raise `MaxConcurrency`.

## Alternatives considered

Each question listed its alternatives in architecture.md (phase 1 version): dropping net8.0 at 1.0.0, moving to
installation IDs now, named Firebase configurations, a configurable link data key or no `Link` field, treating
`InvalidArgument` as an invalid token, higher concurrency defaults, a raw message hook, and internal-only result
construction. Each was declined for the reason given in the decision above.
