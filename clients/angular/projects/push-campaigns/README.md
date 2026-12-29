# @hexta/push-campaigns

Angular pages for push campaigns: the campaign list, a full-page editor (message per language, light and dark
pictures with a cropper, link, audience builder with a live count, schedule with quiet hours, festival ideas, phone
preview, test send) and a delivery report. They talk to the endpoints of `Hexta.PushCampaigns.AspNetCore`
([HTTP contract](../../../../docs/http-api.md)) and know nothing about the product they run in: the product configures
them and maps its own colours onto them.

> **0.9.x.** On npm; the API may still change before 1.0.

- Angular 22 (standalone components, `OnPush`, signals, `httpResource`).
- Peer dependencies: `@angular/core`, `@angular/common`, `@angular/router` 22.2 or later, and `rxjs` 7.8. The picture
  cropper is built in (no cropper package to install).
- Dependency: [`@hexta/push-campaigns-core`](../../../core/README.md), the framework-free half shared with the React
  pages (HTTP shapes, editor and report logic, picture planning, labels). The helpers and shapes below are re-exported
  from it, so imports from `@hexta/push-campaigns` keep working.
- No global styles, no icon set.

## Install

```bash
npm install @hexta/push-campaigns           # brings @hexta/push-campaigns-core with it
```

To build it from source instead:

```bash
cd clients && npm ci && npm run build -w core   # the shared core first (npm workspace)
cd angular
npm ci
npx ng build push-campaigns          # → dist/push-campaigns
# in the product:
npm install ../path/to/clients/core ../path/to/clients/angular/dist/push-campaigns
```

## Configure

```ts
// app.config.ts
import { provideHttpClient } from '@angular/common/http';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { providePushCampaigns } from '@hexta/push-campaigns';

export const appConfig: ApplicationConfig = {
  providers: [
    provideRouter(routes, withComponentInputBinding()),
    provideHttpClient(withInterceptors([authInterceptor])),   // the product's own sign-in
    providePushCampaigns({
      apiBaseUrl: '/api/push',            // where the product mapped MapPushCampaigns(...)
      sender: 'platform',                 // or 'tenant' (wording only; the server decides access)
    }),
  ],
};
```

