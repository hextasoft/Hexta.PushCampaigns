# 0020. Wrong Firebase settings

Date: 29 Dec 2026. Status: accepted. Limits decision 1 of ADR 0009.

## Context

Checked with the published 0.10.0 package and wrong settings, or read in the code:

- With the key of another project, Firebase answers `SenderIdMismatch` for every device. ADR 0009 treats that as "not
  registered", so one campaign marked every device it reached inactive, until its owner opened the app again.
- When Google refuses the key, the message never reaches Firebase. A single send threw Google's `TokenResponseException`; a
  multicast reported `Unknown`, because the SDK replaces the exception and keeps only its text.
- `CredentialFile` was only checked to exist. A damaged file failed at every send.
- One campaign's exception ended the dispatcher's run, so other due campaigns waited for the next one.

## Decision

1. **A device of another project is kept until the key has reached a device** since the process started, as Web Push does for
   changed VAPID keys (ADR 0012). It is `AuthenticationFailed` with the code `SenderIdMismatch`, logged once per process. A
   topic doesn't count: it belongs to the key's own project.
2. **A refused key is a result**, `AuthenticationFailed` with Google's short code. Statuses 408, 429 and 5xx of the token server
   are `ProviderUnavailable`, so campaigns try again. Text from the server is never kept.
3. **After a multicast with a failure that has no cause, one validate-only message finds it**, because a single send throws the
   real exception. Reading the exception's text instead would break with any SDK update.
4. **`CredentialFile` is read and parsed at start-up**, like `CredentialJson`.
5. **`CheckOnStart`**, off by default as for the picture stores (ADR 0018): a validate-only message to a topic, for at most 30
   seconds. It needs a valid key, the project and the permission, and delivers nothing.
6. **A campaign that throws doesn't hold up the others.** Its exception is thrown after them, so callers still see it.

## Consequences

- After an intended move to another project, old devices are removed only once a device of the new project got a push.
- If some devices already registered with the wrong project, the key does reach a device, and the others are then removed.
- `CheckOnStart` can't find the wrong project, because only a device token shows it.
- Credentials that can't be loaded at all (no Application Default Credentials) still throw at the first send. The campaign
  keeps its recipients and is tried again when its lease ends.
- People recorded as failed because of a refused key are not sent that campaign again.
