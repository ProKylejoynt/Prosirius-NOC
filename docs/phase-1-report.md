# Phase 1 completion report — Foundation

**Date:** 2026-12-08, follow-up 2026-12-09 (section 11) · **Scope:** Phase 1 only (Master §20.1). Utelogy and later phases have not been started.
**Repository state:** `git init` only. Nothing has been committed. All work is uncommitted, waiting for review.

## 1. Preflight findings

- When Phase 1 started, the repository held only the three requirement/prompt documents, `README.md` and `CLAUDE.md`. There was no code and no git history.
- **No blocking contradictions** between the Master Requirements and the prompts. `CLAUDE.md` ("do not invent API functionality or use simulated monitoring data as though it were live") agrees with Master §5.8 and §19.
- Environment:
  - .NET SDK 10.0.404, Node 26.14.0 / npm 11.21.3, and Microsoft Edge are available.
  - **PostgreSQL and Docker are not available.**
  - The session is **not elevated**.
  - The machine is the target host `PRO-UTELOGY-DEMO` (i7-12700, about 8 GB RAM). Its NetBIOS name is truncated to `PRO-UTELOGY-DEM`; the first version of this report wrongly said it was a different machine.

## 2. What was built

| Area | Delivered |
|---|---|
| Solution | Modular monolith with 8 production projects, 2 test projects and a load harness (ADR 0001). React + TypeScript UI served by the same process (ADR 0003). |
| Platform services | Serilog compact-JSON logs; correlation IDs (`X-Correlation-ID`); ProblemDetails errors; `/health/live` and `/health/ready`; validation; security headers and CSP; antiforgery for unsafe API calls; no CORS; start-up configuration validation. |
| Data | EF Core 10 model covering hierarchy, integrations, monitoring identity, alarms, users/roles/groups/assignments, dashboards and playlists, branding and settings, audit, job and health records, and report/backup/update placeholders. **Two migration streams** (SQLite dev/test, PostgreSQL production). |
| Identity | Entra ID (OIDC), DevelopmentTest (Development/Testing only, labelled) and NotConfigured (default) modes. Group → role mappings ∪ app-level roles. Conservative DB-stored permission matrix with hard limits (ADR 0005). |
| Authorisation | `perm:*` policies on every endpoint. Customer scope applied as EF global query filters plus a write guard, fail-closed. Out-of-scope IDs return 404. Self-escalation is blocked. |
| Administration | Manual Customer → Site → Room → Device screens (no wizard, no import); users, roles, customer assignments, group mappings, permission matrix; integration instances (cannot be enabled); write-only secrets; branding; default polling; playlist; audit viewer; system status. CSV hierarchy export with formula neutralisation, scoped and audited. |
| Dashboards | Enterprise dashboard with 9 widget kinds showing **Not configured** and no values; per-user layouts (add/remove/reorder/resize, persisted); dark NOC view with playlist rotation; colour-independent status cues. |
| Connectors | Contracts, capability manifests (all *Unverified*) and evidence registers for all five platforms. **No connector is implemented or shown as live.** |
| Windows | Service hosting; install/uninstall scripts (virtual account, delayed start, recovery actions, ACLs, protected `secrets.json`); unclean-stop detection and audit; console smoke test; production templates (ADR 0009). |
| Ops tooling | `scripts/validate.ps1`; load harness; documented SQLite baseline. |
| Docs | ADRs 0001–0009, traceability matrix, permission matrix, configuration, Entra ID, developer setup, deployment, operator guide, backup/recovery, update, troubleshooting, load testing, performance baseline, integration evidence registers. |

## 3. Key decisions

See `docs/adr/`. In summary:

- **.NET 10 LTS**, pinned and locked.
- **PostgreSQL provisionally selected** for production, with final confirmation gated on the documented target-host benchmark. SQLite is dev/test only and refused in production.
- Single process, SPA served by ASP.NET Core.
- Secrets encrypted with Data Protection + DPAPI (LocalMachine). Bootstrap secrets are accepted only from an ACL-protected `secrets.json`.
- In-process scheduling.
- Virtual service account with Windows recovery actions.

## 4. Commands run and results

`powershell -File scripts\validate.ps1 -E2E -ServiceSmoke` ran on 2026-12-08: **all 17 checks pass** (exit code 0).