| Option | Default | What it does |
|---|---|---|
| `apiBaseUrl` | (required) | Prefix of every route, e.g. `/api/push`. A trailing slash is fine. With one mapping per kind of sender (`/api/admin/push`, `/api/shop/push`) this prefix picks the sender. |
| `sender` | (required) | `'platform'` (the product's own users) or `'tenant'` (a business's customers). Changes wording, and the header below. |
| `senderHeader` | `false` | Sends `X-Push-Sender: platform` or `tenant` with every request. Needed only when one mapping serves both kinds and the person is both a platform admin and a shop owner. |
| `headers` | none | Extra headers for every request (for example the sample host's development sign-in `X-Dev-User`). The product's own sign-in interceptor still applies. |
| `linkResolver` | the link's `path` | `(link) => string`: what "Opens …" shows for a configured link, e.g. a full address. |
| `labels` | English | Any UI text, by key (see `DEFAULT_PUSH_CAMPAIGN_LABELS`). `{placeholders}` are filled in. |
| `dateFormat` | `d MMM y, h:mm a` style | `Intl.DateTimeFormatOptions`, or `(utcIso, timeZone) => string`. Times are always shown in the time zone from `GET /config`. |
| `locale` | browser | Locale for numbers and dates (`'en-IN'` gives 12,34,567). |
| `tokens` | `[{ token: 'FirstName', sample: 'Priya' }]` | Personalisation tokens the server fills in; the preview shows the sample. `[]` hides the hint. |
| `largeAudience` | the server's `confirmAudienceAbove`, else 1,000 | Above this many people the send confirmation is a warning ("Send to about 12,480 people?"). |
| `festivalStatesDimension` | `'state'` | The dimension whose values are the festival calendar's state codes; `null` = never preselect. |
| `festivalDaysAhead` | 60 | How far ahead festival ideas reach. |
| `confirm` | built-in `<dialog>` | `(request) => Promise<boolean>` to use the product's own confirmation dialog. |
| `audienceCountDebounceMs` | 400 | Wait after a change before counting the audience again. |

Text can be changed one key at a time:

```ts
providePushCampaigns({
  apiBaseUrl: '/api/push',
  sender: 'tenant',
  labels: { listTitle: 'Offers to customers', appName: 'Example Shop', testSend: 'Send a test to my phone' },
});
```

## Routes

```ts
export const routes: Routes = [
  {
    path: 'admin/campaigns',
    canActivate: [adminGuard],                       // the product's own guard
    loadChildren: () => import('@hexta/push-campaigns').then((m) => m.pushCampaignsRoutes),
  },
];
```

| Path | Page |
|---|---|
| `''` | `CampaignListPage`: status tabs, pagination, sent and opened at a glance, edit / report / duplicate / use again / cancel / delete (each asks first) |
| `new` | `CampaignEditorPage`: a new campaign |
| `:id` | `CampaignEditorPage`: a draft or scheduled campaign (read-only once sending, sent or cancelled) |
| `:id/results` | `CampaignResultsPage`: the delivery report |

The editor routes have `canDeactivate: [pushCampaignsUnsavedChangesGuard]` ("Leave this page?" when there are unsaved
changes), and the editor also warns on closing the tab. A product mounting the pages on its own routes adds the guard
itself; the editor implements `HasUnsavedChanges`. Products with their own "unsaved changes" interceptor should not
count `POST …/audience/count`, `…/test` or `…/images` as saves.

### Providing on a route

`providePushCampaigns()` can go in the application's providers (above) or only in the providers of the route that
shows the pages, so the options and the code load with the lazy route. Two routes can each have their own options,
for example a platform editor and a shop editor:

```ts
export const routes: Routes = [
  {
    path: 'admin/push',
    providers: [providePushCampaigns({ apiBaseUrl: '/api/admin/push', sender: 'platform' })],
    loadChildren: () => import('@hexta/push-campaigns').then((m) => m.pushCampaignsRoutes),
  },
  {
    path: 'shop/push',
    providers: [providePushCampaigns({ apiBaseUrl: '/api/shop/push', sender: 'tenant' })],
    loadChildren: () => import('@hexta/push-campaigns').then((m) => m.pushCampaignsRoutes),
  },
];
```

The services (`PushCampaignsSettings`, `PushCampaignsApi`, `PushConfigStore`, `PushConfirmService`) are provided by
`providePushCampaigns()` in the same injector as the options, so each route gets its own. `provideHttpClient()` stays
in the application's providers. Injected anywhere `providePushCampaigns()` is not above (for example in a root
service of the product), they throw "Push campaigns are not configured…" instead of using another route's options.

When the options need the product's own services (its confirmation dialog, a base address from its configuration),
pass a function: it runs in the injection context when the pages first need the options.

```ts
providers: [
  providePushCampaigns(() => {
    const dialog = inject(ConfirmService);
    return { apiBaseUrl: '/api/admin/push', sender: 'platform', confirm: (request) => dialog.ask(request) };
  }),
]
```

Also exported: `PushPreviewComponent`, `AudienceBuilderComponent`, `ImagePickerComponent`, `PushCropperComponent`, `PushCampaignsApi`,
`PushConfigStore`, `PushConfirmService`, helpers (`languageDirection`, `countCharacters`, `applyTokens`,
`notificationImageRules`, `planImage`, `funnel`) and the HTTP shapes.

## The editor

