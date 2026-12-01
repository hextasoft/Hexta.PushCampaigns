# Campaigns: design

Status: **design, 1 Dec 2026.** The delivery layer (phases 1–4) is built. This document specifies the campaign layer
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
| `Hexta.PushCampaigns.EntityFrameworkCore` | **new**: storage for the engine in the product's own database (its own tables, configurable schema and table prefix, migrations shipped in the package) | Campaigns, EF Core |
| `Hexta.PushCampaigns.AspNetCore` | **new**: minimal-API endpoints (admin and tenant campaign pages, audience count, test send, open report, device and preference registration) with authorization policy names from configuration | Campaigns, ASP.NET Core |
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
    "TimeZone": "Asia/Kolkata",
    "QuietHours": { "From": "21:00", "To": "09:00" },        // never sent inside this window (sender's time zone)
    "WeeklyCap": 2,                                          // campaign pushes per person per 7 days (all senders)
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
    "FestivalCalendar": { "Enabled": true, "Source": "BuiltInIndia" },
    "Retention": { "ResultsDays": 365 },
    "Storage": { "Schema": "push", "TablePrefix": "Push" }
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
- **Quiet hours:** a campaign scheduled inside the window, or still sending when the window starts, waits for the
  window to end (it is not dropped).
- **Weekly cap:** counted per person across senders over the last 7 days; people at the cap are skipped and shown as
  "skipped (cap)" in the results. Tenant senders also have their own per-tenant cap.
- **Language:** the person's chosen language → the device/browser language → `DefaultLanguage`; the campaign must have
  text in the default language.
- **Audience count:** the editor shows "about N people (M devices)" from the same query that sends.
- **Test send:** to the signed-in sender's own devices only, never counted.
- **Results:** sent, failed (with the provider's error), skipped (opted out, cap, no device), opened, and the
  product's own "did the action" events reported through the endpoints.

## 6. Phases

5. Campaign engine (`Campaigns`): model, configuration and validation, audience evaluation over `IPushAudienceSource`,
   scheduling with quiet hours and the cap, sending through `IPushNotificationService`, results. Unit tests with an
   in-memory store.
6. `WebPush` provider (browser and store customers).
7. `EntityFrameworkCore` store with shipped migrations; `AspNetCore` endpoints.
8. `@hexta/push-campaigns` Angular pages; `hexta_push` Flutter package with the iOS extension.
9. HextaBook adapter and configuration (first product), then HextaGym.

Publishing to nuget.org / npmjs.com stays as specified in the NuGet spec (accounts and keys from Velkumar). Until
then products consume the packages from a local feed built by the release script.
