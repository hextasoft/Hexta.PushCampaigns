# Campaigns: design

Status: **design 1 Dec 2026; engine built in phase 5, storage and endpoints in phase 7 ([ADR 0014](adr/0014-phase-7-storage-endpoints-and-campaign-rules.md)).** This document specifies the campaign layer
on top of it: who sends what to whom and when. Decision record: [ADR 0011](adr/0011-campaign-engine-in-the-package.md).

## 1. Goal

Every HextaSoft product (HextaBook first, then HextaGym, HextaDesk, HextaClinq, HextaAuto) sends push campaigns the
same way, and **nothing about a product is written in the package**. A product adds the packages, writes one small
adapter that answers "who are my users and what do I know about them", and configures the rest in `appsettings.json`.

Two kinds of sender, both in version 1:

| Sender | Example | Recipients |
|---|---|---|
| **Platform** | HextaSoft → HextaBook's owners and staff: "Pongal offer on Gold", "New invoice themes" | The product's own users (phone app and browser) |
| **Tenant** | A shop → its store customers: "Fresh mangoes in today" | The tenant's customers who said **yes to offers** (browser push from the store) |

A product may turn either off in configuration.

## 2. Packages

| Package | Contains | Depends on |
|---|---|---|
| `Hexta.PushCampaigns` | (exists) delivery: model, targets, validation, retry | Microsoft.Extensions abstractions |
| `Hexta.PushCampaigns.Firebase` | (exists) FCM provider | core, FirebaseAdmin |
| `Hexta.PushCampaigns.WebPush` | (exists, phase 6) browser push (VAPID, RFC 8030/8291/8292) provider | core, `Microsoft.Extensions.Http`; encryption and VAPID on the base class library ([ADR 0012](adr/0012-web-push-provider.md); the `WebPush` package is MPL-2.0, not MIT) |
| `Hexta.PushCampaigns.Campaigns` | **new**: campaign engine — campaigns, content per language, audience rules, scheduling, quiet hours, weekly cap, per-person opt-out, test send, results, open tracking, festival calendar | core |
| `Hexta.PushCampaigns.EntityFrameworkCore` | storage for the engine in the product's own database: its tables added to the product's DbContext (configurable schema and table prefix); the product adds migrations in its own project, as EF Core requires | Campaigns, EF Core |
| `Hexta.PushCampaigns.AspNetCore` | minimal-API endpoints (admin and tenant campaign pages, audience count, test send, delivery report and CSV, picture upload, open and delivery receipts, device and preference registration) with authorization policy names from configuration; background dispatcher | Campaigns, ASP.NET Core |
| `Hexta.PushCampaigns.Images.SkiaSharp` | optional server-side picture processing (upright, 1024 × 512, JPEG within 1 MB) | Campaigns, SkiaSharp (MIT) |
| `Hexta.PushCampaigns.Images.S3`, `Hexta.PushCampaigns.Images.AzureBlob` | optional picture stores for uploads ([ADR 0017](adr/0017-picture-store-packages.md)) | Campaigns and the storage's SDK |
| `@hexta/push-campaigns` (npm) | **new**: Angular pages for the admin and tenant campaign editors, themed by CSS variables | Angular |
| `hexta_push` (Flutter, git) | **new**: channels ("Offers and tips"), big picture, tap → link, "opened" report, iOS Notification Service Extension | Flutter |

The engine package never references a provider or EF Core; the endpoints package never references a product.

## 3. What the product writes: one adapter

```csharp
public interface IPushAudienceSource
{
    // People the sender may reach, already filtered by the product's own rules (tenant boundary, active, not deleted).
    IQueryable<PushRecipient> Recipients(PushSender sender);

    // Values for list-type dimensions whose options come from the product at run time (plans, business types…).
    Task<IReadOnlyList<PushOption>> OptionsAsync(string dimensionKey, PushSender sender, CancellationToken ct);
}

public sealed record PushRecipient(
    string RecipientId,                     // the product's user or customer id
    string? TenantId,                       // which business/gym they belong to (tenant campaigns filter on it)
    string? Language,                       // their chosen language; null = device/browser language
    IReadOnlyDictionary<string, string?> Facts);   // dimension key → value, e.g. state=33, plan=gold, role=owner
```

