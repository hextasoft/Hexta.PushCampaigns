# Campaigns sample host

A runnable host for the campaign packages, for trying the Angular pages and the apps end to end:

- the endpoints package at `/api/push` (the platform's editor) and `/api/shop/push` (the editor of the shop `shop-1`);
- the Entity Framework Core store on SQLite (`sample.db` in this folder, created on first run);
- a push provider that only **logs** what it would send (no keys needed), or Firebase when you give a key file;
- Web Push for browsers, with a page at http://localhost:5180/ that subscribes this browser (see below);
- pictures kept in `push-images/` and served at `https://localhost:7180/push-images/`, processed to 1024 × 512 JPEG
  by the SkiaSharp processor;
- 21 seeded people: the platform's users `admin` and `p01`–`p14` (English, Tamil, Hindi, Arabic; India, Dubai,
  Riyadh, Singapore, London and New York time zones) and shop-1's customers `c01`–`c06`, with fake devices;
- a background dispatcher every 10 seconds, and CORS for `http://localhost:4200` (the Angular demo) and
  `http://localhost:4300` (the React demo).

## Run

```bash
dotnet dev-certs https --trust          # once, so browsers load pictures from https://localhost:7180
cd samples/Hexta.PushCampaigns.Sample.Campaigns
dotnet run
```

The API listens on **http://localhost:5180** (and https://localhost:7180). Point the Angular or React demo at
`http://localhost:5180/api/push` (platform) or `http://localhost:5180/api/shop/push` (shop). Delete `sample.db` to
start again.

## Sign-in (development only)

There is no password: every request is the person `admin` (platform admin and owner of shop-1). To act as a seeded
person, for example to register a real phone as `p01`, send the header `X-Dev-User: p01` (or `?devUser=p01`). The host
refuses to start outside the Development environment.

## Sending for real

By default nothing is delivered: the logging provider accepts every token (tokens starting `fake-gone-` act like an
uninstalled app, so reports show a failure). To send through Firebase, set the environment variable
`HEXTA_PUSH_FIREBASE_CREDENTIALS` to the path of a service-account key file kept outside the repository; the Firebase
provider reads it. Then register a real device as one of the seeded people:

```bash
curl -X PUT http://localhost:5180/api/push/devices -H "X-Dev-User: p01" -H "Content-Type: application/json" \
  -d '{"token":"<FCM registration token>","platform":"android","language":"ta-IN","timeZone":"Asia/Kolkata"}'
```

Pictures served from `localhost` can't be downloaded by a real phone on its own. With the phone on USB,
`adb reverse tcp:5180 tcp:5180` and `adb reverse tcp:7180 tcp:7180` make `localhost` on the phone reach this host;
a test app then has to accept the development certificate for `localhost` (the phone doesn't trust it). Otherwise
use an https address reachable from the phone (set `Sample:ImageBaseUrl` and serve `push-images/` there) or a
picture by address instead of an upload.

## Browsers (Web Push)

The host also sends to browsers with the Web Push provider, next to the logging or Firebase provider
(`PushCampaigns:DefaultProvider` is set to whichever of those runs; ADR 0015).

1. Open http://localhost:5180/ in Chrome, Edge or Firefox, choose a seeded person (`admin` to get the editor's
   "Send a test to me"), and press **Turn on notifications**. The page registers its service worker (`sw.js`),
   subscribes with the host's VAPID public key and sends the subscription with `PUT /api/push/devices`.
2. Send a campaign or a test from the editor. The service worker shows the notification with its picture, reports
   `POST /api/push/delivered` when it arrives and `POST /api/push/opened` when it is clicked (test sends carry no
   open token and report nothing).

VAPID keys: set `PushCampaigns:WebPush:PublicKey` and `PrivateKey` with user secrets or environment variables
(`PushCampaigns__WebPush__PublicKey`, `PushCampaigns__WebPush__PrivateKey`). Without them a key pair is made on the
first run and kept in `appsettings.WebPush.local.json` here, which git ignores. Never commit the private key; a new
key pair means every browser subscribes again.

Campaigns send browsers through `Campaigns:Providers:Browser`. In this sample that is a small shim,
`SampleBrowsers`, which hands real subscriptions to the Web Push provider and counts the seeded people's fake
browser subscriptions as sent, so the reports stay readable. A real application maps `"Browser": "WebPush"`.

## Things to try

- `GET /api/push/config` — what the editor needs; Arabic has `"direction": "rtl"`.
- Write a campaign with `{FirstName}` in the title; Tamil readers without a name get "நண்பரே".
- Schedule it: more than 10 people needs `"confirm": true` (`ConfirmAudienceAbove`).
- After 10 seconds `GET /api/push/campaigns/{id}/results` shows the delivery report; people inside 21:00–09:00 on
  their own clock wait, and the report says `"state": "waiting"` with `nextAtUtc`.
- `GET /api/push/campaigns/{id}/results.csv` downloads the people.
