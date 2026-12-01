# 0013. The Flutter client package `hexta_push`

Date: 1 Dec 2026. Status: proposed (phase 8a).

Number 0012 is left for the browser push (WebPush) decision being written on another branch.

## Context

ADR 0011 puts a Flutter package in the family: phone apps need the same campaign features on every product —
channels ("Offers and tips"), a big picture, tap → link, an "opened" report, and the picture on iPhone through a
Notification Service Extension. HextaBook's app already has push code (`app_platform/lib/src/notifications/`); it is
written for HextaBook (its channel, its new-order card, its analytics) and cannot be shared as it is.

## Decision

**Location and delivery.** `clients/flutter/hexta_push` in this repository. Apps add it as a git dependency with
`path: clients/flutter/hexta_push` and a pinned `ref`. It is not published to pub.dev for now (`publish_to: none`).

**Dependencies** (the versions HextaBook's app already resolves, so one app never needs two of them):

| Package | Constraint | Why |
|---|---|---|
| `firebase_messaging` | `^16.4.1` | tokens, foreground / opened / initial messages, iOS foreground presentation |
| `flutter_local_notifications` | `^22.2.0` | Android channels and drawing the notification (big picture), tap responses |
| `very_good_analysis` (dev) | `^10.3.0` | lints, as in HextaBook |

Dart `^3.12.0`, Flutter `>=3.44.0`. No other runtime dependency: the picture is downloaded with `dart:io`, the tap
payload is JSON from `dart:convert`. `firebase_core` comes in through `firebase_messaging`; the app initialises
Firebase itself.

**In the package**

- `HextaPushConfig`: channels (id, name, description, importance), the default channel, Android icon and colour,
  picture download limits, callbacks (`onToken`, `onOpen`, `onLink`, `onPreferenceChanged`), an optional language
  override (device language otherwise), and an optional `isChannelEnabled` check. Validated when `HextaPush` is built;
  every problem is listed in one exception.
- The payload contract of the HTTP API (docs/http-api.md: `campaignId`, `title`, `body`, `image`, `link`,
  `channel`, `openToken`) and its parser `HextaPushMessage.fromData`. A message with a `campaignId` is a campaign
  push; the app's own pushes (without one) are left alone. `link` is passed to the app as sent (a configured link
  key such as `plan`, or an https address); only dangerous schemes are refused.
