# 0017. Ready-made picture stores for S3 and Azure Blob Storage

Date: 29 Dec 2026. Status: accepted.

## Context

`IPushImageStore` (ADR 0014) lets an application keep uploaded campaign pictures anywhere, and the docs had S3 and Azure
classes to copy. Every product copied the same code, had to know Cloudflare R2's special settings, and got no start-up
checks. The copied classes also signed whatever key a campaign held, and keys come back from the campaign editor.

## Decision

1. **One package per storage SDK**: `Hexta.PushCampaigns.Images.S3` (Amazon S3, MinIO, R2) and
   `Hexta.PushCampaigns.Images.AzureBlob`, as ADR 0002 does for providers. Nobody gets an SDK they don't use. Both
   reference only the Campaigns package, so a worker without ASP.NET Core can use them.
2. **Public or signed.** `PublicBaseUrl` set: the key is added to it. Not set: a signed address, made per send, for up to
   7 days (the limit of both services). A plain http storage address is refused unless there is a public https one.
3. **Only keys under `KeyPrefix` are signed.** Any other key gets the plain address, which a private bucket refuses, and
   a warning. It does not throw, because one odd key must not stop a campaign or the campaign list.
4. **S3-compatible storage gets a whole-picture signature** (no streamed signature, no trailing checksum), because R2
   refuses those. Amazon S3 keeps the SDK's defaults.
5. **Managed identity in Azure** signs with a user delegation key, reused for an hour. `Azure.Identity` is not a
   dependency: the application passes its own `BlobContainerClient`.
6. **Temporary AWS credentials** (IAM roles) make signed addresses that end early, so the store warns once.
7. **SDK versions.** `AWSSDK.S3` stays on 4.0.x as the minimum: 4.1 brings `System.IO.Hashing` 11, which warns on net8.0.
   The tests also passed with 4.1.100.2. On net8.0 the Azure package asks for the patched `System.Text.Json`.
8. **Shared rules are a linked source file** (`src/Shared/ImageStoreRules.cs`), not another package or public API.
9. Pictures are never deleted and the bucket or container is never created, as with the other stores.

## Consequences

- Two more packages to release with the others.
- The tests upload to and download from MinIO and Azurite in Docker (net10.0). Without Docker they are skipped locally
  and fail in CI. R2, IAM roles and a real managed identity still need a check by hand.
