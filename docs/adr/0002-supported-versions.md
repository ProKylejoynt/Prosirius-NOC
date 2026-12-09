# ADR 0002 — Supported runtime, framework and package versions

- **Status:** Accepted (Phase 1)
- **Date:** 2026-12-08
- **Requirements:** Master §5.2, §16.4

## Decision

| Component | Version | Reason |
|---|---|---|
| .NET SDK / ASP.NET Core | **.NET 10 LTS**, SDK `10.0.404` pinned in `global.json` (`rollForward: latestPatch`) | Current LTS release. .NET 11 is an STS release and is not chosen for a long-running service. |
| EF Core | 10.0.15 | Matches the runtime. |
| PostgreSQL provider | Npgsql.EntityFrameworkCore.PostgreSQL 10.0.4 | ADR 0004. |
| Authentication | Microsoft.Identity.Web 4.18.0 | Microsoft-supported OIDC library for Entra ID. |
| Logging | Serilog.AspNetCore 10.0.0, Serilog.Sinks.File 8.0.0, Serilog.Formatting.Compact 3.1.0 | Structured JSON logs (ADR 0009). |
| Windows service hosting | Microsoft.Extensions.Hosting.WindowsServices 10.0.15 | ADR 0009. |
| Tests | xunit.v3 4.0.4 on Microsoft.Testing.Platform; Microsoft.AspNetCore.Mvc.Testing 10.0.15 | Real-host integration tests. |
| Node.js (build only) | 26.x (26.14.0 used in Phase 1) | Even-numbered Node lines are LTS. Node is only needed to build the UI, not on the server at runtime. |
| React | 19.3.1, react-router 8.5.3 | Current stable. |
| TypeScript | 6.0.3 | typescript-eslint 8.75 supports `<6.1`. TypeScript 7 is held back until lint tooling supports it. |
| Build / test | Vite 8.4.1, Vitest 5.1.2, Playwright 1.65.2 (uses installed Microsoft Edge, `channel: msedge`), ESLint 10.16.0, Prettier 3.10.2 | |

## Locking

- .NET: Central Package Management (`Directory.Packages.props`) with `RestorePackagesWithLockFile`. Every project has a committed `packages.lock.json`, and CI/validation restores with `--locked-mode`.
- npm: exact versions in `package.json` (no ranges), `package-lock.json`, and `npm ci` in validation.
- Analysis: `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, nullable enabled.

## Review

Re-check these versions at each phase gate. Patch updates are applied through the update process (`docs/operations/update.md`) after the validation script passes.
