# 0014. Phase 7: storage, endpoints, and the campaign rules decided on 1 Dec

Date: 1 Dec 2026. Status: accepted (Velkumar, decisions of 1 Dec; built by the Dev team in phase 7).

## Context

Phase 5 built the campaign engine with an in-memory store. Phase 7 adds the database store and the HTTP endpoints
that the Angular pages (`@hexta/push-campaigns`, phase 8) and the Flutter package (`hexta_push`) were being built
against at the same time. While it was built the maintainer settled the open points below, and reviews of the other
clients and of our earlier push code added requirements. ADRs 0012 and 0013 are used on other branches.

## Decisions

### Sending rules

1. **Weekly cap per audience kind.** The count key is (sender kind, recipient id): the application's users and
   tenants' customers never share a count, even when the application uses the same ids. A tenant customer's count
   covers every tenant; `WeeklyCapPerTenant` still limits each tenant.
2. **Quiet hours per recipient.** The window (default 21:00–09:00) is applied on each person's own clock: their
   preference, the time zone the adapter gives (`PushRecipient.TimeZone`), their device's, then the configured
   `TimeZone`. People inside their window are held, not skipped; the campaign returns to the schedule until the
   earliest window ends (`NotBefore`), and goes out to the rest then. Scheduling no longer holds the whole campaign.
3. **Sending lease.** A dispatcher run takes a campaign with a lease (`LockedUntil`, `LeaseId`, `Dispatcher:LeaseSeconds`,
   default 600) renewed before every chunk, and records each chunk's results at once. A campaign still "sending"
   after its lease is resumed by the next run, which sends only to recipients with no recorded result; only the chunk
   in flight when a run stopped can be sent twice (at least once for that chunk; the owner accepted this on 1 Dec 2026). Cancelling a sending campaign makes the next renewal fail, so it
   stops after the current chunk. Status changes are conditional updates in the store.
4. **Audience hint.** Recipients stay an `IAsyncEnumerable`; the engine passes a `PushAudienceHint` (conditions and
   device kinds) so an adapter can filter in its own database. It is only a hint: the engine applies every condition
   again, so an adapter must return a superset.

### What a push carries

5. **Data keys** (FCM data / Web Push JSON): `campaignId`, `title`, `body`, `image`, `imageDark`, `link`, `channel`
   (`Channel:AndroidChannelId`, "offers" by default), `openToken`; `test` = "1" on test sends (which carry
   `campaignId` but no `openToken`). `link` is a configured link key ("plan") or an https address, always in the data;
   `PushNotification.Link` is not used. Phase 5's `path` key is gone.
6. **One notification per recipient and platform.** The open token names the recipient, so each person gets their
   own notification, split by device kind: Android data-only (high priority, collapse key = campaign id), iPhone an
   alert with `mutable-content: 1` on every push (so the notification service extension can add the picture and
   report delivery; `content-available` stays off), browsers title, body and picture with the same data. With
   Firebase this costs no extra requests (its multicast is one request per token anyway).
7. **Open token.** base64url(campaign id, expiry, recipient id) "." base64url(HMAC-SHA256), with
   `Endpoints:OpenTokenKey` (at least 32 characters, checked at start-up, never logged) and `Endpoints:OpenTokenDays`
   (default 30). `POST /opened` and `POST /delivered` need nothing else, and are rate limited per address.

### Languages, text and pictures

8. **Any language.** Codes are BCP 47 tags checked by form, not a list. A person's language matches the exact tag,
   then shorter forms ("zh-Hans-CN" → "zh-Hans" → "zh"), then the default. Each language has a text direction
   (worked out from the tag: Arabic, Persian, Hebrew, Urdu… are right to left) that the editor gets in `/config`.
9. **Text limits in text elements** (`StringInfo.LengthInTextElements`), so a Tamil letter with its vowel signs or
   an emoji counts once; the provider's payload check stays in UTF-8 bytes.