| Check | Result |
|---|---|
| `dotnet tool restore`; `dotnet restore --locked-mode` | Pass |
| `dotnet format --verify-no-changes` | Pass. The first run failed on line endings; the repo was standardised on LF (`.editorconfig`, `.gitattributes`) and `dotnet format` was applied. |
| `dotnet build -c Release` (analyzers latest-recommended, warnings as errors) | Pass, 0 warnings |
| `dotnet test --solution Prosirius.Noc.slnx -c Release` | Pass: **159/159** |
| `dotnet list package --vulnerable --include-transitive` | Pass: no vulnerable packages |
| `npm ci`; typecheck; ESLint (`--max-warnings 0`); Prettier check | Pass |
| Vitest | Pass: **17/17** |
| `npm run build` (into `wwwroot`) | Pass |
| `npm audit --audit-level=high` | Pass: 0 vulnerabilities |
| Playwright end-to-end (Edge, real host) | Pass: **6/6** |
| Secret pattern scan | Pass: 97 files. Four deliberately fake values in tests are marked `secret-scan: allow`. The first run also exposed a script bug where findings still reported Pass; that is fixed. |
| Release publish + Windows service console smoke test | Pass: **9/9** |

Additional runs:

| Command | Result |
|---|---|
| `deploy\windows\Test-NocConsoleSmoke.ps1 -PublishPath artifacts\publish` (Release) | **9/9 Pass**: production refuses SQLite/HTTP; refusal written to `startup-errors.log`; `--migrate` exit 0; live/ready 200; NotConfigured sign-in mode; 401 without a session; run marker written; restart after forced kill detected and logged. |
| `Install-NocService.ps1 -WhatIf`, `Uninstall-NocService.ps1 -WhatIf` | Dry runs listed the expected operations. Without `-WhatIf`, install correctly **refuses without elevation**. |
| Load harness, 1,000 devices / 10 users / 60 s (SQLite, Release) | 2,349 requests, **0 errors**, p95 10.6 ms (device update p95 161 ms), working set ≤ 213 MB. |
| Load harness, 5,000 devices / 20 users / 120 s (SQLite, Release) | 9,349 requests, **0 errors**, p95 10.8 ms, p99 17.8 ms (device update p95 163 ms / p99 311 ms), working set ≤ 204 MB, CPU 1.7 % of host. |

## 5. Tests

- **.NET:** 159 tests (unit: monitoring rules, identity/settings, redaction/CSV; integration on a real host: hierarchy CRUD, customer isolation, role authorisation, dashboard/security, start-up/Entra validation, migrations for both providers).
- **Web:** 17 Vitest tests and 6 Playwright end-to-end tests (Edge, real host and database).
- A mutation check during development (breaking the scope filter) made 16 tests fail, which confirms the isolation tests detect regressions.

## 6. Security notes

- Nothing secret is committed. `.gitignore` excludes `secrets.json`, `*.pfx`/`*.pem`/`*.key`, databases, logs and `.env`. The secret pattern scan passes.
- Secrets: write-only API, encrypted at rest, never in responses, audit or logs (tested). Bootstrap secrets are refused unless they come from the protected file. **This was hardened during Phase 1** after finding that machine and service environment variables are readable by ordinary local users.
- Every privileged permission (integrations/secrets management, remote actions, tickets, backups, updates) is **ungranted by default**, and there is no default cross-customer access.
- Start-up configuration errors are written to `logs\startup-errors.log` (settings names only, no values), so a failed service start is diagnosable.
- **Open:** HTTPS on the target host uses an **interim** self-signed certificate (section 11). A CA-issued certificate is still needed (gate 10). Production refuses to start without HTTPS.

## 7. Performance observations

`docs/operations/performance-baseline.md`: reads are flat at about 10 ms p95 from 1,000 to 5,000 devices, and the process uses about 200 MB. SQLite's single writer already causes 160–310 ms tail latency on writes at about 4 writes/s, which supports ADR 0004's choice against SQLite for production. **PostgreSQL 17 on the target host (follow-up, ADR 0004 Results):** 23,257 requests at 20 users / 5,000 devices over 300 s with 0 errors, p95 12.0 ms (dashboard 13.3 ms), device-update p95 13.8 ms. Service + database peaked at 277 MB private; `pg_dump`/`pg_restore` took 0.23 s / 0.26 s, verified. **Host free memory was 0.6–1.2 GB, below the proposed 2 GB threshold**, because of other software on the host, not the NOC.

## 8. Unresolved dependencies (Master §19)

