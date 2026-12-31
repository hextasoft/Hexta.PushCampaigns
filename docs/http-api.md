# HTTP API (Hexta.PushCampaigns.AspNetCore)

Status: **built in phase 7, 1 Dec 2026** ([ADR 0014](adr/0014-phase-7-storage-endpoints-and-campaign-rules.md)). The
Angular pages (`@hexta/push-campaigns`), the React pages (`@hexta/push-campaigns-react`), both through
`@hexta/push-campaigns-core`, and the Flutter package (`hexta_push`) use it. Engine types are in
[api-design.md](api-design.md); behaviour in [campaigns-design.md](campaigns-design.md).

## Mounting

```csharp
builder.Services.AddPushCampaigns(...)
    .AddCampaigns(builder.Configuration.GetSection("PushCampaigns:Campaigns"))
    .AddAudienceSource<MyAudience>()
    .AddEntityFrameworkStore<MyDbContext>()
    .AddCampaignEndpoints<MyCallerResolver>()       // who is calling
    .AddCampaignDispatcherService()                 // optional: sends due campaigns in the background
    .AddImageStore<MyImageStore>();                 // optional: picture upload (or AddS3ImageStore, AddAzureBlobImageStore)

app.MapPushCampaigns("/api/push");                                   // sender chosen per request
app.MapPushCampaigns("/api/admin/push", PushSenderKind.Platform);    // or one mapping per kind of sender
app.MapPushCampaigns("/api/shop/push", PushSenderKind.Tenant);
```

