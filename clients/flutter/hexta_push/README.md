# hexta_push

Push campaigns in Flutter apps, the phone side of `Hexta.PushCampaigns`:

- notification channels from configuration (for example "Orders" high, "Offers and tips" normal);
- campaign pushes drawn on Android with a big picture when the message has one (plain text if the picture can't be
  downloaded in time), with a separate picture for dark mode when the campaign has one;
- the picture on iPhone through a Notification Service Extension ([ios_extension/](ios_extension/README.md));
- a "delivered" report when a campaign push arrives (Android from the package, iPhone from the extension);
- tap → "opened" report and the link, including the tap that starts the app;
- the device token, platform, language (BCP 47, such as `ta-IN`) and time zone (IANA, such as `Asia/Kolkata`)
  handed to the app to register with its server, and handed again when the language or time zone changes;
- an "offers off" switch that reports the choice to the app's server.

Nothing in the package names a product. Decision record: [ADR 0013](../../../docs/adr/0013-flutter-client.md).

## Add it

```yaml
dependencies:
  hexta_push:
    git:
      url: https://github.com/hextasoft/Hexta.PushCampaigns.git
      ref: v0.10.2
      path: clients/flutter/hexta_push
```

It needs `firebase_messaging` set up in the app (`Firebase.initializeApp`, `google-services.json`,
`GoogleService-Info.plist`, the Push Notifications capability on iPhone). Versions: Flutter 3.44 or later,
`firebase_messaging` ^16.4.1, `flutter_local_notifications` ^22.2.0, iOS 13 or later.

`flutter_local_notifications` needs core library desugaring in the app's `android/app/build.gradle.kts`
(`isCoreLibraryDesugaringEnabled = true` in `compileOptions`, and
`coreLibraryDesugaring("com.android.tools:desugar_jdk_libs:2.1.4")` in `dependencies`).

The package has a small native part (Android Java, iOS Swift, no extra libraries): it tells the Dart side the
phone's IANA time zone, whether the phone is in dark mode (also in the background, where Flutter can't tell), and
the app's cache folder. Flutter links it in by itself; there is nothing to set up.

## Use it

```dart
// One function builds the configuration, so the background handler can use it too.
HextaPushConfig buildPushConfig() => HextaPushConfig(
  channels: const [
    HextaPushChannel(id: 'orders', name: 'Orders', importance: HextaPushImportance.high),
    HextaPushChannel(id: 'offers', name: 'Offers and tips', description: 'Offers, new features and tips'),
  ],
  defaultChannelId: 'offers',
  androidIcon: '@drawable/ic_stat_notify',   // white on transparent
  color: const Color(0xFF1565C0),
  // PUT /devices { token, platform, language, timeZone }. Throw if the call fails: it is tried again later.
  onToken: (registration) => api.putDevice(registration.toJson()),
  // POST /opened { campaignId, openToken }. Test sends carry no open token: skip those.
  onOpen: (campaignId, {openToken, link}) async {
    if (openToken != null) await api.postOpened(campaignId, openToken);
  },
  // POST /delivered { campaignId, openToken }, sent by the package itself (also from the background handler).
  deliveredUrl: Uri.parse('https://api.example.com/push/delivered'),
  // The link is a configured key ("plan") or an https address: the app maps keys to its routes.
  onLink: (link) => router.go(routeForLink(link)),
  // PUT /preferences { offers: false }
  onPreferenceChanged: (channelId, {required enabled}) =>
      api.putPreferences({channelId: enabled}),
  language: () => settings.appLanguage,      // optional; the phone's language (BCP 47) otherwise
  holdLinksUntilReady: true,                 // links wait for push.ready()
);

@pragma('vm:entry-point')
Future<void> onBackgroundPush(RemoteMessage message) async {
  if (await HextaPush.handleBackgroundMessage(message, buildPushConfig())) return;
  // the app's own background pushes
}

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  await Firebase.initializeApp();
  FirebaseMessaging.onBackgroundMessage(onBackgroundPush);
  final push = HextaPush(buildPushConfig());   // throws HextaPushConfigException listing every problem
  await push.init();
  runApp(MyApp(push: push));
  // once the router and sign-in are ready:
  push.ready();
}
```

`routeForLink` is your own function. It turns the keys from the server's `Links` into your app's routes:

```dart
String routeForLink(String link) => switch (link) {
      'plan' => '/business/plan',
      'themes' => '/settings/themes',
      _ => '/home', // a key this version of the app doesn't know, or an https address
    };
```

