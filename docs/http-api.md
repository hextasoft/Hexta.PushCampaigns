# HTTP API (Hexta.PushCampaigns.AspNetCore)

Status: **contract, 1 Dec 2026** — written before phase 7 so the endpoints package and the Angular pages
(`@hexta/push-campaigns`) can be built side by side. Engine types are in [api-design.md](api-design.md); behaviour in
[campaigns-design.md](campaigns-design.md).

## Mounting

```csharp
app.MapPushCampaigns("/api/push");          // prefix from the product; every route below is under it
```

Authorization uses policy names from configuration (`Senders:Platform:Policy`, `Senders:Tenant:Policy`); device and
preference routes use `Endpoints:DevicePolicy` (any signed-in user by default). The product's own authentication
decides who the caller is; the package asks the product for the caller's recipient id and tenant through
`IPushCallerResolver`. All bodies are JSON (camelCase); times are ISO 8601 UTC; errors are RFC 9457 problem details
with `errors` per field for validation.

## Editor setup

`GET /config` → what the editor needs from configuration:

```json
{
  "sender": "platform",
  "timeZone": "Asia/Kolkata",
  "quietHours": { "from": "21:00", "to": "09:00" },
  "weeklyCap": 2,
  "defaultLanguage": "en",
  "languages": [ { "code": "en", "name": "English" }, { "code": "hi", "name": "हिन्दी" } ],
  "text": { "titleMax": 65, "bodyMax": 240 },
  "image": { "maxBytes": 1048576, "aspectRatio": "2:1" },
  "devices": [ "android", "ios", "browser" ],
  "dimensions": [ { "key": "state", "label": "States", "type": "multiSelect" } ],
  "links": [ { "key": "plan", "label": "Plan & billing", "path": "/business/plan" } ]
}
```

`GET /dimensions/{key}/options` → `[ { "value": "33", "label": "Tamil Nadu" } ]` (built-in sets, configured lists, or the
product's `OptionsAsync`).

## Campaigns

| Method | Route | Body / result |
|---|---|---|
| GET | `/campaigns?status=&page=&pageSize=` | page of `{ id, name, status, scheduledAtUtc, sentAtUtc, audienceCount, sent, opened }` |
| GET | `/campaigns/{id}` | full campaign (below) |
| POST | `/campaigns` | create (draft) → 201 with the campaign |
| PUT | `/campaigns/{id}` | update a draft or scheduled campaign; 409 once sending |
| POST | `/campaigns/{id}/schedule` | `{ "sendAtUtc": "…" \| null }` (null = now, respecting quiet hours) |
| POST | `/campaigns/{id}/cancel` | scheduled → cancelled; a sending one stops after the current chunk |
| POST | `/campaigns/{id}/duplicate` | copy as a new draft |
| DELETE | `/campaigns/{id}` | drafts and cancelled only |
| POST | `/campaigns/{id}/test` | send to the caller's own devices; not counted → `{ devices, sent, failed }` |
| POST | `/audience/count` | `{ conditions, devices }` → `{ people, devices, skippedOptedOut, skippedCap }` (the same query that sends) |
| GET | `/campaigns/{id}/results` | totals + by language, device and day; `?details=true&page=` for per-recipient rows (failed and skipped reasons) |

Campaign:

```json
{
  "id": "…", "name": "Pongal 2027 – Gold offer", "status": "draft",
  "content": [
    { "language": "en", "title": "Happy Pongal!", "body": "Gold at 30% off till 20 Jan", "imageUrl": "https://…", "link": "plan" },
    { "language": "ta", "title": "பொங்கல் நல்வாழ்த்துகள்!", "body": "…", "imageUrl": null, "link": "plan" }
  ],
  "audience": {
    "devices": [ "android", "ios" ],
    "conditions": [
      { "key": "state", "op": "in", "values": [ "33" ] },
      { "key": "plan", "op": "in", "values": [ "free", "silver" ] },
      { "key": "lastActive", "op": "withinDays", "days": 30 }
    ]
  },
  "scheduledAtUtc": "2027-01-14T03:30:00Z",
  "festival": "pongal"
}
```

`link` is a configured link key or an https address. Operators by dimension type: multiSelect `in` / `notIn`; choice
`eq`; daysAgo `withinDays` / `olderThanDays`; language `in`; device is the `devices` list.

Images: `POST /images` (multipart, one file) → `{ "url": "…" }`, checked against `Image` limits; storage through the
product's `IPushImageStore`.

## Festivals

`GET /festivals?year=2027` → `[ { "key": "pongal", "name": "Pongal", "date": "2027-01-14", "states": [ "33" ], "dateConfirmed": true } ]`
— used by the editor to suggest a campaign and preselect states.

## Devices and preferences (called by the apps)

| Method | Route | Body |
|---|---|---|
| PUT | `/devices` | `{ "token": "…", "platform": "android\|ios\|browser", "language": "ta", "subscription": { "endpoint", "p256dh", "auth" } }` (browser: subscription instead of token) |
| DELETE | `/devices` | `{ "token" }` on sign-out |
| GET | `/preferences` | `{ "offers": true, "language": null }` |
| PUT | `/preferences` | `{ "offers": false }` / `{ "language": "hi" }` |
| POST | `/opened` | `{ "campaignId", "deviceToken"? }` — no auth needed beyond a signed per-message token in the payload, so a cold-start tap can report before sign-in finishes |
| POST | `/actions` | `{ "campaignId", "action": "plan-paid" }` — the product reports "did the action" from its own code (server-side API, not an HTTP call, in most products) |

## Push payload (what the engine sends; the apps read it)

Data keys (FCM data message / Web Push JSON): `campaignId`, `title`, `body`, `image` (optional), `link`, `channel`
(`offers`), `openToken` (signed, for `/opened`). iOS: `mutable-content: 1` when an image is present.