10. **Personalisation** (based on our earlier renderer): `{FirstName}` and other configured words are filled per
    recipient from their facts after the language is chosen, with a fallback word per language ("there", "நண்பரே").
    Unknown words are left as typed by the renderer and refused by validation. The rendered text is what the payload
    check measures.
11. **Pictures by key.** Campaigns keep the picture store's key (`ImageKey`, `DarkImageKey`); the address is asked of
    `IPushImageStore` when a campaign goes out, so signed addresses are fresh (they should last days, not the earlier code's
    48 hours). Keys are new GUIDs, never made from campaign text, and the package never deletes a picture. Each
    language may have its own light and dark picture; dark falls back to light and back, and a language with neither
    uses the default language's. https addresses still work for products without a store.
12. **Upload checks without an image library.** Type from the file's signature (JPEG, PNG, WebP), size against
    `Image:MaxBytes`, width and height from the header, shape against `Image:AspectRatio` as a warning unless
    `EnforceAspectRatio`. Server-side resizing is the optional `Hexta.PushCampaigns.Images.SkiaSharp` package (an
    `IPushImageProcessor`, based on our earlier processor: EXIF orientation, fill and crop to 1024 × 512, JPEG 82 stepping down
    to 60 until ≤ 1 MB). SkiaSharp is MIT; Linux containers add `SkiaSharp.NativeAssets.Linux.NoDependencies`.

### Delivery report and devices

13. **Funnel:** targeted → skipped (with reasons) → sent (accepted by the provider) → delivered (the device said so;
    opening counts as delivered) → opened; failed apart, by the provider's error category. Breakdowns by language,
    device kind, day (default time zone) and hour (UTC); people pages and a CSV with the product's display names
    (`IPushAudienceSource.GetDisplayNamesAsync`), never tokens. iPhone delivery is best effort (the extension may
    not run); force-stopped apps report nothing.
14. **Retention.** Per-recipient results and events are kept `Retention:ResultsDays` (default 90, was 365) after a
    campaign is sent; then the totals are kept on the campaign for ever (`ArchivedTotals`) and the rows removed by
    the background service.
15. **Device health.** A token the provider says is not registered is marked inactive (kept, never sent to, until it
    registers again) instead of deleted; lasting errors add a failure, passing ones (rate limits, outages) don't; a
    success resets the count.

### Packages

16. **`Hexta.PushCampaigns.EntityFrameworkCore`** adds its tables to the application's own DbContext
    (`modelBuilder.ApplyPushCampaigns(storage)`, schema and prefix from `Storage`) and the application adds
    migrations in its own project, as EF Core requires. Rows are internal; texts and conditions are JSON columns
    saved with the campaign; times are UTC `DateTime` (comparable in SQL on PostgreSQL, SQL Server and SQLite).
    EF Core 8, 10 and 11 by target framework. The store shares the request's context, so its saves also save what
    the application left pending in it (documented).
17. **`Hexta.PushCampaigns.AspNetCore`** maps every route of [http-api.md](../http-api.md). The application supplies
    `IPushCallerResolver` (who is calling, as a sender and as a recipient). A person who is both platform admin and
    tenant owner is resolved by mapping twice with a fixed sender (`MapPushCampaigns("/api/admin/push",
    PushSenderKind.Platform)`) or by the `X-Push-Sender` header. Scheduling more than `ConfirmAudienceAbove` people
    (default 1,000) needs `"confirm": true`.

## Consequences

- `IPushCampaignStore` grew (leases, paging, totals, archiving, device health); both stores pass the same contract
  tests.
- `Endpoints:OpenTokenKey` is now required configuration.
- Left for later phases: the in-app inbox (a stored copy per person behind a switch, `GET /inbox`), an audited
  "send outside quiet hours" option for urgent notices, deleting pictures no campaign uses, per-recipient report
  aggregation in SQL for very large campaigns, and the Web Push provider in the sample (done on merge, 1 Dec 2026).
