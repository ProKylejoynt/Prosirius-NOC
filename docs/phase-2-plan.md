# Phase 2 plan — Utelogy U-Manage connector

- **Status:** Proposed, 2026-12-09
- **Evidence:** `docs/integrations/utelogy.md` (UG guide 21 June 2023 + SW Swagger 2.0 v1), including Prosirius decisions
- **Scope source:** Phased prompt "Phase 2 — Utelogy Cloud integration and live monitoring"

## What the evidence allows

| Capability (Master §10.1) | Manifest declaration | Basis |
|---|---|---|
| Active faults | **Supported** | `GET /api/alert/list/active`, AlertDocument (SW) |
| Device health | **Supported, derived** | Worst active-alert severity per asset; Unknown when room `ClmService.IsReporting=false` (Prosirius decision) |
| Room AV status | **Supported, derived** (pending D3) | `/api/room/list` Packet → RoomDocument, `ClmService` |
| Device availability (online/offline) | **Unsupported** | No such field in UG or SW |
| Historical availability | Unsupported at source → **local 90-day fallback** from derived status changes | — |
| Alarm history | **Supported** | `GET /api/alert/list?occurredFrom&occurredTo` (UTC, ISO) |
| Firmware, configuration, diagnostics, network, site connectivity | **Unsupported** | Not in SW |
| Performance trends | **Unverified** | `Metrics[]` keys not documented; revisit after live discovery |
| Source links | **None** (`SupportsSourceLinks=false`) | No documented link format |
| Remote action | **Acknowledge alert** | `GET /api/alert/{id}/acknowledge` → Packet |
| Minimum polling | 300 s floor (default 5 min), one call at a time per account | No published limits; `RateLimitExceeded` exists |

## Work plan

1. **Pre-check.** Re-run `scripts/validate.ps1` to confirm Phase 1 still passes, before editing.
2. **Contract additions** (`Connectors.Abstractions`, no breaking change):
   - optional `IAlarmHistorySource` and `ISourceActionExecutor` interfaces;
   - richer `ObservedAlarm`: source severity, state, occurred/cleared, acknowledged;
   - `DiscoveredRoom`.
3. **Domain and migrations** (PostgreSQL + SQLite):
   - `DiscoveryRun` / `DiscoveryChange` for reviewed discovery: additions, updates, removals, applied only on approval, never merged across platforms;
   - `MonitoringRecord` source attributes (administrator-selected fields only);
   - `AvailabilitySample`, 90-day retention;
   - alarm acknowledgement fields.
4. **`Prosirius.Noc.Connectors.Utelogy`** project:
   - typed `HttpClient`, https-only base URL (default `https://portal.utelogy.com`), `Authorization: Basic` header (D1);
   - per-call timeout, bounded exponential retry with jitter, back-off on HTTP 429 or `RateLimitExceeded`, 401/403 → Disconnected with no retry;
   - tolerant parsing of array or single object (D2) and Packet `Content` (D3); anything unrecognised becomes a "malformed payload" error, never invented fields;
   - documented severity mapping (`Critical`/`Error` → Critical, `Warning` → Warning, `Ok` → Information);
   - redacted logging: no key, `UserAuthKey`, `MAC` or raw payloads.
5. **Polling engine** in `MonitoringSchedulerService`:
   - one job per enabled instance, bounded concurrency, jitter, overlap lock;
   - precedence device > customer > platform > default;
   - idempotent upsert by `SourceIdentity`; alarm dedup key; cleared alarms close;
   - `JobExecution` records; failure marks only that instance Disconnected and its records Unknown.
6. **Administration API + UI** (server-side permission and customer scoping on every call):
   - store the API key as a secret (write-only);
   - connection test;
   - map instance → customer (one key per customer) with verification;
   - discovery review screen;
   - field selection from verified fields;
   - polling overrides; enable/disable.
7. **Monitoring UX:**
   - dashboard counts from current records only (stale → Unknown, excluded from totals);
   - integration-disconnected banner;
   - provenance and last successful sync on each record;
   - Utelogy alarm list with original severity;
   - **Acknowledge** button only with `RemoteActionsExecute` (granted to no role by default), with confirmation and audit.
8. **Operations:**
   - connector metrics on the System status page, health check, error visibility;
   - runbook `docs/operations/utelogy.md` covering the API key, rotation, troubleshooting and disabling.
9. **Tests:**
   - contract tests from redacted SW-shaped fixtures (test project only);
   - auth failure, rate limit, timeout, malformed payload, partial/empty list, duplicates, deletions (tombstone via reviewed removal), recovery after outage;
   - severity mapping and identity; customer scoping; scheduler precedence; stale-state dashboard;
   - **load test:** 1,000 and 5,000 assets against a local stub HTTP server (test harness only), measuring CPU, memory and DB impact on this host.
10. **Live smoke test:** runs only after you enter an API key for a sanctioned account in the admin UI. Until then the live acceptance items are reported **Blocked**.
11. **Phase 2 report:** `docs/phase-2-report.md`, then stop.

## Items that stay open until live access

- D1–D4 in the evidence register (auth header variant, array vs object, Packet content, `Ok` alerts).
- Real metric keys (performance trends), and actual rate limits.
