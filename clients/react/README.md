# @hexta/push-campaigns-react

React pages for push campaigns: the campaign list, a full-page editor (message per language with right-to-left
languages, light and dark pictures with a cropper, link, `{FirstName}`, audience builder with a live count, schedule
with quiet hours, festival ideas, phone and browser preview, test send) and the delivery report. They talk to the
endpoints of `Hexta.PushCampaigns.AspNetCore` ([HTTP contract](../../docs/http-api.md)) and do what the Angular
pages ([`@hexta/push-campaigns`](../angular/projects/push-campaigns/README.md)) do: both are built on
[`@hexta/push-campaigns-core`](../core/README.md), with the same labels, rules and theming variables.

> **0.9.x.** On npm; the API may still change before 1.0.

- React 18.2 or later, or React 19 (function components and hooks only; the tests run on both).
- Dependency: `@hexta/push-campaigns-core`. Peer dependencies: `react`, `react-dom`. Nothing else: no router, no
  UI kit, no icon set, no cropper package.
- Router-agnostic: the pages ask the product to navigate (`onNavigate`) and, when given addresses (`hrefFor`), draw
  real links.
- ESM with type declarations; the styles are plain CSS on `--hexta-push-*` variables, light and dark.

## Install

```bash
npm install @hexta/push-campaigns-react     # brings @hexta/push-campaigns-core with it
```

To build it from source instead:

```bash
cd clients                 # npm workspace: core and react
npm ci
npm run build              # core/dist and react/dist (with react/dist/styles.css)
# in the product:
npm install ../path/to/clients/core ../path/to/clients/react
```

## Provider

```tsx
import { PushCampaignsProvider } from '@hexta/push-campaigns-react';

<PushCampaignsProvider
  apiBaseUrl="/api/push"                                   // where the product mapped MapPushCampaigns(...)
  sender="platform"                                        // or "tenant" (wording only; the server decides access)
  headers={() => ({ Authorization: `Bearer ${auth.token()}` })} // asked before every request; or a fixed object
>
  {/* pages and components */}
</PushCampaignsProvider>
```

It takes every option of the Angular `providePushCampaigns` (same names, same defaults), plus how requests are made:

| Prop | Default | What it does |
|---|---|---|
| `apiBaseUrl` | (required) | Prefix of every route, e.g. `/api/push` or `https://api.example.com/api/push`. |
| `sender` | (required) | `'platform'` or `'tenant'`. |
| `senderHeader` | `false` | Sends `X-Push-Sender` with every request (one mapping serving both kinds of sender). |
| `headers` | none | An object, or a function (sync or async) asked before each request. |
| `credentials` | `same-origin` | `fetch` credentials; `include` when the API is on another origin and signs in with cookies. |
| `fetch` | global `fetch` | The product's own `fetch` wrapper. |
| `client` | made from the above | A ready `PushCampaignsClient` (core) instead. |
| `labels` | English | Any UI text by key (`DEFAULT_PUSH_CAMPAIGN_LABELS`); `{placeholders}` are filled in. |
| `locale`, `dateFormat` | browser, `d MMM y, h:mm a` | Numbers and dates; times always in the configured time zone. |
| `linkResolver` | the link's `path` | What "Opens …" shows for a configured link. |
| `tokens` | `[{ token: 'FirstName', sample: 'Priya' }]` | Personalisation tokens and the preview's sample. |
| `largeAudience` | server's `confirmAudienceAbove`, else 1,000 | Above it, the server's 409 confirmation is the one dialog. |
| `festivalStatesDimension`, `festivalDaysAhead` | `'state'`, 60 | Festival ideas. |
| `audienceCountDebounceMs` | 400 | Wait after a change before counting the audience again. |
| `confirm` | built-in `<dialog>` | `(request) => Promise<boolean>`: the product's own confirmation dialog. |
| `injectStyles` | `true` | Adds the stylesheet as a `<style>` element. Set `false` and import `@hexta/push-campaigns-react/styles.css` under a Content Security Policy without inline styles. |

`GET /config` is loaded once for everything under the provider.

## Pages and routes (React Router)

The pages never import a router. They describe where to go as a `PushRoute` (`{ page: 'list' }`, `{ page: 'new' }`,
`{ page: 'edit', id }`, `{ page: 'report', id }`); `pushRoutePath(to)` turns it into the same relative paths as the
Angular routes (`''`, `new`, `:id`, `:id/results`).

