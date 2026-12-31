# iPhone pictures and "delivered": the Notification Service Extension

iOS shows a push's picture only if the app has a Notification Service Extension that downloads it and attaches it.
On iPhone the extension is also the only app code that runs when a push arrives while the app is closed, so it is
what reports "delivered". An extension is its own Xcode target, so it can't come from a Dart package. Copy this
template into each app once.

Files here:

- `NotificationService.swift`: the extension. For each campaign push it
  - picks the picture for the phone's mode: `imageDark` in dark mode, `image` in light mode; each falls back to the
    other, then to Firebase's `fcm_options.image`;
  - downloads it (https only, status 200, a JPEG, PNG or GIF, at most 1 MB, 15 seconds) and attaches it. On any
    failure the notification is shown without the picture. Picture folders older than a day are removed on the next
    push;
  - reports "delivered": `POST` to the address in `HextaPushDeliveredURL` with `{ "campaignId", "openToken" }`
    (one attempt, 4 seconds, no retries, no sign-in: the open token is signed).
- `Info.plist`: for reference. Xcode makes one when it creates the target; it should match this one, plus the
  `HextaPushDeliveredURL` key with the product's address.

No app group, no pods and no Firebase SDK are needed: the extension uses only Apple frameworks.

## Add the target (Xcode, once per app)

1. Open `ios/Runner.xcworkspace` (the workspace, not the project).
2. **File → New → Target… → iOS → Notification Service Extension → Next.**
3. Product Name: `NotificationService`. Team: the app's team. Language: **Swift**. Embed in Application: **Runner**.
   Finish. When Xcode asks to activate the new scheme, choose **Cancel** (keep building Runner).
4. Replace the generated `NotificationService/NotificationService.swift` with the one in this folder. Check the
   generated `Info.plist` has the `NSExtension` keys shown in this folder's `Info.plist`.
   Then add the "delivered" address to the extension's `Info.plist`: key `HextaPushDeliveredURL`, type String, value the
   product's https address (the same one the app gives `HextaPushConfig.deliveredUrl`). For flavours, set it from
   a build setting (`$(HEXTA_PUSH_DELIVERED_URL)`, defined per configuration). Without the key nothing is reported;
   the picture still works.
5. Select the **NotificationService** target → **General**:
   - **Minimum Deployments**: the same iOS version as Runner (for example 15.0).
   - **Bundle Identifier**: the app's id plus `.NotificationService`, for example
     `com.example.shop.NotificationService`. It must start with the app's bundle id.
6. **Build Settings** of the NotificationService target, for apps with flavours (one bundle id per
   configuration, as with `Debug-dev`, `Release-prod`…): set `PRODUCT_BUNDLE_IDENTIFIER` per configuration to that
   configuration's app id plus `.NotificationService`. Add the same configurations to the extension target if Xcode
   didn't (it copies the project's list when the target is created).
7. **Signing & Capabilities** of the NotificationService target: the same team. With automatic signing Xcode makes
   the profile; with manual signing or fastlane match, create an App ID and provisioning profiles for the
   extension's bundle id (development and App Store) and add them to the match repository. No capabilities are
   needed (no Push Notifications, no App Groups) on the extension.
8. **Runner target → Build Phases**: drag **Embed Foundation Extensions** (or **Embed App Extensions**) above
   **Thin Binary** and the Flutter **Run Script** phases. Otherwise the build fails with "Cycle inside Runner".
9. Build and run on a real iPhone (`flutter run`), then send a test campaign with a picture.

## What the push must carry

The extension runs only when `aps` has `"mutable-content": 1` and the push has an alert. For "delivered" to be
counted on iPhone, the server must send `mutable-content: 1` with every campaign push, not only those with a
picture (see the package README, "Payload contract"). An example APNs payload as the phone receives it:

```json
{
  "aps": {
    "alert": { "title": "Happy Pongal!", "body": "Gold at 30% off till 20 Jan" },
    "mutable-content": 1,
    "sound": "default"
  },
  "campaignId": "c_1042",
  "image": "https://cdn.example.com/campaigns/pongal.jpg",
  "imageDark": "https://cdn.example.com/campaigns/pongal-dark.jpg",
  "link": "plan",
  "channel": "offers",
  "openToken": "…"
}
```

## Limits

- Pictures: JPEG, PNG or GIF, at most 1 MB (`maxBytes` in the Swift file; keep it in step with the server's
  `Image.MaxBytes` and the app's `HextaPushConfig.imageMaxBytes`). iOS can't attach WebP to a notification, so the
  server refuses WebP uploads for campaigns that reach iPhones unless the SkiaSharp processor turns them into JPEG. A
  WebP picture given as a web address is shown without the picture on iPhone.
- iOS stops the extension after about 30 seconds; the notification is then shown without the picture.
- The notification waits for the picture and the "delivered" report (at most 4 seconds) before it shows. On a very
  slow connection a campaign push without a picture can appear up to 4 seconds later; that is the price of the
  report getting out before iOS stops the extension.
- "Delivered" is best effort on iPhone: it is not sent when the push has no `mutable-content`, when the app has no
  extension, when iOS stops the extension first (low memory, Low Power Mode) or when the phone is offline. A tap
  still reports "opened", and the server counts every opened message as delivered, so the delivered count is never
  below the opened count.
- Dark mode is read from `UITraitCollection.current`. When iOS doesn't say (it can be "unspecified" in an
  extension), the light picture is used.
- The "Offers and tips" switch has no system channel on iPhone: the server opt-out is what stops campaigns.