- Android: channels created at start-up; data messages drawn by the package, with `BigPictureStyle` when `image` is
  an https address that downloads within the time and size limits, plain big text otherwise. Foreground, background
  (`HextaPush.handleBackgroundMessage`, called from the app's own top-level background handler) and cold start.
- Taps: `onOpen(campaignId, openToken:, link:)` for the "opened" report (`POST /opened`) and `onLink(link)` for navigation, de-duplicated so a
  cold start reported both by Firebase and by the local notification plugin counts once. Links can be held until
  the app's router is ready (`holdLinksUntilReady` + `ready()`).
- iOS: foreground presentation options; a Notification Service Extension template in Swift (`ios_extension/`) with
  the Xcode steps. It is copied into the app, not linked: an extension is its own target and cannot come from a
  Dart package.
- "Offers off": `setChannelEnabled` reports the choice through `onPreferenceChanged` (the server opt-out is the real
  control, ADR 0011 / campaigns-design §5), `isChannelEnabled` lets the package skip drawing on Android, and
  `openNotificationSettings` opens the system screen. Android does not let an app switch its own channel off.
- An "app forwards events" mode for apps that already have push code (HextaBook): the package then does not listen
  to Firebase or initialise the notification plugin, and the app passes it messages and tap responses
  (`handleForegroundMessage`, `handleOpenedMessage`, `handleNotificationResponse`), each answering whether it was a
  campaign push.

**Not in the package**

- Firebase set-up (`Firebase.initializeApp`, `google-services.json`, `GoogleService-Info.plist`).
- Talking to the server: the app registers the token and reports opens through its own authenticated API client, in
  the callbacks. The package has no HTTP client for the product's server and no knowledge of its endpoints — with
  one exception added below: the unauthenticated "delivered" report, to an address the app configures.
- Storing preferences, routing (the app's router gets the link), analytics, crash reporting.
- Product pushes (orders, alerts): they keep their own handling in the app.
- Web: browsers use `@hexta/push-campaigns`; on web `init()` does nothing.

## Consequences

- Android campaign messages must be **data-only** (no `notification` block) so the package draws them on the right
  channel with the picture; iPhone messages must carry an alert with `mutable-content: 1`. The core model makes a
  notification either data-only or not for every platform, so the engine sends one notification per platform
  (it knows each device's platform). Recorded as an open point for phase 9.
- Each app adds the extension target once (README steps); its provisioning profile needs the new bundle id.
- An Android data message is not delivered to an app the user force-stopped. That is the same for notification
  messages and is accepted.

## Addendum (1 Dec 2026, phase 8b): dark-mode pictures, "delivered", language and time zone

We took the push code of one of our earlier apps as the starting point (its iPhone extension and its Android big-picture
drawing) and fixed what it lacked: no HTTP status or type check, no size or time limit, pictures kept in the
documents folder for ever, and campaign text read as HTML.

**Dark-mode picture.** A new optional data key `imageDark` next to `image`. Dark mode → `imageDark`, else `image`;
each falls back to the other. The engine sends it when the campaign has a dark picture (open point for the server
branch: content gets an optional `imageDarkUrl`).

**Native part.** The package becomes a Flutter plugin with a few lines of Android (Java) and iOS (Swift) code on one
method channel, `deviceInfo` → `{ timeZone, isDarkMode, cacheDir }`. Native because Flutter can't tell dark mode in
the Android background isolate (it has no view there, so it always says light), and because Dart has no IANA time
zone (`DateTime.timeZoneName` gives `IST`). Java, not Kotlin, so the plugin doesn't depend on the app's Kotlin
set-up. We looked at `flutter_timezone` (Apache 2.0, maintained, already in HextaBook's app): it would have done the
time zone, but with native code needed anyway the time zone is one more line, and one dependency fewer. No other new
dependency: the cache folder comes from the same call, so no `path_provider`.

**Pictures on Android** are saved to `<cache folder>/hexta_push` (written under a temporary name, then renamed) and
drawn from the file; the bytes no longer cross to the native side twice (picture and icon). Each save removes
pictures over a day old and all but the newest 20. The download needs status 200 and a picture type (JPEG, PNG,
WebP, GIF, BMP; a generic type only with a picture extension in the address). Title and text are never read as
HTML.

**"Delivered" report.** `POST /delivered` with `{ "campaignId", "openToken" }`, no sign-in (the open token is
signed, as for `/opened`). The package sends it itself, to `HextaPushConfig.deliveredUrl` (https), because the
background isolate has none of the app's state or API client, and the iPhone extension has no Dart at all.
Android: from the foreground handler (not waited for) and from `handleBackgroundMessage` (started before the picture
download and waited for, as the isolate may end when the handler returns). iPhone: from the Notification Service
Extension, address in its Info.plist (`HextaPushDeliveredURL`); the notification waits for it, at most 4 seconds.
One attempt, a short time limit, no retries; one token once per isolate. Best effort on both: a lost report only
lowers the delivered count. Server side (open points for the server branch): the endpoint, idempotent per token;
"opened" implies "delivered" (`/opened` stays as it is); iPhone campaign pushes always carry `mutable-content: 1`,
not only with a picture, or the extension never runs.

**Registration.** Breaking for `onToken`: it now gets a `HextaPushRegistration` whose `toJson()` is the
`PUT /devices` body `{ token, platform, language, timeZone }`. `language` is the app's setting when it has one,
otherwise the phone's language as a BCP 47 tag (`ta-IN`); `timeZone` is IANA (`Asia/Kolkata`), left out when
unknown. Sent again when either differs from the last successful registration, checked when the phone's language
changes and when the app returns to the foreground; a failed `onToken` (it throws) is retried at the next check.
Server side (open point): `PUT /devices` accepts `timeZone` and BCP 47 language tags (matching campaign text by the
primary language).
