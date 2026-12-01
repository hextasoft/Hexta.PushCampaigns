# 0016. React pages and a framework-free client core

Date: 1 Dec 2026. Status: proposed (phase 8b).

## Context

The owner decided on 1 Dec 2026 that the campaign pages must not be Angular-only: React must be supported too. The
Angular library (`@hexta/push-campaigns`, phase 8, ADR 0013 for the Flutter side) held the HTTP shapes, the labels,
and all the editor and report logic (languages and direction, character counting, `{FirstName}`, time zones and
quiet hours, audience conditions, festival ideas, picture planning and the JPEG size steps, the funnel) next to its
components. Copying that into a React library would mean two copies of every rule to keep in step with the server.

## Decision

**Three npm packages under `clients/`.**

| Package | Folder | Contents |
|---|---|---|
| `@hexta/push-campaigns-core` | `clients/core` | HTTP shapes; `PushCampaignsClient` over `fetch` (base URL, fixed or per-request headers, sender header, credentials, abort signals, `PushApiError` with the problem body) and `PushApiRoutes`; `PushSettings` (labels with overrides, `text`, numbers and dates in the configured time zone) and the option set both UI libraries take; `PushNames`; the editor, audience, festival, time-zone, text and report logic; picture checks, `planImage`, `renderToTarget` / `cropToTarget` on a canvas, the crop-frame maths; a browser Web Push subscribe helper (`subscribeToWebPush`, `unsubscribeFromWebPush`). No runtime dependency. |
| `@hexta/push-campaigns` | `clients/angular` | The Angular pages, now importing the core. Its public API is unchanged: the moved files are re-exports, `PushCampaignsSettings` extends the core's `PushSettings`, and `PushCampaignsApi` keeps `HttpClient` (so a product's interceptors still apply) with the core's routes. |
| `@hexta/push-campaigns-react` | `clients/react` | The React pages and components (list, editor, report, preview, audience builder, picture picker, cropper), hooks, and `<PushCampaignsProvider>`. Re-exports the core. |

`core` and `react` share an npm workspace (`clients/package.json`); the Angular workspace stays on its own and links
the core with `file:../core` (its `npm start`, `test` and `build` build the core first). Each package builds and tests
on its own (`npm test`, `npm run build`); the core and React use tsup (ESM + `.d.ts`) and Vitest.

**React choices.**

- React 18.2+ and 19 as peer dependencies; function components and hooks only, no API that exists in only one of
  them. The 50 React tests were run on React 19.3.1 and 18.3.1.
- No router dependency. Pages take `onNavigate(to, { notice })` and an optional `hrefFor(to)` (then they draw real
  `<a href>` links); `pushRoutePath` gives the same relative paths as the Angular routes. Unsaved changes are
  reported with `onDirtyChange`; the README shows the React Router `useBlocker` wiring, and the editor warns on tab
  close itself. A new campaign's first save calls `onCreated(id)` so the product can show the address without
  remounting the editor (the Angular page uses `Location.replaceState` for the same reason).
- Data loading through a small `useResource` (abort on change and unmount, value kept while reloading) rather than a
  data library, so products using TanStack Query, SWR or none of them are not forced into one.
- Styles: one plain stylesheet on the same `--hexta-push-*` variables as Angular, every class prefixed `hpc-`. The
  provider injects it as a `<style>` element by default (no bundler set-up); `injectStyles={false}` plus
  `@hexta/push-campaigns-react/styles.css` for strict Content Security Policies.
- Confirmations: the product's `confirm` option, or a built-in native modal `<dialog>` with focus management.

**Cropper: built in.** The Angular pages used `ngx-image-cropper` at first. For React we wrote a small cropper (a frame locked
to the shape over the picture, drag, arrow keys, + and −, a labelled size slider; the result drawn at 1024 × 512 by
the core's `cropToTarget`) instead of taking `react-easy-crop` (MIT, maintained) as a peer dependency. Reasons: no
extra install for products; the keyboard and screen-reader behaviour is ours to keep; the crop maths sits in the core
and is tested there; the output size is exact by construction, so the "crop came out the wrong size" path of the
Angular picker is not needed. (1 Dec 2026: the Angular pages now use the same built-in cropper too, see question 2.)

## Consequences

- One copy of every client rule. A change to the HTTP contract or a rule is made in the core and both UI libraries get
  it; their own tests (101 Angular specs, 50 React tests) and the core's 85 cover it.
- The core is versioned with the two UI libraries (same version number), like the .NET packages (ADR 0002).
- Publishing order: the core first, then the UI libraries (their dependency on `^0.1.0` must resolve).
- The React demo (`clients/react/demo`, Vite, port 4300) now has a pretend server like the Angular demo's (question 3);
  `?api=` still points it at the campaigns sample host,
  whose CORS now allows `http://localhost:4300` as well as 4200.

## Open questions for the owner

1. Publish the three packages under the `@hexta` scope on npmjs.com (scope to reserve), or keep them as built folders
   until a product outside HextaSoft needs them?
2. ~~Should the Angular pages later move to the built-in cropper too (dropping the `ngx-image-cropper` peer dependency),
   so both frameworks crop the same way?~~ Done 1 Dec 2026: `PushCropperComponent` on the core's crop logic; the peer
   dependency is gone.
3. ~~A pretend server for the React demo (sharing the Angular demo's data) so it runs without .NET: worth it?~~ Done 1 Dec
   2026 (`demo/src/mock-backend.ts`, given to the provider as its `fetch`).
4. Vue or Svelte pages: on demand only, built on the core.