- **Message, in any language.** The default language from `GET /config` is always there and can't be removed. *Add
  language* lists the other configured languages by their own names (English, தமிழ், العربية, 中文…); each added language
  gets a tab and a *Remove* button. Inputs carry `lang` and `dir`: right to left when the language's `direction` is
  `Rtl`, or, when the configuration doesn't say, for ar, fa, he and ur. Counters count the characters people see
  (`Intl.Segmenter`, falling back to code points), against the configured limits. Nothing about any one country's
  languages is built in.
- **Pictures** (per language, based on our earlier picker): a light picture and an optional dark one (phones in dark
  mode fall back to the light one). JPEG, PNG or WebP within `image.maxBytes`. A picture of exactly 1024 × 512 (for
  2:1) is uploaded as it is; a larger picture of the right shape is scaled on a canvas; anything else opens the
  built-in cropper (`PushCropperComponent`, `<hpc-cropper>`, the same cropper and core logic as the React pages): a
  frame locked to the shape, dragged with the mouse or a finger, or moved with the arrow keys (Shift moves ten times
  further), made bigger or smaller with + and − or the *Frame size* slider, and kept inside the picture. The frame's
  part of the picture is drawn at exactly 1024 × 512, scaled up or down. Scaled and cropped pictures are JPEG, with
  the quality stepped down (0.92 → 0.5) until they fit the size limit. Uploads go to `POST /images` with the theme; the campaign keeps the
  picture store's key (`imageKey`, `imageKeyDark`) and the preview shows the returned address. The server's warnings
  (for example a shape other than 2:1) are shown with the upload notice; a refusal is shown as the server words it.
  A picture already online can be given by its https web address instead (any storage or CDN); without a picture store
  (`image.upload` false) that is the only choice.
  A language without its own picture uses the default language's, and the preview says so.
- **Link**: a configured link, a full `https://` address, or nothing (the app's home screen); one link for all languages.
- **Who gets it**: devices from `config.devices`, then one condition per dimension: multiSelect *is any of* / *is none
  of*, choice *is*, daysAgo *within the last N days* / *more than N days ago*, language *is any of*. Options come from
  `GET /dimensions/{key}/options` (languages from the configuration). "About N people, M devices (X opted out, Y at
  the weekly limit)" comes from `POST /audience/count`; unfinished conditions are not counted.
- **When**: send now, or a date and time in the configured time zone (sent as UTC), with the quiet hours and weekly cap
  explained and a warning when the time (or now) falls in quiet hours.
- **Festival ideas**: `GET /festivals` for this year (and next, near the year end); *Use* names the campaign, sets the
  date and preselects the festival's states.
- **Preview**: Android, iPhone and browser, in light or dark mode (showing the matching picture), in the language's
  direction, with `{FirstName}` shown as the sample name and a hint listing the tokens.
- **Before sending**: the audience estimate is on screen, *Send a test to me* sends to the editor's own devices (not
  counted), and *Send* / *Schedule* always asks first, stating the number of people (as a warning above
  `largeAudience`). When the server counts more than its `confirmAudienceAbove` it answers 409 with
  `{ confirmationNeeded, people, devices }`; the page asks again with the server's numbers and, on yes, sends
  `"confirm": true`.
- **Who and when**: "Created by …" and "Scheduled by …"; a scheduled campaign held for people in their quiet hours
  says until when (`notBeforeUtc`).

## The delivery report

- **Funnel**: Targeted → Sent → Delivered → Opened, with counts and % of sent; "did the action" when the server reports
  it. Under Delivered: iPhone delivery is best-effort (only counted when the phone reports it).
- **Skipped** and **Failed**, each with its reasons and counts (skipped: opted out, never opted in, no device, no device
  in the chosen languages, weekly cap, shop's weekly cap; failed: the provider's error categories in plain words, and
  unknown categories as the server names them). Quiet hours hold people rather than skip them, and
  people whose push failed for a passing reason are tried again before they count as failed: while a campaign waits, the report says when sending continues (`state: "waiting"`, `nextAtUtc`).
