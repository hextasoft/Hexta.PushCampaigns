# ADR 0002: Package split

- Status: Accepted
- Date: 24 Nov 2026

## Context

The core must stay free of any provider SDK so new providers can be added and applications can unit-test without
Firebase. Each extra package costs a version to keep in step, a README, a release step and a reserved name on
nuget.org. Provider authors need the contracts (`IPushNotificationProvider`, the model, `PushError`).

## Decision

Two packages in v1:

| Package | Contents |
|---|---|
| `Hexta.PushCampaigns` | Contracts **and** core (model, targets, results, validation, orchestration, retry, DI, options, logging) |
| `Hexta.PushCampaigns.Firebase` | The FCM provider only |

No `Hexta.PushCampaigns.Abstractions` package. Both packages are versioned together (same version number).

## Consequences

- A provider author references the core package. Its dependencies are only the Microsoft.Extensions abstractions
  (DI, Options, Logging, Options configuration binding), which a provider needs anyway; the core adds no third-party
  dependency.
- If a separate contracts package is ever needed, the contract types move to `Hexta.PushCampaigns.Abstractions`
  **with the same namespace**, and the core adds `[TypeForwardedTo]` for each. Existing consumers and providers keep
  compiling and running without changes.
- Future providers (`Hexta.PushCampaigns.Azure`, `.Amazon`) each get their own package.

## Alternatives considered

- **Three packages (Abstractions, core, Firebase).** The usual Microsoft.Extensions pattern, worth it when the core
  is heavy or many third parties write providers. Neither is true yet; it can be done later without a breaking change.
- **One package including Firebase.** Forces `FirebaseAdmin` and the Google API client libraries on every consumer,
  including those using another provider or only writing tests. Rejected.