| Gate | Needed from Prosirius | Effect now |
|---|---|---|
| 1–6 | Vendor API documentation and test credentials (Utelogy, XiO, YMCS, MAXHUB, Zoho Desk) | Connectors not implemented; *Not configured* everywhere |
| 7 | Entra tenant, registration, groups | **Closed:** registration with certificate credential, `PRO_NOC_SG` → SystemAdministrator, and a working Microsoft sign-in (Prosirius, 2026-12-09) |
| 8 | Approval of the permission matrix | **Closed:** approved 2026-12-08 |
| 9 | PostgreSQL benchmark | **Closed:** ADR 0004 accepted 2026-12-09; 16 GB upgrade planned |
| 10 | DNS record for `noc.prosirius.local`, CA-issued certificate, firewall rule | Service **installed** with an interim self-signed certificate; name not yet in DNS |
| 11–13 | Backup destinations, report retention and branding assets, source API quotas | Phase 7–8 work |

## 9. Manual checks for the reviewer

1. Run `scripts\validate.ps1 -E2E -ServiceSmoke`. Expect all checks to pass.
2. Run `dotnet run --project src\Prosirius.Noc.Web`, open `http://localhost:5080`, and sign in as each development persona:
   - create a customer, site, room and device;
   - confirm read-only and customer personas cannot administer;
   - confirm the dashboard says *Not configured*;
   - customise and reset the layout;
   - open `/noc`.
3. **Elevated, on a non-production machine:**
   - `Install-NocService.ps1 -SourcePath artifacts\publish`;
   - add `appsettings.Production.json` (HTTPS) and `secrets.json`;
   - run `--migrate`, then start the service;
   - kill the process and confirm Windows restarts it and Audit shows `service.recovered-after-interruption`;
   - uninstall.
4. Review and approve or amend the permission matrix.
5. Review the ADR 0004 Results and approve or amend the thresholds.
6. Sign in at `https://noc.prosirius.local` as `noc-admin` (needs DNS or a hosts entry; expect a certificate warning while the interim certificate is in place). After assigning and mapping an Entra group, sign in with Microsoft.

## 10. Acceptance criteria

| # | Acceptance criterion (Phase 1 gate) | Status | Evidence |
|---|---|---|---|
| 1 | Clean restore/install and production build | **Pass** | validate.ps1: locked restore, `npm ci`, Release build, publish |
| 2 | All automated checks pass | **Pass** | 17/17 validation checks (re-run 2026-12-09): 183 .NET, 17 Vitest, 7 E2E, 9 smoke, format, lint, analyzers, dependency and secret scans |
| 3 | App starts with no secrets committed and shows a truthful not-configured state | **Pass** | Secret scan; `.gitignore`; smoke test (NotConfigured sign-in); E2E and IT dashboard tests (null values, *Not configured*) |
| 4 | Manual hierarchy management works | **Pass** | IT `HierarchyTests`; E2E creates customer → site → room → device through individual screens |
| 5 | Server-side customer isolation demonstrated by tests | **Pass** | IT `CustomerIsolationTests` (direct IDs, commands, export, search, audit, dashboard totals), fail-closed filter test, mutation check |
| 6 | Database ADR and benchmark plan complete | **Pass** | ADR 0004 accepted 2026-12-09 (thresholds approved). All met except host free memory (0.6–1.2 GB vs ≥ 2 GB), which is addressed by a planned 16 GB upgrade |
| 7 | Windows service install approach documented, with at least a non-production smoke test | **Pass** | Installed on `PRO-UTELOGY-DEMO` (ADR 0009). Ready 63 s after a forced kill, with the recovery audited; auto-start after the Windows Update reboots; smoke 9/9 |
| 8 | No external connector represented as live | **Pass** | All manifests *Unverified*; enabling refused (IT); UI *Not configured* (E2E) |
| 9 | Entra ID authentication with configuration validation | **Pass** (live Microsoft sign-in confirmed by Prosirius 2026-12-09) | IT `StartupValidatorTests`, `EntraConfigurationTests`, `EntraAuthenticationConfigurationTests`, `EntraWithLocalAccountsTests`; live code + PKCE challenge to the Prosirius tenant |
| 10 | Conservative permission matrix documented as requiring approval | **Pass** (approved 2026-12-08) | `docs/security/permission-matrix.md`, UT defaults test |
| 11 | Dashboard empty states, layout persistence, dark NOC shell and playlist model | **Pass** | IT layout tests, FE tests, E2E layout + NOC rotation |
| 12 | Audit events for security/configuration changes | **Pass** | Audit written for sign-in, denials, hierarchy, access, integration, secrets, settings, layouts, service lifecycle; asserted in IT |
| 13 | Load harness and baseline for 10–20 users and 1,000–5,000 records | **Pass** (SQLite and PostgreSQL on the target host) | `performance-baseline.md`, ADR 0004 Results |
| 14 | ADRs (topology, versions, frontend hosting, database, auth, secrets, connectors, scheduling, Windows) and traceability | **Pass** | `docs/adr/0001`–`0010`, `docs/traceability.md` |