```tsx
import { CampaignEditor, CampaignList, CampaignReport, pushRoutePath, usePushConfirm, usePushSettings,
  type PushNavigateOptions, type PushRoute } from '@hexta/push-campaigns-react';
import { useEffect, useRef } from 'react';
import { useBlocker, useLocation, useNavigate, useParams } from 'react-router';

const BASE = '/admin/campaigns';
const hrefFor = (to: PushRoute) => `${BASE}/${pushRoutePath(to)}`;

function useGo() {
  const navigate = useNavigate();
  return (to: PushRoute, options?: PushNavigateOptions) => navigate(hrefFor(to), { state: options });
}

export function ListRoute() {
  const notice = (useLocation().state as PushNavigateOptions | null)?.notice;   // "Campaign scheduled."
  return <CampaignList onNavigate={useGo()} hrefFor={hrefFor} notice={notice} />;
}

export function EditorRoute() {
  const { id } = useParams();
  const confirm = usePushConfirm();
  const labels = usePushSettings().labels;
  const dirty = useRef(false);                                // a ref: the editor reports "saved" just before it leaves
  const blocker = useBlocker(() => dirty.current);
  useEffect(() => {
    if (blocker.state !== 'blocked') return;
    confirm({ title: labels.unsavedTitle, message: labels.unsavedMessage, confirmLabel: labels.unsavedLeave,
      cancelLabel: labels.unsavedStay, tone: 'danger' }).then((leave) => (leave ? blocker.proceed() : blocker.reset()));
  }, [blocker, confirm, labels]);
  return (
    <CampaignEditor
      key={id ?? 'new'}
      id={id}
      onNavigate={useGo()}
      hrefFor={hrefFor}
      onDirtyChange={(value) => (dirty.current = value)}
      // A new campaign's first save: show its address without starting the editor again.
      onCreated={(newId) => window.history.replaceState(window.history.state, '', hrefFor({ page: 'edit', id: newId }))}
    />
  );
}

export function ReportRoute() {
  const { id } = useParams();
  return <CampaignReport id={id!} onNavigate={useGo()} hrefFor={hrefFor} />;
}

// createBrowserRouter([... { path: 'admin/campaigns', element: <ListRoute /> },
//   { path: 'admin/campaigns/new', element: <EditorRoute /> }, { path: 'admin/campaigns/:id', element: <EditorRoute /> },
//   { path: 'admin/campaigns/:id/results', element: <ReportRoute /> } ...])
```

`useBlocker` needs a data router (`createBrowserRouter`). With another router, call its own "block navigation" API
from `onDirtyChange`. The editor itself warns when the tab is closed with unsaved changes.

| Component | Props | What it shows |
|---|---|---|
| `<CampaignList>` | `onNavigate`, `hrefFor?`, `notice?`, `pageSize?` | Status tabs, pagination, sent and opened, edit / report / duplicate / use again / cancel / delete (each asks first) |
| `<CampaignEditor>` | `id?`, `onNavigate`, `hrefFor?`, `onCreated?`, `onDirtyChange?` | A new campaign, or a draft or scheduled one (read-only once sending, sent or cancelled) |
| `<CampaignReport>` | `id`, `onNavigate`, `hrefFor?`, `refreshMs?` | The delivery report |
| `<PushPreview>` | `title`, `body`, `imageUrl`, `imageUrlDark`, `dir`, `lang`, `devices`, `imageNote`, `appLabel`, `theme`, `onThemeChange` | Android, iPhone and browser mock-ups, light or dark |
| `<AudienceBuilder>` | `config`, `devices`, `onDevicesChange`, `conditions`, `onConditionsChange`, `disabled`, `onCounted` | Devices, conditions and "About N people, M devices" |
| `<ImagePicker>` | `imageUrl`, `imageUrlDark`, `limits`, `disabled`, `alt`, `onChange(theme, { key, url } \| null)` | Light and dark pictures with upload, scaling and the cropper, or by web address (`key` is null then). `limits.upload: false` leaves only the address |
| `<Cropper>` | `file`, `size`, `aspectRatio`, `onChange(area)` | The cropper on its own |

Every page and component must be inside `<PushCampaignsProvider>`.

## Hooks