Authorization: the editor's routes need a signed-in caller whom `IPushCallerResolver.GetSenderAsync` names as a sender
and who meets that sender's policy (`Senders:Platform:Policy`, `Senders:Tenant:Policy`). **Choosing the sender:** a
mapping with a fixed kind passes it to the resolver; otherwise the caller may send `X-Push-Sender: platform|tenant`
(or `?sender=`), else the resolver decides. A person who is both a platform admin and a tenant owner uses one mapping
per kind (recommended) or the header. Device, preference and action routes use `Endpoints:DevicePolicy` (any
signed-in user when empty) and `IPushCallerResolver.GetAudienceMemberAsync`. `/opened` and `/delivered` need only
the signed token from the push. `Endpoints:ReceiptsPerMinute` limits the reports of one token per minute (HTTP 429
beyond), so many phones behind one address (a shop's Wi-Fi, a mobile network) are all counted; refused reports (no
token, a forged or overlong token, a body that can't be read) count against the caller's address, which gets 429 after
that many in a minute. Behind a proxy, call `app.UseForwardedHeaders()` so the address is the caller's.

A sender policy the application never added (`AddAuthorization(x => x.AddPolicy(...))`) gives 403 with "Sending …
campaigns is not set up on this server yet", and log event 230 names the policy; it used to be a 500.

Bodies are JSON (camelCase, at most 256 KB); times are ISO 8601 UTC; enums are lower case. Errors are RFC 9457 problem
details: 400 with `errors.campaign` listing every problem, 403, 404 (also for another sender's campaign), 409 (state
conflicts, confirmation needed), 413, 429, 501 (picture upload not set up), 502 (the picture storage refuses) and 503 (the
picture storage can't be reached; try again later).

Pages are `{ items, total, page, pageSize }` (`page` from 1).

## Editor setup

`GET /config`:

```json
{
  "sender": "platform",
  "timeZone": "Asia/Kolkata",
  "quietHours": { "from": "21:00", "to": "09:00" },
  "weeklyCap": 2,
  "weeklyCapPerTenant": null,
  "defaultLanguage": "en",
  "languages": [ { "code": "en", "name": "English", "direction": "ltr" }, { "code": "ar", "name": "العربية", "direction": "rtl" } ],
  "text": { "titleMax": 65, "bodyMax": 240 },
  "image": { "maxBytes": 1048576, "maxUploadBytes": 10485760, "aspectRatio": "2:1", "recommendedWidth": 1024,
             "recommendedHeight": 512, "types": [ "image/jpeg", "image/png", "image/webp" ], "upload": true, "processed": true },
  "devices": [ "android", "ios", "browser" ],
  "dimensions": [ { "key": "state", "label": "States", "type": "multiSelect" } ],
  "links": [ { "key": "plan", "label": "Plan & billing", "path": "/business/plan" } ],
  "personalisation": [ { "token": "FirstName", "fallback": "there", "fallbacks": { "ta": "நண்பரே" } } ],
  "confirmAudienceAbove": 1000,
  "festivals": true
}
```

Text limits count characters as people see them (text elements), the same way the pages count. Quiet hours apply on
each recipient's own clock; `timeZone` is the default and the one results by day use.

`GET /dimensions/{key}/options` → `[ { "value": "33", "label": "Tamil Nadu" } ]` (configured list, built-in set, the
product's `GetOptionsAsync`, the configured languages, or the sender's devices). 404 for a dimension the sender can't use.

`GET /festivals?year=2027` → `[ { "key": "pongal", "name": "Pongal", "date": "2027-01-15", "states": [ "33" ], "dateConfirmed": false } ]`.
The built-in calendar is India's; products elsewhere supply their own `IFestivalCalendar` or turn it off.

## Campaigns

| Method | Route | Body / result |
|---|---|---|
| GET | `/campaigns?status=&page=&pageSize=` | page of `{ id, name, status, scheduledAtUtc, sentAtUtc, audienceCount, sent, delivered, opened }` (`pageSize` 1–100, default 20) |
| GET | `/campaigns/{id}` | the campaign |
| POST | `/campaigns` | `{ name, content, audience, festival }` → 201 with the draft |
| PUT | `/campaigns/{id}` | the same; drafts and scheduled campaigns (a scheduled one keeps its time); 409 once sending |
| POST | `/campaigns/{id}/schedule` | `{ "sendAtUtc": "…" \| null, "confirm": true? }` (null = now). More than `confirmAudienceAbove` people → 409 with `confirmationNeeded`, `people`, `devices` until sent again with `"confirm": true` |
| POST | `/campaigns/{id}/cancel` | drafts and scheduled → cancelled; a sending one stops after its current chunk |
| POST | `/campaigns/{id}/duplicate` | 201 with a new draft "… (copy)": text, pictures (both modes), links, audience, festival |
| DELETE | `/campaigns/{id}` | 204; drafts and cancelled campaigns that sent nothing |
| POST | `/campaigns/{id}/test` | no body: the caller's own devices; `{ "recipientIds": [ … ] }`: up to 20 people of the sender's audience → `{ devices, sent, failed, error }`. Never counted. Test sends fill `{FirstName}` and other words with their fallback (the product's facts about a person come only when a campaign is planned) |
| POST | `/audience/count` | `{ conditions, devices }` → `{ people, devices, skippedOptedOut, skippedCap }` (the same planning that sends) |
| GET | `/campaigns/{id}/results` | the delivery report (below) |
| GET | `/campaigns/{id}/results?details=true&status=&page=&pageSize=` | page of people (below); `pageSize` 1–500, default 50 |
| GET | `/campaigns/{id}/results.csv?status=` | the same people as CSV: `Name,Reference,Status,Reason,Device,Language,At` |

Campaign:

```json
{
  "id": "…", "name": "Pongal 2027 – Gold offer", "status": "scheduled",
  "content": [
    { "language": "en", "title": "Happy Pongal, {FirstName}!", "body": "Gold at 30% off till 20 Jan",
      "imageUrl": "https://cdn…/a.jpg", "imageKey": "campaigns/2026/12/9f….jpg",
      "imageUrlDark": null, "imageKeyDark": null, "link": "plan" },
    { "language": "ta", "title": "பொங்கல் நல்வாழ்த்துகள் {FirstName}!", "body": "…", "imageUrl": null, "imageKey": null, "link": "plan" }
  ],
  "audience": {
    "devices": [ "android", "ios" ],
    "conditions": [
      { "key": "state", "op": "in", "values": [ "33" ] },
      { "key": "plan", "op": "eq", "values": [ "gold" ] },
      { "key": "lastActive", "op": "withinDays", "days": 30 }
    ]
  },
  "scheduledAtUtc": "2027-01-14T03:30:00Z",
  "notBeforeUtc": null,
  "sentAtUtc": null,
  "createdAtUtc": "…", "createdBy": "admin-1", "scheduledBy": "admin-1",
  "festival": "pongal",
  "targeted": null
}
```

- `link` is a configured link key or an https address.
- Pictures: send `imageKey` / `imageKeyDark` from `POST /images` (preferred: the address is made when it goes out, so
  signed addresses stay fresh), or `imageUrl` / `imageUrlDark` as any https address (Cloudflare, MinIO, Azure Blob, S3, a CDN; used as it is, no picture store needed). Responses fill `imageUrl` from the
  key. Dark falls back to light and back; a language without a picture uses the default language's.
- `{FirstName}` and other configured words are filled per person by the server; unknown `{Words}` are refused.
- Operators: multiSelect `in` / `notIn`; choice `eq` with one value; daysAgo `withinDays` / `olderThanDays` with
  `days`; language and device dimensions `in`.
- `notBeforeUtc`: when some people wait (quiet hours, or another try after a passing failure), the time the campaign continues.
- `targeted`: people matched when it went out (for "n of N").

## Delivery report

`GET /campaigns/{id}/results`:

```json
{
  "status": "scheduled",
  "progress": { "done": 14, "total": 15 },
  "state": "waiting",
  "nextAtUtc": "2026-12-01T14:00:00Z",
  "archived": false,
  "totals": { "targeted": 15, "sent": 10, "delivered": 6, "opened": 3, "failed": 1, "skipped": 3, "actions": 1,
              "deliveredRate": 60.0, "openedRate": 30.0, "actionsByName": { "plan-paid": 1 } },
  "skippedByReason": [ { "reason": "noDevice", "count": 2 }, { "reason": "optedOut", "count": 1 } ],
  "failedByReason": [ { "reason": "tokenNotRegistered", "count": 1 } ],
  "byLanguage": [ { "language": "en", "sent": 7, "delivered": 4, "opened": 2, "failed": 1, "deliveredRate": 57.1, "openedRate": 28.6 } ],
  "byDevice": [ { "device": "android", "sent": 7, "delivered": 5, "opened": 2, "failed": 1, "deliveredRate": 71.4, "openedRate": 28.6 } ],
  "byDay": [ { "date": "2026-12-01", "sent": 10, "delivered": 6, "opened": 3, "failed": 1, "deliveredRate": 60.0, "openedRate": 30.0 } ],
  "byHour": [ { "hourUtc": "2026-12-01T13:00:00Z", "sent": 10, "delivered": 6, "opened": 3, "failed": 1, "deliveredRate": 60.0, "openedRate": 30.0 } ]
}
```

- Funnel: targeted → skipped → sent (accepted by Firebase, Apple or the browser push service) → delivered (the
  device reported it; opening counts as delivered) → opened. Failed is apart. Rates are per cent of sent, null when
  nothing was sent.
- `progress` is set while scheduled or sending once the audience was planned, null otherwise. `state`: `draft`,
  `queued`, `sending`, `waiting` (some people are in their quiet hours, or are tried again after a passing failure;
  `nextAtUtc` says when it continues), `done`, `cancelled`. People tried again are in no count until they have a result.
- Skip reasons: `optedOut`, `notOptedIn`, `noDevice`, `noLanguage` (none of their devices is in a language the
  campaign's Language condition allows), `weeklyCap`, `tenantCap`. Quiet hours hold people rather than skip them, and
  text falls back to the default language, so `quietHours` and `noLanguageText` never appear.
- Failure reasons are the provider's error categories: `tokenNotRegistered`, `invalidToken`, `rateLimited`,
  `providerUnavailable`, `providerRejected`, `authenticationFailed`, `timeout`, `unknown`, ….
- Delivered is best effort: iPhones report through the notification service extension (every campaign push has
  `mutable-content`, but iOS may not run it), browsers through the service worker; force-stopped apps report nothing.
- After `Retention:ResultsDays` (default 90) only the totals stay (`archived: true`); breakdowns and people are gone.

People (`?details=true`, and the CSV):

```json
{ "items": [ { "name": "Example Shop", "reference": "p01", "status": "delivered", "reason": null,
               "device": "android", "devices": [ "android" ], "language": "ta", "atUtc": "2026-12-01T13:10:14Z" } ],
  "total": 14, "page": 1, "pageSize": 50 }
```

`status` is the furthest each person got: `opened`, `delivered`, `sent`, `failed` or `skipped`; the filter
`?status=delivered` includes those who opened, `?status=sent` everyone sent. `reason` is the skip reason or failure
category. `name` comes from the product's `GetDisplayNamesAsync`; `reference` is the recipient id. Never tokens. CSV
cells starting with `=`, `+`, `-` or `@` are prefixed with `'` so spreadsheets don't run them.

## Pictures

`POST /images` (multipart/form-data, the file in the field `file`, optional field `theme` = `light` | `dark`) → 201:

```json
{ "key": "campaigns/2026/12/9f0c….jpg", "url": "https://cdn…/campaigns/2026/12/9f0c….jpg", "width": 1024, "height": 512,
  "bytes": 84213, "contentType": "image/jpeg", "theme": "light", "warnings": [] }
```

The type is read from the file's signature (JPEG, PNG, WebP), never the name; width and height from its header.
iPhones don't show WebP in notifications, so without a processor a WebP upload is refused (400) for a sender whose
campaigns reach iPhones (`Senders:<kind>:Devices`, the platform by default), and `image.types` in `/config` leaves
`image/webp` out for that sender.
Without a processor: at most `image.maxBytes`, 300–2,048 pixels wide, at most 2,048 high, and a shape other than
2:1 is a warning (an error with `Image:EnforceAspectRatio`). With the SkiaSharp processor: up to
`image.maxUploadBytes`, turned upright, filled and cropped to 1024 × 512, saved as JPEG within `image.maxBytes`. 501
when no picture store is registered. Unused pictures are not deleted (a later phase).

## Devices and preferences (called by the apps)

| Method | Route | Body |
|---|---|---|
| PUT | `/devices` | `{ "token": "…", "platform": "android\|ios\|browser", "language": "ta-IN", "timeZone": "Asia/Kolkata", "subscription": { "endpoint", "p256dh", "auth" } }` → 204. A fresh registration from the device itself: a known token becomes active again (even one the push service said is gone). Browsers send `subscription` instead of `token` (or the browser's own `JSON.stringify(subscription)` as `token`); either way it is stored in one canonical form (see below), so a browser is one device. `language` is a BCP 47 tag, `timeZone` an IANA id (unknown ones are ignored). **A field left out keeps what is stored; a field sent as `null` or `""` clears it** |
| DELETE | `/devices` | `{ "token" }` or `{ "subscription" }` → 204; only the caller's own device; any spelling of the same browser subscription matches |
| GET | `/preferences` | `{ "offers": true, "language": null, "timeZone": null }` |
| PUT | `/preferences` | only the fields sent change: `{ "offers": false }`, `{ "language": "hi" }`, `{ "timeZone": "Asia/Dubai" }`, `null` clears |
| POST | `/opened` | `{ "campaignId"?, "openToken" }` → 204, or 400 when the token is invalid, expired or for another campaign. No sign-in |
| POST | `/delivered` | the same; counted once per person; no sign-in |
| POST | `/actions` | `{ "campaignId", "action": "plan-paid" }` → 204 (signed-in recipient; most products report actions from their own code with `IPushCampaignEvents`) |

Canonical browser token (`PushDeviceTokens` in the core package, also what `WebPushSubscription.ToToken()` gives):
compact JSON `{"endpoint":"…","keys":{"p256dh":"…","auth":"…"}}` with the endpoint as an absolute https address in
normalised form (lower-case host, no default port) and the keys trimmed; `expirationTime` and other members are
dropped. Device lists read by the engine return one device per subscription even if an older version stored two
spellings.

## Push payload (what the engine sends; the apps read it)

Data keys (FCM data message / Web Push JSON): `campaignId`, `title`, `body`, `image` (light; absent without a picture),
`imageDark` (only when the dark picture is a different one; else apps show `image`), `link`, `channel` (`offers` by default), `openToken`; `test` = `"1"` on test sends (no `openToken`).
Browser pushes also carry `url`: the page a tap opens, already resolved (an https link as it is; a link key as
`LinkBaseUrl` + its path, or the path alone such as `/business/plan` when `LinkBaseUrl` is not set, for the service
worker to resolve against its own origin), so a service worker needs no list of link keys. `link` keeps the key.

- Android: data only (the app builds the notification), high priority, collapse key = campaign id.
- iPhone: an alert with title and body, the same data, the default sound (`"sound": "default"`), `mutable-content: 1` on every push, `content-available` off.
- Browser: title, body and picture, and the same data for the service worker.

Each person gets their own notification (the open token names them), in their language: their choice, then what the
product knows, then the device's (`ta-IN` → `ta`), then the default language.
