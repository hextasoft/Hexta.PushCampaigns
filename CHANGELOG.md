# Changelog

Changes to the .NET packages (`Hexta.PushCampaigns.*`). The Flutter package has its own
[CHANGELOG](clients/flutter/hexta_push/CHANGELOG.md); the npm packages list theirs in their READMEs.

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