| Hook | Returns |
|---|---|
| `usePushConfig()` | `GET /config` as `{ data, error, status, isLoading, reload }` (shared, loaded once) |
| `useCampaigns({ status, page, pageSize })` | A page of campaigns |
| `useCampaign(id)` | One campaign |
| `useCampaignReport(id, { refreshMs })` | The report, plus `live`; fetched again every 5 seconds while sending or held by quiet hours, and stops when done or unmounted |
| `useRecipients(id, { status, page, refreshMs })` | The people of a report |
| `useAudienceCount(request, { debounceMs })` | `{ count, counting, failed }`, debounced, the previous request aborted |
| `useDimensionOptions(dimension, config)`, `useFestivals(years)` | Choices for conditions, festival calendars |
| `useWebPush({ vapidPublicKey, serviceWorkerUrl })` | `{ supported, permission, subscribed, busy, error, subscribe, unsubscribe }` for this browser (`PUT` / `DELETE /devices`) |
| `usePushSettings()`, `usePushClient()`, `usePushConfirm()` | Labels and formatting, the fetch client, the confirmation |
| `useResource(key, load)` | The small loader the hooks are built on (abort on change, value kept while reloading) |

Requests are aborted when a component unmounts or its inputs change. Everything from the core (HTTP shapes, client,
helpers, labels) is re-exported, so one import is enough.

## The editor and the report

They follow the Angular pages point by point; see its README for the details of each part (languages and direction,
picture rules, link, audience, schedule and quiet hours, festival ideas, preview, test send, the large-audience 409,
the funnel, skip and failure reasons, rates, breakdowns, people and CSV, live progress, archived reports).

**The cropper** is built in, not a package. A picture that is neither exactly 1024 × 512 nor a larger 2:1 picture
opens a frame locked to the configured shape: drag it, move it with the arrow keys (Shift moves 10 % of the width),
make it bigger or smaller with + and − or the labelled *Frame size* slider. The chosen part is drawn on a canvas at
1024 × 512 and saved as JPEG, the quality stepped down until it fits `image.maxBytes`. We chose a built-in cropper over
`react-easy-crop` (MIT, well kept) so that products install nothing extra, the keyboard and screen-reader behaviour is
ours to keep, and the crop maths lives in the core where other frameworks can use it.

## Theming

The same `--hexta-push-*` variables as the Angular pages (text, surfaces, border, primary, danger, success, warning,
radius, focus ring, shadow, overlay; see the Angular README's table). Set them on `:root`, mapped from the product's
own tokens, and again for its dark theme. Every class starts with `hpc-` and every page root has the class `hpc`. The
preview mock-ups keep system colours on purpose, with their own light/dark switch.

## Accessibility and phones

Every field has a label; tabs are WAI-ARIA tablists (arrow keys, Home, End); counts, saves, uploads and errors are
announced through live regions; confirmations are a native modal `<dialog>` (Esc cancels, the safe choice has focus
for deletes, focus returns afterwards); the crop frame is focusable, labelled and moves with the keyboard; inputs carry
`lang` and `dir`. Below 760 px the list turns into cards and the editor into one column.

## Demo and tests

```bash
cd clients && npm ci
cd react
npm test                   # Vitest + React Testing Library (jsdom), the library and the demo's pretend server
npm run build              # tsup → dist (ESM + .d.ts) and dist/styles.css
npm run demo               # Vite on http://localhost:4300, React Router, the library's sources
```

On its own the demo uses a pretend server in the browser (`demo/src/mock-backend.ts`, the same data and rules as the
Angular demo's): every route the pages call is answered from memory, a little slowly, so nothing else needs to run.
It is a `fetch` given to the provider (`<PushCampaignsProvider fetch={mockPushFetch}>`), the way a product can pass
its own `fetch` wrapper; the browser's `fetch` is left alone. It keeps campaigns, copies and uploaded pictures until
the page is reloaded, asks to confirm sends above 1,000 people with the server's 409, moves a sending campaign on
each time its report refreshes, and serves the people as CSV.

To try it against the campaigns sample host (`samples/Hexta.PushCampaigns.Sample.Campaigns`, `dotnet run`), whose
CORS allows port 4300, open the demo once with the server's mount; the choice is kept for the browser tab:

- http://localhost:4300/?api=http://localhost:5180/api/push (platform editor)
- http://localhost:4300/?api=http://localhost:5180/api/shop/push&sender=tenant (the shop's editor)
- `&devUser=p01` acts as a seeded person, `&senderHeader=1` sends `X-Push-Sender`; `?api=mock` goes back to the
  pretend server. With the sample host, *Turn on notifications* subscribes the browser with `useWebPush`
  (`demo/public/sw.js`). The header has a dark-theme switch either way.

## Licence

MIT. Copyright (c) 2026 HextaSoft Digital Solutions.
