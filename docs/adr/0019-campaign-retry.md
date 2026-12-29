# 0019. Campaigns try passing failures again

Date: 29 Dec 2026. Status: accepted.

## Context

The core retries a failed device up to twice, within seconds (ADR 0004). It hands longer waits back to the caller: Firebase
asks for 60 seconds on a rate limit, and its SDK has already retried an outage. The campaign dispatcher is that caller, and it
recorded those people as failed for good, although `IsRetryable` said another try could work. An outage of a few minutes lost
everyone in the chunks sent during it.

## Decision

1. **No result yet.** A person none of whose devices got the push, with at least one retryable error, gets no result. The
   dispatcher already sends only to people without one, so a later run tries exactly them.
2. **The campaign goes back to the schedule**, as for quiet hours, for 5 minutes or for the longest `RetryAfter` of the run.
   Each try plans the whole audience again, so it is not done more often. Opt-outs, caps and quiet hours therefore still
   count. Quiet hours that end during the wait end with it.
3. **`Dispatcher:RetryMinutes`** (default 60, 0 to 1,440) is the limit; then the failure is recorded. A `RetryAfter` longer
   than the limit is a failure at once.
4. **The limit counts from the scheduled time, or from the end of the person's quiet hours after it.** Both are known, so
   nothing is stored and no application needs a migration. The campaign's first run always allows one more try, also when it
   started late. A run counts from its start, so a long send doesn't use up the time of the people at its end.
5. **Timeouts are not tried again**, nor is a person with any device that timed out: the push may have arrived.
6. **A person reached on one device is done.** Their other devices are not tried again.

## Consequences

- A campaign with such failures finishes up to about an hour later. Its report says `waiting`, with the time it continues.
- During a long outage each run plans the audience and calls the provider again: about 13 runs with the default limit.
- Someone whose first try comes in a later run and after the limit (the dispatcher was off for hours after the campaign had
  begun) is not tried again.

## Alternatives

- A column for the attempts or the first try: exact, but every application would need a migration.
- Waiting inside the run: holds the lease and the memory, and is lost on a restart.