- **Rates**: delivered % and opened % (of sent) per language and device, from the server's rates; "Reached n of N".
- **Archived** reports (older than the server's keep period) say that only the totals are left.
- **Breakdowns** by language, by device, and over time by day or hour (hours in the configured time zone): tables with
  bars drawn in the theme colours, so they read the same to screen readers and work in dark mode.
- **People**: paged, filtered by status (sent, delivered, opened, failed, skipped), showing name or reference only,
  never device tokens; *Download CSV* fetches `GET /campaigns/{id}/results.csv` through HttpClient (so the product's
  sign-in applies).
- **While sending**: "Sending n of N" with a progress bar, refreshed every 5 seconds until the campaign is done.

The list shows Sent and Opened (with %) for every sent campaign and links to its report; *Use again* on sent and
cancelled campaigns makes a new draft with the same text and pictures (`POST …/duplicate`).

## Theming

Everything is drawn with these CSS custom properties, each with a light default. Set them on `:root` or on any element
around the pages, mapped from the product's own tokens (and again for its dark theme):

| Variable | Default | Used for |
|---|---|---|
| `--hexta-push-font-family` | `inherit` | All text |
| `--hexta-push-text` | `#1f2937` | Text |
| `--hexta-push-text-muted` | `#6b7280` | Hints, table headings |
| `--hexta-push-surface` | `#ffffff` | Cards, inputs, dialogs |
| `--hexta-push-surface-muted` | `#f3f4f6` | Tabs track, notes, empty bars |
| `--hexta-push-border` | `#e5e7eb` | Borders |
| `--hexta-push-primary` | `#4f46e5` | Main button, links, selected states, bars |
| `--hexta-push-primary-soft` | `#eef2ff` | Audience count, scheduled badge |
| `--hexta-push-on-primary` | `#ffffff` | Text on the main button |
| `--hexta-push-danger` / `-danger-soft` | `#dc2626` / `#fef2f2` | Errors, delete, cancelled |
| `--hexta-push-success` / `-success-soft` | `#15803d` / `#f0fdf4` | Saved, sent, opened bars |
| `--hexta-push-warning` / `-warning-soft` | `#b45309` / `#fffbeb` | Quiet hours, sending, read-only |
| `--hexta-push-radius` / `-radius-small` | `12px` / `8px` | Cards / inputs and buttons |
| `--hexta-push-focus-ring` | `0 0 0 3px rgba(79,70,229,.35)` | Keyboard focus |
| `--hexta-push-shadow` | soft shadow | Cards |
| `--hexta-push-overlay` | `rgba(15,23,42,.5)` | Behind the confirmation dialog |

```css
:root {
  --hexta-push-font-family: var(--app-font);
  --hexta-push-text: var(--app-text);
  --hexta-push-surface: var(--app-surface);
  --hexta-push-border: var(--app-border);
  --hexta-push-primary: var(--app-primary);
  /* … */
}
```

The demo app (`projects/demo/src/styles.css`) maps a light and a dark theme. The push previews keep system colours on
purpose (they show the phone, not the product), with their own light/dark toggle.

## Accessibility and phones

Every field has a label; tabs are WAI-ARIA tablists (arrow keys, Home, End); counts, saves, uploads and errors are
announced through live regions; the confirmation is a native modal `<dialog>` (Esc cancels; for deletes the safe
choice has focus); the cropper frame is labelled, described by the crop help, and moves with the arrow keys (Shift for
larger steps, + and − to resize), and its size slider has a label; pictures have alt text naming the
language and mode. Below 760 px the list turns into cards and the editor into one column with the preview after the
form.

## Demo and tests

```bash
cd clients && npm ci && cd angular   # npm start / test / build build the core first
npm ci
npx ng serve demo                 # pretend server in the browser: projects/demo/src/app/mock-backend.ts
npx ng test push-campaigns --watch=false
npx ng build push-campaigns
```

Against the campaigns sample host (`samples/Hexta.PushCampaigns.Sample.Campaigns`, `dotnet run`), open the demo once
with the server's mount; the choice is kept for the browser tab:

- http://localhost:4200/?api=http://localhost:5180/api/push (platform editor)
- http://localhost:4200/?api=http://localhost:5180/api/shop/push&sender=tenant (the shop's editor)
- add `&devUser=p01` to act as a seeded person, `&senderHeader=1` to send `X-Push-Sender`; `?api=mock` goes back to
  the pretend server.

## Changes

- **Unreleased**: `providePushCampaigns()` works in a lazy route's `providers` as well as the application's. The
  services are now provided by `providePushCampaigns()` rather than in the root injector (`providedIn: 'root'` is
  kept only to explain what is missing when it is not configured). Products that inject `PushCampaignsApi`,
  `PushConfigStore`, `PushConfirmService` or `PushCampaignsSettings` must do so below the injector that has
  `providePushCampaigns()`; with it in the application's providers, nothing changes.
- **Unreleased**: the picture cropper is built in (`PushCropperComponent`, on the core's crop logic, as in the React
  pages); `ngx-image-cropper` is no longer a peer dependency and can be removed from products that installed it only
  for these pages.
- **Unreleased**: `providePushCampaigns()` also takes a function that builds the options in the injection context, so a
  product can use its own services in them without listing the library's services itself.

## What changed from the earlier version

- `notification-image-picker`: signals and `input()`/`output()` instead of decorators and `ChangeDetectorRef`;
  limits from `GET /config` (max bytes, aspect ratio) instead of fixed constants; uploads to `POST /images` (one file →
  `{ key, url }`) instead of the earlier upload with object paths and slugs; messages shown inline and announced instead
  of the alert service; the canvas output steps the JPEG quality down until it fits instead of refusing; transparent
  PNGs are painted on white before JPEG encoding; a built-in cropper (the frame drawn at the target size, so small
  pictures still come out 1024 wide) instead of ngx-image-cropper 7 (`ImageCropperModule`); all text is in `labels`.
- Send page preview: a standalone component with Android, iPhone and browser mock-ups (the earlier version had one), the light/
  dark toggle as `aria-pressed` buttons, tokens configurable (`tokens`), and right-to-left text.

## Contract

The pages follow docs/http-api.md as built (phase 7). Points worth knowing:

- Lists are `{ items, total, page, pageSize }` (`GET /campaigns`, and `GET …/results?details=true&status=&page=`).
- `GET /config` → `languages[].direction` is `ltr` or `rtl` (any case; worked out from the tag when missing).
- Content rows send `imageKey` / `imageKeyDark` for uploaded pictures and `imageUrl` / `imageUrlDark` only for
  https addresses without a key; responses fill `imageUrl` from the key.
- `POST …/schedule` takes `{ sendAtUtc, confirm? }`; 409 with `confirmationNeeded` asks for `"confirm": true`.
- The delivery report carries `state`, `nextAtUtc`, `archived`, rates per slice, and skip reasons `optedOut`,
  `notOptedIn`, `noDevice`, `noLanguage`, `weeklyCap`, `tenantCap`. People rows are `{ name, reference, status,
  reason, device, devices, language, atUtc }`.
- `GET …/results.csv` returns the people as CSV (names and references only).
- `POST /campaigns` and `PUT /campaigns/{id}` take `{ name, content, audience, festival }`; the send time goes only
  through `POST …/schedule`.
- A choice condition is `{ key, op: "eq", values: [one value] }`.
- `POST /images` takes the file in a form field named `file` and `theme` (`light` or `dark`).
- Text limits are counted in characters people see; the server counts the same way (text elements).
- `{FirstName}` (and any configured word) is filled in by the server per person.
- `POST …/duplicate` copies text, pictures (both modes), link, audience and festival.

## Licence

MIT. Copyright (c) 2026 HextaSoft Digital Solutions.
