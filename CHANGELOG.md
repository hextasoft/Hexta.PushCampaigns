# Changelog

Changes to the .NET packages (`Hexta.PushCampaigns.*`). The Flutter package has its own
[CHANGELOG](clients/flutter/hexta_push/CHANGELOG.md); the npm packages list theirs in their READMEs.

## 0.10.2

No public API is removed or changed; one overload is added.

### Fixed

- **A picture store that fails no longer leaves a campaign "sending" for ever.** A due campaign whose picture address
  can't be made now waits and is tried again about every 5 minutes within `Campaigns:Dispatcher:RetryMinutes` (default
  60; log event 109). After that, everyone still to receive it is recorded as failed with "The picture could not be
  prepared" and the store's reason, and the campaign is finished (log event 110). Before, it was tried again at every
  lease, without end. The store is also no longer asked while everyone is in their quiet hours.
- **Receipts from many phones behind one address are all counted.** `/delivered` and `/opened` were limited per caller
  address (`Endpoints:ReceiptsPerMinute`), so a shop's Wi-Fi or a mobile network lost reports. The limit now applies to
  each open token; refused reports (no token, a forged or overlong one, an unreadable body) still count against the
  address. Tokens over 1,024 characters are refused before they are checked.
- **Browser pushes open the right page.** A browser campaign push whose page is a full https address (an https link, or a
  link key with `LinkBaseUrl` set) now sets the notification's link, so Angular's service worker and Firebase open it on a
  tap. In those pushes `data.link` is then that address instead of the key; `data.url` is unchanged. The sample service
  workers (`samples/…Campaigns/wwwroot/sw.js`, `clients/react/demo/public/sw.js`) read `data.url`.
- **Archived reports show the skipped count.** After `Retention.ResultsDays`, the report showed 0 skipped.
- **A sender policy the application never added gives 403, not 500.** The message says sending is not set up yet, and log
  event 230 (endpoints) names the policy and how to add it.
- **"Send a test to me" reaches a shop owner's customer device.** For tenant senders, the test went only to the editor's
  devices as one of the application's users; when there is none, it now goes to their devices as the tenant's customer.
- **Personalised text stays within the limits.** A title or text that fits as typed but not once `{FirstName}` gets its
  fallback is refused when the campaign is saved, and a long name that would pass the limit gets the fallback word
  instead ("Hi there") for that person.
- **`AddPushCampaigns()` reads the "PushCampaigns" section of the application's configuration**, for example
  `PushCampaigns:DefaultProvider`, which it used to ignore unless the section was passed in. `AddPushCampaigns(configure)`
  reads it first, then runs the code; `AddPushCampaigns(section)` reads only the section given.
- **Campaign pushes on iPhone play the default sound.** They named no sound, so iOS showed them silently. Android plays
  its notification channel's sound as before.
- **WebP pictures and iPhones.** iPhones can't show WebP in notifications. Without the SkiaSharp processor, a WebP upload
  is now refused for senders whose campaigns reach iPhones (the platform, by default), and `/config` leaves `image/webp`
  out of `image.types` for them.

### Added

- **`modelBuilder.ApplyPushCampaigns(this)`** (`ApplyPushCampaigns(ModelBuilder, DbContext)`): table names from the
  configured `PushCampaigns:Campaigns:Storage`. `ApplyPushCampaigns()` still uses the default names. Changing the names
  needs a migration.
- The samples have a `UserSecretsId`, and all three have `Properties/launchSettings.json` (Development), so
  `dotnet user-secrets` works with `dotnet run`.

### Docs

- Comments and docs corrected: `CampaignOptions.WeeklyCap` (per sender kind), quiet hours in `ScheduleAsync` and
  `DispatchDueAsync` (per person), `FirebasePushOptions.DryRun` (what Firebase still checks), and the picture key folders
  (`campaigns/` for the local folder and memory stores, `push-campaigns/` for S3 and Azure Blob).

