# Changelog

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
