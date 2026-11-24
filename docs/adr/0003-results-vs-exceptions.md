# ADR 0003: Results for outcomes, exceptions for mistakes

- Status: Accepted
- Date: 24 Nov 2026

## Context

Push sending fails often and normally: tokens expire, apps are uninstalled, providers throttle. A multicast send to
1,000 devices can have 950 successes and 50 failures of three kinds. Callers must act on each failure (delete the
token, retry later, alert). Exceptions can't express partial success, cost a lot when thrown per recipient, and are
easy to forget to catch.

## Decision

- **Results** for every expected outcome: validation failures, unsupported targets, every provider error, timeouts of
  a single attempt, partial delivery. `SendAsync` returns `PushSendResult` with one `PushDelivery` per recipient;
  `SendBatchAsync` returns `PushBatchResult`. Errors are `PushError` with a `PushErrorCategory`, a safe message,
  the provider's code, `IsRetryable`, `RetryAfter` and `ProviderRetried`.
- **Exceptions** for programming and configuration errors: `ArgumentNullException` for null arguments,
  `ArgumentException` for a batch over the configured cap, `OptionsValidationException` at start-up for invalid
  options, including when no provider (or more than one) is registered.
- **Unexpected infrastructure failures** (an exception from the provider SDK that is not a recognised provider error)
  propagate. They are never swallowed into a vague result.
- **Cancellation** by the caller throws `OperationCanceledException`. A per-attempt timeout (the library's own, the
  caller did not cancel) is a `Timeout` result.

## Consequences

- Callers must check results. The API makes this natural (`Succeeded`, `ShouldRemoveToken`, `Error`) and the docs show
  it in every example.
- Results hold the recipient (token) so callers can update storage; `ToString()` on results never prints it.
- Error messages are fixed library strings, so they are safe to show and log; raw SDK exception text (which can echo a
  token) is never copied into a result.

## Alternatives considered

- **Exceptions for all failures** (as the Firebase SDK does for single sends). Can't express partial success; every
  caller writes the same try/catch mapping. Rejected.
- **A generic `Result<T>` / `OneOf` library.** Adds a dependency and a second vocabulary; a purpose-built result
  class is clearer. Rejected.
- **Results for validation but exceptions for provider errors.** Inconsistent; provider errors are the most common
  expected failures. Rejected.