## 0.10.1

### Fixed

- **A key of the wrong Firebase project no longer switches off your devices.** Firebase then says every device belongs to
  another project, and campaigns marked each one inactive. Now such devices are kept until the key has reached a device
  since start-up; the error is `AuthenticationFailed` with the code `SenderIdMismatch`, and log event 106 (Firebase) warns
  once. After that, a device of another project is still removed, as before.
- **A key Google refuses** (deleted, disabled, or a wrong server clock) is reported as `AuthenticationFailed`, for example with
  the code `invalid_grant`, and logged (event 105). It was `Unknown`, and a send to a single device threw Google's exception.
- **`CredentialFile` is checked at start-up**, like `CredentialJson`: a damaged file, one that can't be read or the app's
  `google-services.json` stops the start and names the setting. Before, every send failed.
- **A campaign that throws no longer holds up the others.** The rest of the due campaigns are sent first; then
  `DispatchDueAsync` throws as before (an `AggregateException` when several failed). Log event 108 names the campaign.

### Added

- **`PushCampaigns:Firebase:CheckOnStart`** (off by default) asks Firebase at start-up to check a message without delivering
  it, and stops the application when the key is refused, may not send, or Firebase can't be reached. It can't tell whether
  your devices belong to the key's project.

The npm and Flutter packages move to 0.10.1 with the .NET ones, without changes.

## 0.10.0

### Added

- **`Hexta.PushCampaigns.Images.S3`**: keeps uploaded campaign pictures in Amazon S3, MinIO, Cloudflare R2 or other
  S3-compatible storage. `AddS3ImageStore(configuration)`.
- **`Hexta.PushCampaigns.Images.AzureBlob`**: the same for Azure Blob Storage, with a connection string or a managed
  identity. `AddAzureBlobImageStore(configuration)`.
- Both give phones a public address (`PublicBaseUrl`) or a signed one made fresh for every send, and check their settings
  at start-up. They replace the classes to copy in the docs, and use the same picture folder.
- **`PushImageStoreException`**: one exception for picture storage failures, for S3, Azure and your own store. `Reason` says
  whether the bucket or container is missing, access is refused or the storage is down, and the message names the setting
  to correct. The editor's routes answer 502 or 503 with a plain message instead of 500, and campaigns can still be saved
  and read while the storage fails.
- **`CheckOnStart`** (S3 and Azure, off by default) stops the application at start-up when the bucket or container
  doesn't exist, the keys are refused or the storage can't be reached.
- **Campaigns try passing failures again.** People whose push failed because of a rate limit, a provider outage or the
  network are tried again about every 5 minutes for up to an hour, instead of being recorded as failed at once. Nobody who
  got the push gets it twice, and timeouts are not tried again. `Dispatcher:RetryMinutes` changes the time; 0 gives the old
  behaviour. No migration is needed.
- README: what a tap opens on phones and in browsers, and what happens when a push fails.

### Changed

- The report's `state` is `waiting` whenever the campaign continues at a known time, also when nobody has a result yet
  (it was `queued`). The pages' `stateWaiting` text no longer mentions only quiet hours.
- Log event 102 names the campaign, and 105 (resumed) is logged only after a dispatcher really stopped. New: 107, people
  tried again.

### Security

- **If you copied the S3 or Azure class from the docs:** without a public address, it signs any key a campaign holds, so
  someone who can edit campaigns could get a link to another private file in the same bucket or container. Use the new
  packages, which sign only pictures in their own folder, or add that check to your class. A bucket used only for
  pictures is not affected.

Docs: the README has an example for every storage. The npm and Flutter packages move to 0.10.0 with the .NET ones; their
only change is the `stateWaiting` text in the pages.

## 0.9.3
### Added