**Overall:** Phase 1 is complete and deployed on the target host. What remains depends on Prosirius decisions:
- upgrade the host to 16 GB RAM and re-measure free memory (ADR 0004, accepted 2026-12-09);
- add the DNS record, a CA-issued certificate and the firewall rule (a hosts-file entry is in place for testing).

No Phase 2 (Utelogy) work has been started.

## 11. Follow-up (2026-12-08 to 2026-12-09): deployment on `PRO-UTELOGY-DEMO`

Requested after the first report: use the host's PostgreSQL, install the service (now elevated), add local accounts and Microsoft sign-in. The permission matrix was approved.

| Item | Result |
|---|---|
| **Local accounts (ADR 0010, requirement change)** | PBKDF2-SHA256 (600k iterations), lockout, per-IP rate limit, forced change of temporary passwords, security stamp, audited admin screens. `--create-local-admin` console command. Administrator `noc-admin` created (System Administrator). |
| **PostgreSQL** | The `postgres` password was unknown, so it was reset by the operator through a temporary localhost-only `trust` rule. `pg_hba.conf` was restored byte-for-byte and verified scram-only. `New-NocDatabase.ps1` created `noc_app` (generated password, never displayed) and the `noc` / `noc_bench` databases. Both migrated. |
| **ADR 0004 benchmark** | Run as planned on installer-default PostgreSQL settings (section 7). The thresholds are still for approval. |
| **Windows service** | Installed with the interim self-signed certificate for `noc.prosirius.local`. HTTPS ready in 2–4 s; host filtering rejects other names (400). Recovery verified (63 s, audited). Came back automatically after two Windows Update reboots. |
| **Microsoft sign-in** | `New-NocEntraApp.ps1` run by the operator: single-tenant **Prosirius NOC** registration (client `7467cb5f-…`), certificate credential, assignment required, no group yet. The live challenge uses the authorization-code flow + PKCE. |

**Defects found during deployment and fixed (with tests where the code allows):**
1. **Install and database scripts left `secrets.json` with an empty ACL.** `icacls /inheritance:r /grant:r (OI)(CI)… /T` applies the folder's inheritance flags to files, where they do not apply. Fixed in both scripts: protect the folder, then reset the files to inherit. Verified on redeploy.
2. **A reboot stopped PostgreSQL before the NOC**, so the final audit write failed and the next start reported a false unclean stop. The service now depends on `postgresql-x64-17` (`-DatabaseServiceName`).
3. **The Entra script looked for the certificate key in the wrong folder** (CryptoAPI vs CNG key store). Fixed: CNG provider, both folders searched, and the certificate is removed if the registration is not created.
4. **Microsoft sign-in requested the implicit `id_token` flow**, which the registration (correctly) does not allow, so every sign-in would have failed. Switched to the authorization-code flow + PKCE, redeemed with the certificate (`EntraAuthenticationConfigurationTests`).
5. **Local-account sessions were anonymous when `Mode=Entra`**, because OpenIdConnect was the default scheme. The cookie is now the default; unauthenticated API calls return 401 without contacting Entra (`EntraWithLocalAccountsTests`, which failed before the fix).
6. The secret scan flagged ordinary code (`MustChangePassword = false`). The connection-string rule now matches only `Password=value` / `Pwd=value`.

**Open items for Prosirius:**
- **Entra group:** `PRO_NOC_SG` is assigned and mapped to SystemAdministrator (2026-12-09, audited). The first Microsoft sign-in was confirmed working by Prosirius the same day.
- **DNS and firewall:** create the DNS record `noc.prosirius.local` → this host, and the TCP 443 firewall rule. A hosts-file entry was added and tested on 2026-12-09.
- **Certificate:** replace the interim certificate with a CA-issued one and set `AllowInvalid=false`.
- **PostgreSQL listening:** set `listen_addresses = 'localhost'` (currently `*`; `pg_hba.conf` already admits only loopback). Optionally apply the ADR 0004 tuning.
- **ADR 0004:** accepted 2026-12-09 with thresholds approved. Upgrade the host to 16 GB RAM and re-measure free memory.
- **Windows Update:** maintenance hours were set by Prosirius on 2026-12-09.
- **Benchmark database:** `noc_bench` was dropped on 2026-12-09 (approved), and its connection string removed from `secrets.json`.

