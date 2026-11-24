# ADR 0006: Firebase client lifecycle

- Status: Accepted
- Date: 24 Nov 2026

## Context

Verified in the Firebase Admin .NET SDK 3.7.1 source (`FirebaseApp.cs`, `FirebaseMessaging.cs`):

- `FirebaseApp` instances live in a **process-wide static registry** keyed by name, guarded by a lock.
  `FirebaseApp.Create(options, name)` throws `ArgumentException` if the name already exists; `Create(options)` uses
  the name `[DEFAULT]`.
- `FirebaseApp.Delete()` removes the app from the registry and disposes its services (the messaging client disposes
  its `HttpClient`); using it afterwards throws `InvalidOperationException`. Deleting twice is a no-op.
- `FirebaseMessaging.GetMessaging(app)` returns one messaging instance per app, which is thread-safe.

So a library that calls `FirebaseApp.Create()` with a fixed name breaks the second host in the same process (test
suites with `WebApplicationFactory`, two containers), and one that uses `DefaultInstance` collides with an
application that already uses Firebase for something else.

## Decision

- An internal singleton `FirebaseClientHolder` (registered once with `TryAddSingleton`, `IDisposable`) owns the
  messaging client for the configuration.
- **Library-created app:** created lazily on first send, under a lock with a double-checked field
  (not `Lazy<T>`, see below), so concurrent first sends create exactly one app. The app name is
  `"Hexta.PushCampaigns-" + Guid.NewGuid().ToString("N")`, unique per holder, so it never collides with
  `[DEFAULT]`, with the application's own apps, or with another container in the same process. On
  `Dispose()` (container shutdown) the holder calls `app.Delete()`.
- **Application-provided app** (`AddFirebase(FirebaseApp app)`): used as is and **never deleted** by the library;
  the application owns it.
- Credentials are resolved once, at creation: `Credential` (code), `CredentialJson` (JSON or base64), `CredentialFile`,
  or Application Default Credentials. Options validation (`ValidateOnStart`) checks that exactly one source is set and
  that JSON parses, so most configuration mistakes stop the application at start-up. Creation errors that only appear
  later (for example ADC not available) are logged and thrown to the caller of that send. `Lazy<T>` with
  `ExecutionAndPublication` would cache that exception for ever, which is why the holder uses its own lock: a failed
  creation leaves the field empty and a later send tries again. A half-created app is deleted before the exception
  is rethrown.
- One Firebase project per container in v1 (decided 24 Nov 2026). Several projects (named configurations) can come later; the
  holder design extends to one holder per name.

## Consequences

- No static state in the library; no collisions in multi-host test processes.
- Lazy creation means the first send pays the start-up cost (credential parsing, token fetch happens on first
  request anyway). Eager creation could be added through an `IHostedService` if needed, at the cost of a hosting
  dependency; not in v1.
- The library never disposes what it didn't create.

## Alternatives considered

- **Use `FirebaseApp.DefaultInstance` / create the default app.** Collides with applications that already use
  Firebase; rejected.
- **A fixed app name** such as `"Hexta.PushCampaigns"`. Breaks two containers in one process; rejected.
- **Eager creation in the DI factory.** Runs during service resolution, can throw from unrelated resolutions, and
  makes `ValidateOnStart` ordering subtle; rejected in favour of options validation plus lazy creation.
- **One app per send.** Re-parses credentials and leaks HTTP clients; rejected.
