# ADR 0001: Target frameworks

- Status: Accepted (net8.0 to be reviewed before 1.0.0)
- Date: 24 Nov 2026

## Context

The library is public and should run on every .NET version people use in production. Support dates, from the
official .NET support policy (checked 24 Nov 2026):

| Version | Type | Released | End of support |
|---|---|---|---|
| .NET 8 | LTS | 14 Nov 2023 | **10 Nov 2026 (already ended)** |
| .NET 10 | LTS | 11 Nov 2025 | 14 Nov 2028 |
| .NET 11 | STS | 10 Nov 2026 | 14 Nov 2028 (STS releases now get two years, the same end date as .NET 10) |

Dependencies:

- `FirebaseAdmin` 3.7.1 ships `lib/net6.0`, `lib/netstandard2.0` and `lib/net462`. net8.0, net10.0 and net11.0 all
  use its net6.0 build. (Firebase deprecated net6.0/net7.0 support in 3.4.0; the asset is still shipped.)
- `Microsoft.Extensions.*` 11.0.0 ships net10.0, net11.0, netstandard2.0/2.1 and net462 builds — **no net8.0 build**.
  8.0.x ships net8.0. 10.0.x ships net10.0.

## Decision

Target **`net8.0;net10.0;net11.0`** for both packages, and run the tests on all three.

- The list lives once, as `LibraryTargetFrameworks` in `Directory.Build.props`.
- Microsoft.Extensions versions follow the framework (conditional `ItemGroup`s in `Directory.Packages.props`):
  8.0.x for net8.0, 10.0.x for net10.0, 11.0.x for net11.0. A library should not push a net8.0 application onto
  11.x packages, and on net8.0 the 11.x packages would fall back to their netstandard2.0 build.
- No netstandard2.0 target: the library uses `TimeProvider`, `IMeterFactory`, `required`/`init`, and modern
  async APIs; .NET Framework users are not a target audience.

**Recommendation for 1.0.0: drop net8.0.** .NET 8 is out of support since 10 Nov 2026; by the time 1.0.0 ships, new
users will be on 10 or 11. Keeping it costs a third build and test run, a third version line of Microsoft.Extensions
packages, and holding back on APIs newer than .NET 8. It is kept for now; the decision is open question 1 in
architecture.md. Dropping a target framework later is a breaking change, so decide before 1.0.0, not after.

## Consequences

- Builds and tests run three times (fast for this size of library).
- Three version lines of Microsoft.Extensions packages to keep current.
- Code may only use APIs available in .NET 8 while net8.0 stays (or `#if` them, which we avoid).
- net11.0 users get the 11.x packages they already have; no downgrade or duplicate assemblies.

## Alternatives considered

- **net10.0 only.** Simplest, but excludes .NET 11 consumers from getting matching dependency versions and excludes
  anyone still on 8. Rejected because the product owner asked for net11.0 and net8.0 for now.
- **net8.0 + net10.0 only** (the original plan). Works on .NET 11 through the net10.0 build, but net11.0 consumers
  would get 10.x Microsoft.Extensions references; adding net11.0 is cheap and was requested.
- **netstandard2.0.** Widest reach, but loses `TimeProvider`-based testing, `IMeterFactory`, and nullable
  annotations in the BCL, and drags in polyfill packages. Rejected.
- **A single Microsoft.Extensions version (8.0.x) for all frameworks.** Smallest version matrix and works on all
  three, but net10/11 consumers would see the library asking for older packages than their framework has (harmless,
  NuGet picks the higher), and we could not use newer APIs. A reasonable fallback if the conditional groups prove a
  burden.
