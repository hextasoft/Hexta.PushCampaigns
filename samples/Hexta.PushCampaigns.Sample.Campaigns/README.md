# Campaigns sample host

A runnable host for the campaign packages, for trying the Angular pages and the apps end to end:

- the endpoints package at `/api/push` (the platform's editor) and `/api/shop/push` (the editor of the shop `shop-1`);
- the Entity Framework Core store on SQLite (`sample.db` in this folder, created on first run);
- a push provider that only **logs** what it would send (no keys needed), or Firebase when you give a key file;
- pictures kept in `push-images/` and served at `https://localhost:7180/push-images/`, processed to 1024 × 512 JPEG
  by the SkiaSharp processor;
- 21 seeded people: the platform's users `admin` and `p01`–`p14` (English, Tamil, Hindi, Arabic; India, Dubai,
  Riyadh, Singapore, London and New York time zones) and shop-1's customers `c01`–`c06`, with fake devices;
- a background dispatcher every 10 seconds, and CORS for `http://localhost:4200`.

## Run

```bash
dotnet dev-certs https --trust          # once, so browsers load pictures from https://localhost:7180
cd samples/Hexta.PushCampaigns.Sample.Campaigns
dotnet run
```

The API listens on **http://localhost:5180** (and https://localhost:7180). Point the Angular demo at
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

Pictures served from `localhost` can't be downloaded by a real phone; use an https address reachable from the phone
(set `Sample:ImageBaseUrl` and serve `push-images/` there) or a picture by address instead of an upload. Browser
pushes need the Web Push provider, which is not wired into this sample yet.

## Things to try

- `GET /api/push/config` — what the editor needs; Arabic has `"direction": "rtl"`.
- Write a campaign with `{FirstName}` in the title; Tamil readers without a name get "நண்பரே".
- Schedule it: more than 10 people needs `"confirm": true` (`ConfirmAudienceAbove`).
- After 10 seconds `GET /api/push/campaigns/{id}/results` shows the delivery report; people inside 21:00–09:00 on
  their own clock wait, and the report says `"state": "waiting"` with `nextAtUtc`.
- `GET /api/push/campaigns/{id}/results.csv` downloads the people.
