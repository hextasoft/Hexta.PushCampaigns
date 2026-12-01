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
  the callbacks. The package has no HTTP client for the product's server and no knowledge of its endpoints.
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
