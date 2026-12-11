# ADR 0007: SDK and CI toolchain

- Status: Accepted
- Date: 24 Nov 2026

## Context

The packages target net8.0, net10.0 and net11.0 (ADR 0001). Building a net11.0 target needs the .NET 11 SDK; the
.NET 10 SDK can't. Running tests for each target needs the matching runtime (8.0, 10.0, 11.0). The SDK version must be
the same locally and in CI so builds are reproducible.

The .NET 10 SDK and later run `dotnet test` with Microsoft.Testing.Platform (MTP) when `global.json` asks for it, and
refuse the old VSTest mode for MTP-based test projects such as xUnit v3.

## Decision

- `global.json`: SDK **11.0.100**, `rollForward: latestFeature` (accepts 11.0.1xx–11.0.9xx feature bands and patches,
  never a new major), `allowPrerelease: false`, and `test.runner: Microsoft.Testing.Platform`.
- Tests: **xUnit v3** (`xunit.v3`) on MTP, plus NSubstitute, and `Microsoft.Testing.Extensions.CodeCoverage` for
  `dotnet test -- --coverage`. No `Microsoft.NET.Test.Sdk` or VSTest adapter needed.
- Solution file: `Hexta.PushCampaigns.slnx` (XML solution format).
- Source Link: built into the .NET SDK (8 and later), so no `Microsoft.SourceLink.GitHub` package. It is enabled
  when `CI=true` (GitHub Actions sets it), together with `ContinuousIntegrationBuild` and warnings as errors. Local
  builds skip Source Link so a clone without a git remote builds cleanly.
- **CI (`.github/workflows/ci.yml`, written in phase 7)** on `ubuntu-latest`, with `actions/setup-dotnet`:
  - `dotnet-version: |` `8.0.x` / `10.0.x` / `11.0.x` — installs the 11.0 SDK (which builds all three targets, and
    is the one `global.json` selects) plus the 8.0 and 10.0 runtimes the tests need. (Installing an SDK also installs
    its runtime; the 8.0 and 10.0 SDKs are installed only to get their runtimes, and `global.json` keeps 11.0 in use.)
  - Steps: restore → `dotnet build -c Release` (warnings as errors through `CI=true`) →
    `dotnet format --verify-no-changes` → `dotnet test -c Release` (all three frameworks) with coverage →
    `dotnet list package --vulnerable --include-transitive` (fail on any) → `dotnet pack` → upload packages.
  - Optional later: a Windows job, since consumers often deploy there.
- Release workflow: same gates, then gitleaks secret scan, package-contents check, `dotnet nuget push` with a
  short-lived key from nuget.org Trusted Publishing (`NuGet/login`), so no NuGet key is stored in the repository
  (phase 7).

## Consequences

- Contributors need the .NET 11 SDK and, to run every test target, the 8.0 and 10.0 runtimes. A contributor with only
  the 11 SDK can still build everything and run the net11.0 tests (`dotnet test -f net11.0`).
- When .NET 12 ships, the SDK pin moves to 12 only if a net12.0 target is added; otherwise it stays on the 11 line
  (supported until Nov 2028).
- Verified locally on 24 Nov 2026 (Windows, SDK 11.0.100, runtimes 8.0.34, 10.0.15, 11.0.0): build with
  `-p:TreatWarningsAsErrors=true` gives 0 warnings, 0 errors; `dotnet test` runs the placeholder tests on all three
  frameworks.

## Alternatives considered

- **Pin SDK 10 and drop net11.0.** Not possible with the net11.0 requirement.
- **`rollForward: latestMajor`.** A machine with a future SDK would silently use it; less reproducible. Rejected.
- **VSTest (`Microsoft.NET.Test.Sdk` + `xunit.runner.visualstudio`).** Refused by `dotnet test` on SDK 10+ for MTP
  test projects unless configured; MTP is the supported direction. Rejected.
- **xUnit v2.** In maintenance; v3 is current. Rejected.
- **The `Microsoft.SourceLink.GitHub` package.** Redundant with the SDK, and its 11.0 version pulls
  `System.IO.Hashing` 11.0, which warns on net8.0. Rejected.