- **Pictures by web address in the editors** (React and Angular). Each picture slot has a web address field next to the
  upload, for a picture on any storage or CDN. The server always accepted `imageUrl`, but the pages had no field for it.
  Without a picture store (`image.upload` false) only the field is shown. A picture that doesn't load says so. New
  labels: `imageAddress…` and `imageNotLoaded`.

### Changed

- **`imageDark` is sent only when the dark picture is a different one.** Before, the light address was repeated, so a
  long signed address (S3, MinIO, Azure SAS) could push the message over the 4 KB limit. `hexta_push` and the iPhone
  extension already fall back to `image`; an app of your own that reads only `imageDark` must do the same.

### Fixed

- Docs: the S3 example now works with Cloudflare R2 (`DisablePayloadSigning`, `DisableDefaultChecksumValidation`).
- Docs: the README explains pictures: web addresses, how an image store works, and every store you can use. Its links
  now also work on nuget.org.

The Flutter package moves to 0.9.3 with the others and has no changes of its own.

## 0.9.2

### Fixed

- **A Web Push key change no longer removes campaign browsers.** Campaigns send one notification per person, so the
  "every recipient of a call was refused" guard never applied to them, and after a VAPID key change every browser
  that answered 403 was flagged for removal and marked inactive. Now a 403 removes a subscription only at a push
  service (Google, Mozilla, Apple, Microsoft) where this server's keys have already worked since the app started.
  Anywhere else the result is `AuthenticationFailed` (code `Forbidden`, not retryable), the subscription is kept, and
  warning 206 names the push service and the count. Subscriptions made with old keys are still removed once browsers
  with the current keys succeed at the same push service. See [ADR 0012](docs/adr/0012-web-push-provider.md),
  decision 8.

The npm and Flutter packages move to 0.9.2 with the .NET ones and have no changes of their own.

## 0.9.1

### Changed

- `Hexta.PushCampaigns.EntityFrameworkCore` on .NET 11 now needs EF Core 10.0.15 or later instead of 11.0.0, so apps
  on .NET 11 that still use EF Core 10 (for example because their database provider or a library they use is not on
  EF Core 11 yet) can use it. EF Core 11 still works and is what the tests use.

No other changes. The npm packages move to 0.9.1 with the .NET ones and have no changes of their own.

## 0.9.0 – first published release

The first version on nuget.org and npm. The changes below are against the unpublished code that the first products
built from source; anyone starting fresh can skip them. Fixes found while integrating the packages into the first product ([API design, section 12](docs/api-design.md)).

### Changed

- **Device language and time zone are kept when a registration leaves them out.** `RegisterDeviceAsync` and
  `UpsertDeviceAsync`: `null` keeps the stored value, an empty string clears it. `PUT /devices`: a field left out
  keeps, `null` or `""` clears. Before, both were replaced with null.
- **One canonical browser token.** `WebPushSubscription.ToToken()` now writes the endpoint as `Uri.AbsoluteUri` and
  trims the keys, the same as `PUT /devices` (new `PushDeviceTokens` in the core package). The registry stores the
  canonical form whichever spelling arrives and removes an older spelling of the same subscription; device reads
  return one device per subscription (`PushDeviceLists.WithoutDuplicates`); `DELETE /devices` matches any spelling.
- **`Endpoints:OpenTokenKey` in Development.** Still required everywhere else; in the Development environment the
  endpoints package now uses a temporary key for the process with a warning instead of refusing to start.

### Added

- `PushDevice.InactiveSince` and `IsActive`.
- `IPushCampaignStore.FindDevicesAsync(scope, tokens)`: known devices, active and inactive.
- `IPushCampaignStore.AddDeviceIfNewAsync(device)` and `IPushAudienceRegistry.ImportDeviceAsync(…)`: imports that never
  reactivate, move or change a known device. **Custom stores must implement the two new store members.**
- `CampaignOptions.LinkBaseUrl` and the browser-only data key `url` (`CampaignDataKeys.Url`): the page a tap opens,
  already resolved, so a service worker needs no list of link keys. `link` still carries the key.
