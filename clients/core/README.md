# @hexta/push-campaigns-core

The framework-free half of the push campaign pages: the HTTP shapes and a `fetch` client for the endpoints of
`Hexta.PushCampaigns.AspNetCore` ([HTTP contract](../../docs/http-api.md)), the editor and report logic, picture
planning and cropping on a canvas, the English labels, and a small browser Web Push subscribe helper.

The Angular pages ([`@hexta/push-campaigns`](../angular/projects/push-campaigns/README.md)) and the React pages
([`@hexta/push-campaigns-react`](../react/README.md)) are both built on it, so both follow the server the same way.
A product with another framework (Vue, Svelte, plain TypeScript) can build its own pages on it.

> **0.9.x.** On npm; the API may still change before 1.0.

- TypeScript, ES2022, ESM only, with type declarations. No runtime dependencies.
- Runs in browsers. The logic and the client also run in Node 18+ (anything with `fetch`, `FormData` and `Intl`);
  the picture and Web Push helpers need a browser (canvas, service workers).

## Install

```bash
npm install @hexta/push-campaigns-core
```

To build it from source instead:

```bash
cd clients                        # npm workspace: core and react
npm ci
npm run build -w core             # → core/dist/index.js and index.d.ts
# in the product:
npm install ../path/to/clients/core
```

## The client

```ts
import { PushCampaignsClient, confirmationNeeded, problemMessages } from '@hexta/push-campaigns-core';

const push = new PushCampaignsClient({
  apiBaseUrl: '/api/push',                              // where the product mapped MapPushCampaigns(...)
  headers: () => ({ Authorization: `Bearer ${auth.token()}` }), // or a fixed object; asked per request
  credentials: 'same-origin',                           // 'include' for cookies on another origin
  // sender: 'tenant', senderHeader: true,              // X-Push-Sender, only when one mapping serves both kinds
});

const config = await push.getConfig({ signal });         // every call takes an AbortSignal
const page = await push.listCampaigns({ status: 'sent', page: 1, pageSize: 20 });

try {
  await push.scheduleCampaign(id, { sendAtUtc: null });
} catch (error) {
  const needed = confirmationNeeded(error);              // 409 { confirmationNeeded, people, devices }
  if (needed && (await ask(`Send to about ${needed.people} people?`))) {
    await push.scheduleCampaign(id, { sendAtUtc: null, confirm: true });
  } else {
    show(problemMessages(error));                        // the server's own words (RFC 9457 problem details)
  }
}
```

| Area | Methods |
|---|---|
| Editor setup | `getConfig`, `getDimensionOptions(key)`, `getFestivals(year)` |
| Campaigns | `listCampaigns({ status, page, pageSize })`, `getCampaign`, `createCampaign`, `updateCampaign`, `scheduleCampaign`, `cancelCampaign`, `duplicateCampaign`, `deleteCampaign`, `testSend`, `countAudience`, `uploadImage(file, theme)` |
| Report | `getResults`, `getRecipients(id, { status, page, pageSize })`, `downloadResultsCsv(id, status?)` (a `Blob`) |
| Apps and browsers | `registerDevice`, `unregisterDevice`, `getPreferences`, `updatePreferences`, `reportOpened`, `reportDelivered` |

Failures reject with `PushApiError` (`status`, `body`, `problem`); status 0 means no answer (network). An aborted call
rejects with the browser's `AbortError` (`isAbortError(error)`). `PushApiRoutes` builds the same addresses without
calling anything (the Angular library uses it with its own `HttpClient`).

## Logic

| Module | What it does |
|---|---|
| Settings | `PushSettings(options)`: labels with the product's overrides, `text(key, values)`, numbers and dates in the locale and the configured time zone, sizes, the request headers. `PushCampaignsOptions` is the option set both UI libraries take. |
| Labels | `DEFAULT_PUSH_CAMPAIGN_LABELS` (every text, English) and `formatLabel('{count} sent', { count })`. |
| Names | `PushNames(config, labels)`: language names and directions, device, status and dimension names. |
| Text | `languageDirection` (configured `Rtl`/`Ltr`, else ar, fa, he, ur), `countCharacters` (what people see, `Intl.Segmenter`), `applyTokens` (`{FirstName}` → the preview's sample). |
| Time zone | `zonedToUtcIso`, `utcToZoned`, `isInQuietHours` (windows across midnight), `displayClockTime`. No date library. |
| Editor model | `emptyDraft`, `draftFromCampaign`, `addLanguage` / `removeLanguage`, `toCampaignRequest`, `toScheduleRequest`, `validateDraft`, `quietHoursDelay`, `draftFingerprint` (unsaved changes). |
| Audience | `operatorsFor`, `availableDimensions`, `newCondition`, `isConditionComplete`, `audienceRequest` (only finished conditions are counted). |
| Festivals | `upcomingFestivals`, `festivalYears`, `applyFestival` (names, dates and targets the campaign). |
| Pictures | `checkImageFile`, `readImageSize`, `notificationImageRules`, `planImage` (`asIs` / `scale` / `crop`), `renderToTarget` and `cropToTarget` (canvas, JPEG, quality stepped 0.92 → 0.5 until it fits `maxBytes`), and the cropper frame (`initialCrop`, `moveCrop`, `resizeCrop`, `cropStep`). |
| Report | `funnel`, `percentOf`, `funnelStepRate`, `isReportLive`, reason and status labels, `REPORT_REFRESH_MS`. |

## Web Push (browsers without Firebase)

```ts
import { subscribeToWebPush, unsubscribeFromWebPush, webPushSupported } from '@hexta/push-campaigns-core';

button.onclick = async () => {                           // browsers only ask after a click
  const result = await subscribeToWebPush({
    client: push,                                        // its headers carry the person's sign-in
    vapidPublicKey,                                      // PushCampaigns:WebPush:PublicKey (not secret)
    serviceWorkerUrl: '/sw.js',                          // the product's service worker
  });
  // { status: 'subscribed' } | { status: 'denied', permission } | { status: 'unsupported' }
};
```

It asks for permission, registers the service worker, subscribes with the VAPID key (or reuses the subscription) and
sends `PUT /devices` with `platform: 'browser'`, the browser's language and its time zone (both can be given).
`unsubscribeFromWebPush` sends `DELETE /devices` and unsubscribes. The service worker (show the notification, report
`/delivered` and `/opened` with the push's `openToken`, open the page) is the product's. Start from the campaigns sample
host's `wwwroot/sw.js` and open `data.url`, the page the server worked out for the campaign's link:

```js
self.addEventListener('notificationclick', (event) => {
  event.notification.close();
  const data = event.notification.data || {};
  event.waitUntil(Promise.all([report('opened', data), self.clients.openWindow(data.url || '/')]));
});
```

## Build and test

```bash
cd clients && npm ci          # once, for the workspace
cd core
npm test                      # Vitest (jsdom)
npm run build                 # tsup → dist (ESM + .d.ts)
```

## Licence

MIT. Copyright (c) 2026 HextaSoft Digital Solutions.