`Facts` keys are the dimension keys in configuration; the engine never knows what "plan" means. Devices (tokens) and
preferences (offers on/off, language) are stored by the package itself, registered through its endpoints.

## 4. Configuration (everything else)

```jsonc
"PushCampaigns": {
  "Campaigns": {
    "TimeZone": "Asia/Kolkata",                              // default; quiet hours follow each person's own zone
    "QuietHours": { "From": "21:00", "To": "09:00" },        // never sent inside this window (recipient's own clock)
    "WeeklyCap": 2,                                          // campaign pushes per person per 7 days (per audience kind)
    "DefaultLanguage": "en",
    "Languages": [ { "Code": "en", "Name": "English" }, { "Code": "hi", "Name": "हिन्दी" }, { "Code": "ta", "Name": "தமிழ்" } ],
    "Image": { "MaxBytes": 1048576, "AspectRatio": "2:1" },
    "Text": { "TitleMax": 65, "BodyMax": 240 },
    "Channel": { "AndroidChannelId": "offers", "AndroidChannelName": "Offers and tips" },
    "Senders": {
      "Platform": { "Enabled": true, "Policy": "PlatformAdmin", "Devices": [ "Android", "Ios", "Browser" ] },
      "Tenant":   { "Enabled": true, "Policy": "TenantAdmin",  "Devices": [ "Browser" ], "WeeklyCapPerTenant": 3,
                    "RequireOptIn": true }
    },
    "Dimensions": [
      { "Key": "state",    "Label": "States",        "Type": "MultiSelect", "Options": "IndianStates", "Senders": [ "Platform" ] },
      { "Key": "plan",     "Label": "Plan",          "Type": "MultiSelect", "Options": "FromProduct",  "Senders": [ "Platform" ] },
      { "Key": "planStatus","Label": "Plan status",  "Type": "MultiSelect", "Options": [ "trial", "paid", "due" ] },
      { "Key": "shopType", "Label": "Business type", "Type": "MultiSelect", "Options": "FromProduct" },
      { "Key": "role",     "Label": "Who",           "Type": "Choice",      "Options": [ "owners", "everyone" ] },
      { "Key": "joined",   "Label": "Joined",        "Type": "DaysAgo" },
      { "Key": "lastActive","Label": "Last active",  "Type": "DaysAgo" },
      { "Key": "language", "Label": "Language",      "Type": "Language" },
      { "Key": "device",   "Label": "Device",        "Type": "Device" }
    ],
    "Links": [ { "Key": "plan", "Label": "Plan & billing", "Path": "/business/plan" } ],   // picker in the editor; any https address also allowed
    "LinkBaseUrl": "https://app.example.com",                // browsers get data.url = this + the link's path (optional)
    "FestivalCalendar": { "Enabled": true, "Source": "BuiltInIndia" },
    "Retention": { "ResultsDays": 90 },                     // per-person rows; totals are kept for ever
    "Storage": { "Schema": "push", "TablePrefix": "Push" },
    "Personalisation": [ { "Token": "FirstName", "Fact": "firstName", "Fallback": "there", "Fallbacks": { "ta": "நண்பரே" } } ],
    "ConfirmAudienceAbove": 1000,                            // larger audiences need an explicit confirmation
    "Endpoints": { "OpenTokenKey": "<secret, 32+ characters>", "OpenTokenDays": 30, "DevicePolicy": null, "ReceiptsPerMinute": 300 },   // key required except in Development (temporary key, warning)
    "Dispatcher": { "IntervalSeconds": 60, "LeaseSeconds": 600, "RetryMinutes": 60 },
    "Providers": { "Browser": "WebPush" }                   // provider per device kind (ADR 0015); others: the default
  }
}
```

