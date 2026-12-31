# Changelog

The package is versioned with the rest of Hexta.PushCampaigns: use the git tag of the release (for example `v0.10.2`).

## 0.10.2

No changes to the Flutter package; it moves to 0.10.2 with the .NET and npm packages. With server 0.10.2, campaign
pushes on iPhone play the default sound, and the README notes that iOS can't show WebP pictures in notifications.

## 0.10.1

No changes to the Flutter package; it moves to 0.10.1 with the .NET and npm packages.

## 0.10.0

No changes to the Flutter package; it moves to 0.10.0 with the .NET and npm packages.

## 0.9.3

No changes to the Flutter package; it moves to 0.9.3 with the .NET and npm packages.

## 0.9.2

No changes to the Flutter package; it moves to 0.9.2 with the .NET and npm packages.

## 0.9.1

- **The app's own notifications plugin.** `HextaPush(config, notifications: plugin)` is now documented for apps, not
  only tests: with `appForwardsEvents` the package creates channels and draws campaign pushes through the instance the
  app initialised.
- **`handleNotificationPayload(String? payload)`.** Forwards a tap from the app's own plugin by its payload, without
  building a `NotificationResponse`.
- **`onTap`.** A new configuration callback that gets the whole `HextaPushMessage` (every data key in `data`) on a
  tap, at once, even while links wait for `ready()`.
- **Pause registration while signed out.** `registrationEnabled` in the configuration (default true) and
  `setRegistrationEnabled(enabled: …)` / `isRegistrationEnabled`. While paused the token is kept but `onToken` isn't
  called, so a signed-out app no longer fails and logs "onToken failed" on every return to the foreground; resuming
  sends the registration at once. `HextaPushRegistrar` takes `enabled` and has `isEnabled` and `setEnabled`.
- **Server side:** a registration without `timeZone` now keeps the stored one (the package already leaves it out when
  the phone doesn't know it).

## 0.2.0

- **Light and dark pictures.** A new optional data key, `imageDark`. Phones in dark mode show it; others show
  `image`; each falls back to the other. Android reads dark mode natively, so it is right in the background handler
  too. The iPhone extension template picks the same way.
- **Safer picture download.** Status 200 and a picture type are now required (a web page or SVG served at the
  picture's address is refused; a generic type needs a picture extension in the address). The size limit and the
  overall time limit still apply. On Android the picture is saved under `<cache folder>/hexta_push` and drawn from
  there; old pictures (over a day, or beyond the newest 20) are removed on each save.
- **"Delivered" reports.** New `HextaPushConfig.deliveredUrl` and `receiptTimeout`. Each Android campaign push that
  arrives is reported with `POST { campaignId, openToken }`: from the foreground without waiting, from the
  background handler while the picture downloads. One attempt, short time limit, no retries, one token once. The
  iPhone extension template reports it too (`HextaPushDeliveredURL` in its Info.plist).
- **Registration with language and time zone.** Breaking: `onToken` now receives a `HextaPushRegistration`
  (`token`, `platform`, `language` as a BCP 47 tag such as `ta-IN`, `timeZone` as an IANA id such as
  `Asia/Kolkata`); `toJson()` is the `PUT /devices` body. It is sent again when the language or time zone changes
  (checked when the phone's language changes and when the app returns to the foreground), and after a failed send.
  New `registerIfChanged()` and `lastRegistration`.
- **Native part.** The package is now a Flutter plugin with a small Android (Java) and iOS (Swift) part for the time
  zone, dark mode and cache folder. iOS 13 or later.
- `fetchNotificationImage` and `HextaPushImageFetcher` moved to `picture.dart` (still exported from
  `hexta_push.dart`).

## 0.1.0

- First version: channels, Android drawing with a big picture, iPhone extension template, taps with "opened" and
  links, token registration, "offers off".
