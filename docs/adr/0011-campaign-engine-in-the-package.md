# 0011. The campaign engine lives in the packages, driven by configuration

Date: 1 Dec 2026. Status: accepted (Velkumar).

## Context

The first plan (HextaBook docs/push-campaigns.md, 15 Nov) kept the package as a delivery library and built the
campaign layer — audiences, scheduling, quiet hours, caps, open tracking — inside HextaBook, moving it into a package
only when a second product needed it. On 1 Dec Velkumar decided that the campaign layer is part of the NuGet package
from the start, and that "everything should be driven by configuration", so every product uses the same engine.

Also decided on 1 Dec: version 1 has two senders (the platform to the product's users, and a tenant to its own
customers who said yes to offers); text per language with the person's choice first; at most 2 campaign pushes a
week per person, never 9 PM – 9 AM India time; the iPhone picture extension in the same release.

## Decision

- New packages `Hexta.PushCampaigns.Campaigns` (engine), `.EntityFrameworkCore` (storage), `.AspNetCore`
  (endpoints), `.WebPush` (browser provider), plus `@hexta/push-campaigns` (Angular) and `hexta_push` (Flutter).
- Product knowledge enters only through one adapter (`IPushAudienceSource`: recipients with keyed facts, and option
  lists) and configuration (dimensions, senders, caps, quiet hours, languages, links, image and text limits, storage
  names). The package contains no product, plan, role or business-type names.
- Built-in data sets (Indian states, an India festival calendar) ship as replaceable defaults.

## Consequences

- The package's public surface grows a lot; the API design for phases 5–7 goes into api-design.md before code, and the
  "no JSON library / no Polly" rule stays for the core (the engine may use System.Text.Json, part of the BCL).
- HextaBook's own push code (`HextaBook.PushNotification`) is replaced by the packages once phase 9 lands.
- Until nuget.org publishing (accounts pending), products consume a local package feed.