A campaign without a link only opens the app. A tap that starts the app works the same way: with `holdLinksUntilReady`, the
link waits for `push.ready()`.

Other calls:

| Call | What it does |
|---|---|
| `requestPermission()` | Asks to allow notifications (with `requestPermissionOnInit: false`, at a better moment) |
| `refreshRegistration()` | Calls `onToken` again, changed or not: after sign-in, or when the person changes the app language |
| `registerIfChanged()` | Calls `onToken` only if the language or time zone changed (the package already checks when the app comes back to the foreground and when the phone's language changes) |
| `lastRegistration` | The registration last handed to `onToken` without an error |
| `unregister()` | Deletes the token on sign-out (the app also calls `DELETE /devices`) |
| `setRegistrationEnabled(enabled: false)` | Pauses registration while nobody is signed in (the token is kept, `onToken` isn't called, so nothing fails on every return to the foreground); `enabled: true` after sign-in sends it at once. Start paused with `registrationEnabled: false` in the configuration |
| `handleNotificationPayload(payload)` | A tap the app's own notifications plugin received, given as its payload (see "Apps that already have push code") |
| `setChannelEnabled('offers', enabled: false)` | Calls `onPreferenceChanged` |
| `isChannelAllowedBySystem('offers')` | Android: false when the person blocked the channel or the app in system settings |
| `openNotificationSettings()` | Opens the system notification settings for the app |

### Registration: language and time zone

`onToken` gets a `HextaPushRegistration`; `registration.toJson()` is the `PUT /devices` body:

```json
{ "token": "…", "platform": "android", "language": "ta-IN", "timeZone": "Asia/Kolkata" }
```

- `language`: the app's own language setting (`HextaPushConfig.language`) when it returns one, otherwise the
  phone's language as a BCP 47 tag (`ta-IN`, `hi-IN`, `en-IN`). The server matches campaign text by the first part
  (`ta`).
- `timeZone`: the phone's IANA time zone, read natively (`ZoneId` on Android, `TimeZone.current` on iPhone). Left
  out when it can't be read; never an abbreviation like `IST`.
- Sent at start-up, when Firebase replaces the token, on `refreshRegistration()`, and again when the language or
  time zone differs from the last successful registration: checked when the phone's language changes and each time
  the app comes back to the foreground (a person who travels sends the new zone on the next open). If `onToken`
  throws, the next check sends it again.

We chose a few lines of native code over the `flutter_timezone` package (Apache 2.0, maintained): the package needed
native code for dark mode in the background anyway, and the time zone is one more line there.

### Light and dark pictures

A campaign can carry two pictures: `image` (made for a light screen) and `imageDark`. A phone in dark mode shows
`imageDark`, others `image`; each falls back to the other. Dark mode is read natively, so it is right in the
background handler too.

On Android the picture is downloaded (https only, status 200, a picture type — JPEG, PNG, WebP, GIF or BMP, not SVG
or a web page — within `imageTimeout`, at most `imageMaxBytes`, stopped as soon as it is bigger) into
`<cache folder>/hexta_push`, and Android reads it from there. Pictures older than a day, and all but the newest 20,
are removed each time a new one is saved. The title and text are always plain text, never read as HTML.

### "Delivered" reports

With `deliveredUrl` set, each Android campaign push that arrives is reported: `POST deliveredUrl` with
`{ "campaignId", "openToken" }` and no sign-in (the server checks the signed open token). In the foreground it is
not waited for; in the background handler it runs while the picture downloads and is waited for, as the isolate may
stop as soon as the handler returns. One attempt within `receiptTimeout` (5 seconds), no retries, and one open
token is sent once per isolate; the server also counts each token once. A push the person turned off with
`isChannelEnabled` is still reported: it did reach the phone.

On iPhone the Notification Service Extension reports it (Dart code doesn't run when a push arrives while the app is
closed); see [ios_extension/](ios_extension/README.md). Both are best effort: a phone that is offline or a process
stopped early sends nothing. A tap still reports "opened", and the server counts every opened message as delivered.

### "Offers off"

The server's opt-out is the real control: once the app saves `offers: false` (`PUT /preferences`), no campaign is
sent to the person. Android doesn't let an app switch its own channel off; the person can, in the system settings
(`openNotificationSettings`). As a second guard, give the configuration `isChannelEnabled` (read from storage, as it
also runs in the background handler): Android then skips drawing campaign pushes on a channel the person turned off.
iPhone draws pushes itself, so there only the server opt-out applies.

### Apps that already have push code

Set `appForwardsEvents: true`. The package then doesn't listen to Firebase or initialise the local notifications
plugin; the app forwards what it gets, and each call says whether it was a campaign push:

```dart
FirebaseMessaging.onMessage.listen((message) async {
  if (await push.handleForegroundMessage(message)) return;
  // the app's own
});
FirebaseMessaging.onMessageOpenedApp.listen((message) {
  if (push.handleOpenedMessage(message)) return;
  // the app's own
});
// getInitialMessage() → handleOpenedMessage; local notification taps and
// getNotificationAppLaunchDetails() → handleNotificationResponse, or just the
// payload: push.handleNotificationPayload(response.payload).
```

Pass the app's own `FlutterLocalNotificationsPlugin` (the instance it initialised with its own tap handler) as
`HextaPush(config, notifications: plugin)`: the package then creates its channels and draws campaign pushes through
it.

### The whole message on a tap

`onOpen` and `onLink` cover most apps. When the app needs more (another data key, the title for its own log), give
the configuration `onTap`: it gets the `HextaPushMessage` with every data key the server sent (`message.data`), at
once, even while links wait for `ready()`.

## Payload contract (what the server sends)

The data keys agreed in the HTTP API (`docs/http-api.md`). All values are strings.

| Key | Required | Meaning |
|---|---|---|
| `campaignId` | yes | The campaign. A push with it is a campaign push; pushes without it are left to the app |
| `title` | yes on Android | Title (on iPhone the alert's title is used when the data has none) |
| `body` | yes on Android | Text (likewise) |
| `image` | no | https address of the picture for a light screen (http and other schemes are ignored) |
| `imageDark` | no | https address of the picture for a phone in dark mode. Either picture is used when the other is missing |
| `link` | no | A configured link key (`plan`) or an https address. Passed to `onLink` as sent; `javascript:`, `data:`, `file:`, `intent:`, plain `http:` and `//host` are dropped |
| `channel` | no | Android channel id (`offers` for campaigns). Unknown or missing: the default channel |
| `openToken` | no | Signed token sent with `POST /delivered` (by the package and the extension) and passed to `onOpen`, for `POST /opened`. Without it neither is reported |

Per platform:

- **Android: data-only** (no `notification` block), priority high, so the package draws it on the right channel with
  the picture in the foreground, background and when the app is closed. If a `notification` block is present
  Android draws it itself in the background (no big picture, Firebase's default channel) and the package doesn't
  draw it again.
- **iPhone: an alert** (`aps.alert` title and body) plus the same data keys, with `"mutable-content": 1` on every
  campaign push, with or without a picture, so the extension can attach the picture and report "delivered", and the
  phone's default sound (`"sound": "default"`, from server 0.10.2; before, campaign pushes on iPhone were silent).

An FCM HTTP v1 example for each:

```jsonc
// Android
{ "message": { "token": "…",
  "data": { "campaignId": "c_1042", "title": "Happy Pongal!", "body": "Gold at 30% off till 20 Jan",
            "image": "https://cdn.example.com/campaigns/pongal.jpg", "link": "plan", "channel": "offers",
            "openToken": "…" },
  "android": { "priority": "high", "collapse_key": "c_1042" } } }

// iPhone
{ "message": { "token": "…",
  "data": { "campaignId": "c_1042", "image": "https://cdn.example.com/campaigns/pongal.jpg", "link": "plan",
            "channel": "offers", "openToken": "…" },
  "apns": { "headers": { "apns-push-type": "alert", "apns-priority": "10", "apns-collapse-id": "c_1042" },
            "payload": { "aps": { "alert": { "title": "Happy Pongal!", "body": "Gold at 30% off till 20 Jan" },
                                  "mutable-content": 1, "sound": "default" } } } } }
```

The same campaign always uses the same notification id on Android, so a repeat replaces the earlier one.

## Development

```bash
flutter pub get
flutter analyze
flutter test
```

Tests cover payload parsing, configuration validation, tap routing (opened, links, held links, one tap counted
once), the Android notification details (plain text, picture from a file), light and dark picture choice, the
picture download guard (status, type, size, time) and cache clean-up, the "delivered" call (body, once per token,
no retry, time limit), the registration body and when it is sent again, and reading the native device information.
The native code, drawing, Firebase and the iPhone extension are checked by hand on a phone; the Android part is
compiled by building any app that uses the package (`flutter build apk --debug`).

Changes are listed in [CHANGELOG.md](CHANGELOG.md).
