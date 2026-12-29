# 0018. One exception for picture storage failures

Date: 29 Dec 2026. Status: accepted.

## Context

The S3 and Azure picture stores (ADR 0017) let their SDK's errors through: `AmazonS3Exception`, `RequestFailedException`,
`HttpRequestException` or an `AggregateException`, depending on the storage and the problem. The messages did not say which
setting to correct, applications needed different code per storage, and the upload route answered 500.

ADR 0003 returns results for expected delivery outcomes and throws for configuration mistakes. A missing bucket or a wrong
key is a configuration mistake, and `IPushImageStore` returns a key or an address, not a result, so an exception fits.

## Decision

1. **`PushImageStoreException`** in the Campaigns package, with a `Reason` to branch on, the `Store`, the storage's own
   `ErrorCode` and the SDK's error as `InnerException`. Custom stores can throw it too.
2. **Messages name the setting to correct** and never hold keys, connection strings or text from the storage.
3. **Settings keep `OptionsValidationException`** at start-up, the .NET standard. No second type for the same thing.
4. **Only storage failures are translated.** Cancellation and programming mistakes (`ArgumentException`) keep their type.
5. **Routes** answer 503 for `Unavailable` and 502 for the rest, with a plain message; the details go to the log (event 220).
   Reading and saving campaigns still works, without the address (event 221).
6. **`CheckOnStart`** is off by default, because a short storage outage must not keep an application from starting. It runs
   before other hosted services, for at most 30 seconds, and accepts credentials that may only upload.

## Consequences

- The S3 package now depends on `Microsoft.Extensions.Hosting.Abstractions`; the Azure SDK already brings it.
- Applications that need the SDK's error find it in `InnerException`.
- Wrong keys, missing buckets and containers, and no connection are tested against MinIO and Azurite. Answers they can't
  give (another region, ended temporary credentials, a missing Azure role) are tested with made-up responses only.
