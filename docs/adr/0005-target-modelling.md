# ADR 0005: Target modelling — a closed record hierarchy

- Status: Accepted
- Date: 24 Nov 2026

## Context

A notification goes to exactly one of: a device token, a list of tokens, a topic, or a condition. More kinds will
come (Firebase installation IDs, added to the Firebase SDK in 3.6.0; tags on other providers). A model with nullable
`Token`, `Tokens`, `Topic`, `Condition` fields allows "none" and "several", which every provider would have to check.

## Decision

An abstract record `PushTarget` with a `private protected` constructor and four sealed records: `DeviceTarget`,
`DeviceListTarget`, `TopicTarget`, `ConditionTarget`. Static factories on `PushTarget` and on `PushNotification`
(`ToDevice`, `ToDevices`, `ToTopic`, `ToCondition`). `PushNotification.Target` is required.

- Only this assembly can derive from `PushTarget`, so providers can `switch` over a known set.
- A new target type in a later minor version is not breaking for callers; providers that don't know it return
  `NotSupported` (the core checks `PushProviderCapabilities` before calling).
- Constructors reject null; empty or malformed strings are reported by validation as results, because they usually
  come from stored data, not code.
- `ToString()` never prints tokens, topics or conditions.

## Consequences

- "Exactly one target" is enforced by the type system.
- Pattern matching in providers is exhaustive in practice (with a default branch for future types).
- One extra type per target kind (4 small records).

## Alternatives considered

- **One class with nullable fields.** Invalid combinations possible; rejected.
- **An enum `TargetKind` plus a string/list value.** Still allows a list with kind `Topic`; weak typing; rejected.
- **A discriminated-union library (OneOf) or source generator.** Adds a dependency for what a closed hierarchy does
  natively; C# has no built-in unions in the versions we target. Rejected; revisit if C# unions ship and net8.0 is
  dropped.
- **Separate service methods per target (`SendToTopicAsync`…).** Grows the service interface with each new target
  and makes batches of mixed targets impossible. Rejected.