Built-in option sets (`IndianStates`, `BuiltInIndia` festivals) ship in the package as data; a product can replace
them by listing values. Every number above has a default; missing configuration means "the default", invalid
configuration fails at start-up (the core package's options validation pattern).

## 5. Rules the engine enforces

- **Opt-out wins:** a person who turned "Offers and tips" off, or a customer who never said yes (tenant sender with
  `RequireOptIn`), is never sent a campaign. Order alerts and other product messages are not campaigns and never
  count.
- **Quiet hours, on each person's clock:** the window applies in the person's time zone (their preference → what the
  product knows → their device's → `TimeZone`). People inside it are held, not dropped; the campaign goes out to them
  when their window ends (phase 7, ADR 0014). Admin campaigns obey it too; an audited "send now anyway" for urgent
  notices is a later phase.
- **Weekly cap, per audience kind:** counted per (sender kind, person) over the last 7 days — the product's users and
  tenants' customers never share a count. People at the cap are skipped ("weekly cap"). Tenant senders also have
  their own per-tenant cap.
- **Language, from anywhere:** languages are BCP 47 tags ("ta", "ar", "zh-Hans", "pt-BR", "es-419"). The person's
  chosen language → the product's → the device's, each matched exactly then by shorter forms ("pt-BR" → "pt") →
  `DefaultLanguage`; the campaign must have text in the default language. Right-to-left languages are marked for the
  editor. Text limits count characters as people see them.
- **Personalisation:** `{FirstName}` and other configured words are filled per person, with a fallback word per
  language; unknown words are refused.
- **Pictures:** each language may have a light and a dark picture, kept by the picture store's key and turned into an
  address when the campaign goes out; a language without one uses the default language's.
- **Audience count:** the editor shows "about N people (M devices)" from the same planning that sends, and a campaign
  reaching more than `ConfirmAudienceAbove` people needs an explicit confirmation to schedule.
- **Test send:** to the signed-in sender's own devices, or to up to 20 chosen people; never counted.
- **Delivery report:** targeted → skipped (with reasons) → sent (accepted by the provider) → delivered (the device
  confirmed; best effort) → opened, failed apart by the provider's error; by language, device, day and hour; people
  with the product's display names, as JSON pages and CSV; progress while sending. Per-person rows are kept
  `Retention:ResultsDays` (default 90), totals for ever.
- **Sending survives restarts:** a lease per campaign and results recorded per chunk; a stopped run is resumed without
  sending twice, except the chunk in flight. Delivery is **at least once** for that chunk (at most `SendChunkSize`
  people, default 1,000): if the process stops after the provider accepted a chunk but before its results were saved,
  the next run sends that chunk again and those people may get the notification twice. The owner accepted this on
  1 Dec 2026; the Android collapse key (the campaign id) makes a repeat replace the first notification on the phone.
- **Passing failures are tried again** (ADR 0019): people whose push failed because of a rate limit, an outage or the
  network get no result yet; the campaign goes back to the schedule and tries only them again, about every 5 minutes for
  `Dispatcher:RetryMinutes` (default 60). Then they are recorded as failed. Timeouts are not tried again.
- **Each device through its provider:** `Providers` names the push provider for a kind of device (for example
  `"Browser": "WebPush"` with Firebase as the default provider), so one campaign reaches phones and browsers in one
  send (ADR 0015). Kinds not listed go to the default provider; a name that is not registered fails those recipients
  (`notSupported`) and the rest are sent.

The built-in festival calendar is India's; products outside India supply their own `IFestivalCalendar` (or turn the
calendar off). The built-in Indian states are likewise only a default option set.

## 6. Phases

5. Campaign engine (`Campaigns`): model, configuration and validation, audience evaluation over `IPushAudienceSource`,
   scheduling with quiet hours and the cap, sending through `IPushNotificationService`, results. Unit tests with an
   in-memory store.
6. `WebPush` provider (browser and store customers).
7. `EntityFrameworkCore` store, `AspNetCore` endpoints, `Images.SkiaSharp` picture processor, campaigns sample host (built 1 Dec 2026, ADR 0014).
8. `@hexta/push-campaigns` Angular pages; `hexta_push` Flutter package with the iOS extension.
9. HextaBook adapter and configuration (first product), then HextaGym.

Publishing to nuget.org / npmjs.com stays as specified in the NuGet spec (accounts and keys from Velkumar). Until
then products consume the packages from a local feed built by the release script.
