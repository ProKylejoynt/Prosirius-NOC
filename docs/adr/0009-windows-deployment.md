# ADR 0009 — Windows deployment

- **Status:** Accepted (Phase 1 skeleton). The production DNS name, certificate method, service identity confirmation, firewall rules and installation privileges are a **pending gate** (Master §19 gate 10).
- **Date:** 2026-12-08
- **Requirements:** Master §4, §14, §15.2; Q47, Q56, Q60, Q62

## Decision

- **Hosting:** one Windows service, `ProsiriusNoc`, running the framework-dependent publish of `Prosirius.Noc.Web` on .NET 10 LTS. It uses `UseWindowsService()`, starts as **Automatic (Delayed Start)**, and needs no interactive logon. The ASP.NET Core Hosting Bundle is not required because there is no IIS: Kestrel serves HTTPS directly. The .NET 10 ASP.NET Core Runtime must be installed.
- **Identity:** the **virtual service account `NT SERVICE\ProsiriusNoc`**, which is least-privileged, has no password to manage, and is local only. It gets:
  - Read & execute on the install folder (default `C:\Program Files\Prosirius\NOC`).
  - Modify on the data folder (default `C:\ProgramData\Prosirius\NOC`: logs, Data Protection keys, state).
  - Read on `config\secrets.json`.
  - Read on the HTTPS certificate's private key.

  If PostgreSQL is on the same host, it uses its own service account. The application connects with a password login stored in `secrets.json`. The NOC service **depends on the local PostgreSQL service** (`sc config depend=`, `Install-NocService.ps1 -DatabaseServiceName`), so Windows starts the database first and stops it last. Without the dependency, a reboot stopped PostgreSQL under the NOC: its final audit write failed, and the next start reported an unclean stop.
- **Recovery** (configured with `sc.exe failure`): restart after 60 s, restart after 60 s, then restart after 5 min, with the failure counter reset daily. `failureflag 1` also triggers recovery when the process exits with an error code without crashing. On start, the run marker in `{DataDirectory}\state` reveals an unclean previous stop. That is audited as `service.recovered-after-interruption` and shown on System status. Administrator notification channels arrive in Phase 8.
- **HTTPS:** Kestrel binds the internal DNS name over HTTPS using a certificate from `LocalMachine\My` (selected by subject or thumbprint in `Kestrel:Endpoints:Https:Certificate`). **Start-up fails if no HTTPS endpoint is configured outside development.** HTTP is not silently enabled. The certificate source (internal PKI or another method) is decided at deployment.
- **Configuration:**
  - `appsettings.json` holds defaults only and no secrets.
  - `appsettings.Production.json` (from `deploy/windows/appsettings.Production.template.json`) is placed beside the executable and holds non-secret production values.
  - Secrets go in `{DataDirectory}\config\secrets.json` (ADR 0006).
  - The service's `ASPNETCORE_ENVIRONMENT=Production` is set in the service's registry `Environment` value. That value holds no secrets.
- **Migrations:** run explicitly before starting a new version: `Prosirius.Noc.Web.exe --migrate`. Migrations are not applied automatically at production start-up (`Database:ApplyMigrationsOnStartup=false`).
- **Scripts:** `deploy/windows/Install-NocService.ps1` and `Uninstall-NocService.ps1`. Both are idempotent, require elevation, and support `-WhatIf`. `deploy/windows/Test-NocConsoleSmoke.ps1` is a non-elevated smoke test of the published build.

## Consequences

- Installing, reconfiguring or removing the service requires an elevated administrator.
- **Installed on `PRO-UTELOGY-DEMO` on 2026-12-08:**
  - `/health/ready` returned 200 about 2–4 s after start.
  - After a forced kill, Windows restarted the service and it was ready 63 s later (60 s recovery delay plus start-up), with `service.recovered-after-interruption` audited.
  - It came back automatically after the Windows Update reboots on 2026-12-09.
  - HTTPS uses an **interim** self-signed certificate (`AllowInvalid=true`) until a CA-issued one is supplied.
- Updates (Phase 8) stop the service, back up, migrate, swap binaries, start the service and verify `/health/ready`, with rollback on failure (`docs/operations/update.md`).
