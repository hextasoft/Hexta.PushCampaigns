# hexta_push

Push campaigns in Flutter apps, the phone side of `Hexta.PushCampaigns`:

- notification channels from configuration (for example "Orders" high, "Offers and tips" normal);
- campaign pushes drawn on Android with a big picture when the message has one (plain text if the picture can't be
  downloaded in time);
- the picture on iPhone through a Notification Service Extension ([ios_extension/](ios_extension/README.md));
- tap → "opened" report and the link, including the tap that starts the app;
- the device token, platform and language handed to the app to register with its server;
- an "offers off" switch that reports the choice to the app's server.

Nothing in the package names a product. Decision record: [ADR 0013](../../../docs/adr/0013-flutter-client.md).

## Add it

```yaml
dependencies:
  hexta_push:
    git:
      url: <repository url>
      ref: <tag or commit>
      path: clients/flutter/hexta_push
```

It needs `firebase_messaging` set up in the app (`Firebase.initializeApp`, `google-services.json`,
`GoogleService-Info.plist`, the Push Notifications capability on iPhone). Versions: Flutter 3.44 or later,
`firebase_messaging` ^16.4.1, `flutter_local_notifications` ^22.2.0.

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
  // PUT /devices { token, platform, language }
  onToken: (token, platform, language) =>
      api.putDevice(token: token, platform: platform.wireName, language: language),
  // POST /opened { campaignId, openToken }
  onOpen: (campaignId, {openToken, link}) => api.postOpened(campaignId, openToken),
  // The link is a configured key ("plan") or an https address: the app maps keys to its routes.
  onLink: (link) => router.go(routeForLink(link)),
  // PUT /preferences { offers: false }
  onPreferenceChanged: (channelId, {required enabled}) =>
      api.putPreferences({channelId: enabled}),
  language: () => settings.appLanguage,      // optional; the device language otherwise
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

Other calls:

| Call | What it does |
|---|---|
| `requestPermission()` | Asks to allow notifications (with `requestPermissionOnInit: false`, at a better moment) |
| `refreshRegistration()` | Calls `onToken` again: after sign-in, or when the person changes the app language |
| `unregister()` | Deletes the token on sign-out (the app also calls `DELETE /devices`) |
| `setChannelEnabled('offers', enabled: false)` | Calls `onPreferenceChanged` |
| `isChannelAllowedBySystem('offers')` | Android: false when the person blocked the channel or the app in system settings |
| `openNotificationSettings()` | Opens the system notification settings for the app |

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
// getNotificationAppLaunchDetails() → handleNotificationResponse.
```

## Payload contract (what the server sends)

The data keys agreed in the HTTP API (`docs/http-api.md`). All values are strings.

| Key | Required | Meaning |
|---|---|---|
| `campaignId` | yes | The campaign. A push with it is a campaign push; pushes without it are left to the app |
| `title` | yes on Android | Title (on iPhone the alert's title is used when the data has none) |
| `body` | yes on Android | Text (likewise) |
| `image` | no | https address of the picture (http and other schemes are ignored) |
| `link` | no | A configured link key (`plan`) or an https address. Passed to `onLink` as sent; `javascript:`, `data:`, `file:`, `intent:`, plain `http:` and `//host` are dropped |
| `channel` | no | Android channel id (`offers` for campaigns). Unknown or missing: the default channel |
| `openToken` | no | Signed token passed to `onOpen`, for `POST /opened` |

Per platform:

- **Android: data-only** (no `notification` block), priority high, so the package draws it on the right channel with
  the picture in the foreground, background and when the app is closed. If a `notification` block is present
  Android draws it itself in the background (no big picture, Firebase's default channel) and the package doesn't
  draw it again.
- **iPhone: an alert** (`aps.alert` title and body) plus the same data keys, with `"mutable-content": 1` when there
  is an image so the extension can attach it.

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
once), the Android notification details and the picture download limits. Drawing and Firebase are checked by hand
on a phone.
