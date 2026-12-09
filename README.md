# Prosirius NOC Monitoring Platform

A locally hosted network operations centre for Prosirius: one ASP.NET Core (.NET 10 LTS) service with a React + TypeScript UI, running as a Windows service. Requirements are in `Prosirius_NOC_Master_Requirements.md` (authoritative).

**Current state: Phase 1 (foundation).** Hierarchy administration, fixed roles with customer scoping, audit, branding, settings, dashboards with truthful *Not configured* states, the dark NOC view, and the Windows service skeleton are in place. **No external platform is connected yet.** Each connector is built only from verified vendor documentation (`docs/integrations/`), and until then the application collects and shows no monitoring data.

## Quick start (development)

```powershell
dotnet tool restore
cd web; npm ci; npm run build; cd ..
dotnet run --project src\Prosirius.Noc.Web        # http://localhost:5080, labelled development sign-in
powershell -File scripts\validate.ps1              # every check (add -E2E -ServiceSmoke for browser and service tests)
```

## Layout

| Path | Contents |
|---|---|
| `src/Prosirius.Noc.Domain` | Entities and domain rules (hierarchy, roles, monitoring identity/state/severity, dashboards) |
| `src/Prosirius.Noc.Application` | Use cases, authorisation, customer scope, audit |
| `src/Prosirius.Noc.Infrastructure` | EF Core persistence, secret protection, connector catalogue |
| `src/Prosirius.Noc.Migrations.*` | SQLite (dev/test) and PostgreSQL (production) migrations |
| `src/Prosirius.Noc.Connectors.Abstractions`, `src/Prosirius.Noc.Reporting.Abstractions` | Connector and reporting contracts |
| `src/Prosirius.Noc.Web` | Host, API, authentication, background services, SPA hosting |
| `web/` | React UI, unit tests, Playwright end-to-end tests |
| `tests/` | .NET unit and integration tests |
| `tools/Prosirius.Noc.LoadHarness` | Load harness (development/test hosts only) |
| `deploy/windows/` | Service install/uninstall, console smoke test, configuration templates |
| `scripts/validate.ps1` | Local/CI validation pipeline |
| `docs/` | ADRs, traceability, security, operations, integration evidence |

## Documentation

- Architecture decisions: `docs/adr/0001`–`0009`, including the **database selection (0004)**
- Requirements traceability: `docs/traceability.md`
- Permission matrix (approved 2026-12-08): `docs/security/permission-matrix.md`
- Developer setup: `docs/development/setup.md`
- Operations: `docs/operations/` (configuration, Entra ID, deployment, operator guide, backup/recovery, updates, troubleshooting, load testing, performance baseline)

## Requirements documents

1. `Prosirius_NOC_Master_Requirements.md` — authoritative requirements, architecture baseline, acceptance criteria, open gates, and a Q1–Q80 decision ledger.
2. `Prosirius_NOC_Claude_Code_Phased_Prompts.md` — run one phase prompt at a time after the previous acceptance gate passes.
3. `Prosirius_NOC_Claude_Code_Comprehensive_Prompt.md` — paste-ready master prompt that starts Phase 1 and stops for review.

Recommended use: place the master requirements file in the repository root, paste the comprehensive prompt into Claude Code for Phase 1, and use the dedicated phased prompts for later phases.
