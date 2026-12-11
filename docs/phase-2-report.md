# Phase 2 completion report: Utelogy connector

**Date:** 2026-12-09 · **Scope:** Phase 2 only (Master §20.2), as planned in `docs/phase-2-plan.md`. Phase 3 has not been started.
**Repository state:**
- Branch `phase-2-utelogy` (commits `8ae8bce`, `f330cfa`), not yet merged to `main`.
- Vendor documents are in the git-ignored folder `docs/integrations/vendor/`.
- Deployed to `PRO-UTELOGY-DEMO` on 2026-12-09 (build `f330cfa`).

**Headline:** the Utelogy connector is implemented from the supplied documentation and tested against a synthetic fake. On **2026-12-11** it ran live against three real customer accounts and passed every check. One finding (an active alert not tied to a discovered asset or room was skipped) was fixed the same day and confirmed live on the Capitec instance (section 8). The connector is marked **Live verified**. D4 (`Ok` severity) and a test Acknowledge remain unchecked. Nothing in the product shows simulated data as live.

## 1. Preflight

- Phase 1 validation was re-run before any edits. All checks passed.
- Evidence came from two sources:
  - the *U-Manage API Integration Guide* (21 June 2023, UG);
  - the Swagger 2.0 definition `Utelogy.Rest.Gateway.Portal` v1 (SW, SHA-256 prefix `6dc4bae40bad2f11`).
- Both are recorded in `docs/integrations/utelogy.md`, with four open discrepancies (D1–D4) to confirm live.
- Decisions taken by Prosirius during planning:
  - one API key per customer;
  - Error → Critical;
  - device status = active alerts plus room reporting;
  - Acknowledge allowed, gated behind a permission.

## 2. What was built

| Area | Delivered |
|---|---|
| Contracts | Settings validation; tenant and device discovery (with warning counts); polling with open-alarm tracking; optional `IAlarmHistorySource` and `ISourceActionExecutor`; transient/permanent `ConnectorException`. Manifest carries documented fields, severity rules and actions, each with evidence (ADR 0007 amendment). |
| Domain + migrations | `LiveState.Critical`; record kind, parent, selected attributes and retirement; alarm cleared reason and source acknowledgement; `StateChange` (90-day fallback history); `DiscoveryRun`/`DiscoveryChange`. Migration `UtelogyConnector` for SQLite and PostgreSQL. |
| `Prosirius.Noc.Connectors.Utelogy` | HTTPS-only base URL (default `https://portal.utelogy.com`); `Authorization: Basic` key header; 30 s timeout; 3 bounded attempts with backoff; 429/`RateLimitExceeded` honouring `Retry-After` (≤ 60 s); 401/403 not retried; 64 MB response cap. Parses an array, a single object or a Packet; anything unrecognised is a *malformed payload* error, never guessed. Foreign-account and duplicate items are skipped and counted. Status is derived (no online/offline field exists). Severity is mapped with the original kept. Acknowledge is never retried and rejects unsafe IDs. No source links (no documented format). |
| Polling | `MonitoringSchedulerService` + `PollingService`: 30 s tick, at most 2 concurrent polls, per-instance overlap lock, jitter, backoff capped at 30 min, interrupted jobs closed at start-up, `JobExecution` per run (ADR 0008). Each poll is an idempotent upsert, raises/clears/reopens alarms, resolves alarms that left the active list from alert history, and records state changes. A failure marks only that instance Disconnected and its records Unknown. |
| Discovery | Reviewed: runs propose Add/Update/Remove. Only approved changes apply; a removal retires the record and clears its alarms. Polling never creates records. No cross-platform merging. |
| Admin API + UI | **Secrets** page (write-only); integration instance page (settings, documented-field selection, credential reference, polling interval, enable); connection test; account discovery and mapping to one customer; verification; discovery review with per-change approval; mapping and device polling overrides; recent polls. |
| Monitoring UI | **Devices** list and detail (state, freshness, provenance, selected attributes, fallback history, live source alarm history ≤ 31 days); **Alarms** list (mapped and original severity, cleared reason, source acknowledgement); **Acknowledge** with confirmation, shown only when the server says it is allowed. |
| Dashboard | Critical tile; counts only from current records of healthy instances; **disconnected banner** on the dashboard and NOC view; links to devices and alarms. |
| Operations | System page: per-instance poll statistics and running polls. Runbook `docs/operations/utelogy.md`. Polling load section in `performance-baseline.md`. |
| Docs | ADR 0007 and 0008 amended; traceability and permission matrix notes updated; evidence register completed. |

## 3. Deviations from the plan

- **`AvailabilitySample` became `StateChange`.** Fallback history stores state *changes* (90 days), not periodic samples. Utelogy has no availability measurement to sample, and repeating the derived state every 5 minutes would add rows without adding information.
- **Rooms are discovered devices** with kind `room`, not a separate `DiscoveredRoom` type. They become monitoring records, and assets reference them as parent.
- **The load test uses an in-process fake** (`HttpMessageHandler`) instead of a local stub HTTP server. It covers the same connector code apart from the socket layer. Real network time is measured at live acceptance.
- **Connector health is not part of `/health/ready`.** It is shown on the instance page, the System page, the dashboard banner and the platform-connectivity widget. A vendor outage does not mark the NOC service itself unready.

## 4. Commands run and results

| Command | Result |
|---|---|
| `scripts/validate.ps1` (before edits) | All checks passed |
| `scripts/validate.ps1 -E2E` (final) | **All 15 checks passed:** restore (locked), format, Release build with analyzers as errors, tests, vulnerable-package scan, `npm ci`, typecheck, lint, format, web tests, production build, `npm audit`, Playwright, secret scan |
| `dotnet test` (solution, Release) | **241 total: 240 passed, 1 skipped** (the opt-in load test) |
| `npm test` | **20 passed** |
| Playwright smoke (Edge) | **9 passed** |
| `NOC_POLLING_LOAD=1000,5000` load test | Passed (results in section 6) |

Issues found during validation and fixed:
- conflict responses lost their explanation in the UI (the client now shows `detail`);
- duplicate source items would have produced duplicate discovery proposals (now skipped and counted);
- the runbook named a warning key wrongly;
- an `IMPORTS` ordering error.

## 5. Tests added

- **UT `UtelogyConnectorTests` (31 cases) and `UtelogySettingsTests`:**
  - manifest evidence;
  - severity mapping, with no guessing;
  - Basic header only, so the key is never in the URL;
  - connection test success, 401 and missing key;
  - tenant and device discovery;
  - foreign-account filtering;
  - status derivation, including reporting and non-reporting rooms;
  - unrecognised, unattributed and unmapped-severity items;
  - alarm resolution from history (acknowledged, cleared, vanished) and the exact history window;
  - a single object vs an array;
  - an unrecognised room payload;
  - duplicates and an empty account;
  - authentication (HTTP and Packet);
  - 429 retry then success, persistent 429, 5xx retry;
  - timeouts, cancellation, malformed JSON, unrecognised shapes, oversized responses;
  - Acknowledge: once, never retried, unsafe IDs refused, unknown action refused;
  - alarm history;
  - no source link;
  - base URL and settings rules.
- **UT `PollingScheduleTests`:** interval precedence, minimum floor, backoff.
- **IT `UtelogyIntegrationTests`:** the full flow through the real API, covering:
  - the write-only secret;
  - invalid settings refused;
  - connection test;
  - account discovery;
  - unverified mapping ignored;
  - reviewed discovery with partial approval;
  - selected attributes only;
  - enable and poll;
  - dashboard counts;
  - an idempotent repeat poll;
  - customer scoping on lists and direct lookup;
  - Acknowledge forbidden without the permission, then allowed and audited;
  - acknowledged alarm kept open;
  - source clear;
  - outage, giving Disconnected, Unknown, Unavailable totals and the banner state;
  - recovery;
  - fallback and source history;
  - removal proposed then retired;
  - the key absent from all responses and audit.

  A second test checks that unverified mappings cause no calls and that the 300 s minimum is enforced.
- **IT `UtelogyPollingLoadTests`:** opt-in load measurement.
- **FE:** critical tile, disconnected banner, conflict detail.
- **E2E:**
  - monitoring empty states and connector status;
  - with permission granted, an instance is configured with no key: enabling is refused, a non-HTTPS URL is refused, account discovery reports the missing key, and nothing is contacted.
- Existing tests were updated because Utelogy is now implemented: its instances start Disabled and cannot be enabled without a credential.

All fixtures are synthetic, labelled TEST and live only in test projects (`tests/Shared/UtelogyFake.cs`).

## 6. Performance (target host, SQLite)

| Assets | Steady poll (median) | CPU per poll | Heap | DB |
|---|---|---|---|---|
| 1,000 | 0.24 s | 0.23 s | 25 MB | 2.1 MB |
| 5,000 | 0.49 s | 0.73 s | 38 MB | 8.9 MB |

At the 300 s minimum interval, polling 5,000 assets uses about 0.25 % of one core. Details and limits are in `performance-baseline.md`. **Not measured:**
- polling on PostgreSQL;
- the response time and size of the real portal.

## 7. Security notes

- **The key is stored only as a Data Protection-encrypted secret and read only when a call is made.** It is sent only in the `Authorization` header. It never appears in URLs, logs, audit records, API responses or test fixtures; tests assert this.
- **Privileged permissions are still granted to no role by default:** `IntegrationsManage`, `SecretsManage` and `RemoteActionsExecute`. A System Administrator must grant them deliberately, and the grant is audited.
- **Acknowledge** re-checks permission and customer scope on the server, requires the alarm to be active and the instance enabled, audits success and failure, and is never retried.
- **Customer scope** comes from the database query filters on records, alarms and history. Background polls run in an explicit, audited system scope.
- **The base URL must be HTTPS** with no credentials, path or query. Loopback HTTP is allowed only by an option that tests use.

## 8. Live acceptance: **Passed** (2026-12-11, after one finding was fixed)

Prosirius stored the API keys on the Secrets page and set up three instances on 2026-12-09, following `docs/operations/utelogy.md`. Evidence comes from the service log (2026-12-09 13:27Z to 2026-12-11 06:02Z) and from checks Prosirius made in the NOC and U-Manage portals.

| Instance (ID suffix) | Records per poll (assets + rooms) | Polls | Median / p95 / max poll | Alarms opened / cleared after the first full poll |
|---|---|---|---|---|
| `…a9ca` | 117 | 444 | 1.6 s / 2.0 s / 5.3 s | 4 / 3 |
| `…f0cf` | 72 | 442 | 0.2 s / 0.7 s / 4.0 s | 2 / 2 |
| `…b845` | 814 | 442 | 1.9 s / 2.4 s / 4.1 s | 373 on the first full poll, then 6 / 6 |

| Check | Result |
|---|---|
| D1 auth header | **Passed.** No authentication failure in about 1,330 polls |
| D2/D3 list and room payloads | **Passed.** No malformed-payload failures; no `unrecognised-items`, `room-list-unrecognised` or `duplicate-items` warnings (Prosirius, instance pages). One `alerts-without-known-asset-or-room` warning: see the finding below (fixed) |
| D4 `Ok` severity | **Not checked.** Low impact; see the evidence register |
| Counts match the portal (assets, rooms, active alerts) | **Passed** (Prosirius) |
| A clear propagates | **Passed.** Alarms opened and later cleared on all three instances (log). Not cross-checked alert by alert in the portal |
| Failed polls | None logged. The host restarted uncleanly at 2026-12-09 15:13Z, and polling resumed by itself |
| Test Acknowledge (optional) | Not done |
| Rate limits, metric keys | Still undocumented; none hit |

**Finding (fixed):** the Capitec instance is **Degraded** with `Skipped: 1 alerts-without-known-asset-or-room` (Prosirius screenshot, 2026-12-11 08:13). The skipped alert is a tether-connection Error in U-Manage. It does **not** appear as an alarm in NOC, because the connector attaches alarms only to a discovered asset or room and drops anything else with a counted warning. An active Utelogy fault missing from NOC is a monitoring gap, so this finding must be resolved before the connector is marked live-verified.

**Fix (2026-12-11):** Prosirius confirmed these alerts must be visible to NOC engineers. Every active alert is now shown: on its asset, else its room, else a per-account record proposed by discovery, with Utelogy's target type and description added to the alarm text (rule in the evidence register's Prosirius decisions). Unit and integration tests cover a server target, an asset missing from the asset list, unknown asset and room, and discovery of the account record. **Confirmed live (2026-12-11):** after deployment Prosirius approved the Capitec account record. The next poll (06:34Z) opened 1 alarm and Prosirius saw the tether alert on the Alarms page. The other instances show "1 awaiting discovery review" until their account records are approved.

The manifest status (`UtelogyManifest`) was changed to **Live verified** on 2026-12-11 and redeployed. The status is synced to the database at start-up, so no migration was needed.

## 9. Manual checks for the reviewer

- Read `docs/integrations/utelogy.md` (evidence and decisions) and `docs/operations/utelogy.md` (setup).
- Review the UI wording on the Integrations, instance, Secrets, Devices and Alarms pages.
- Confirm that nothing claims to be live before acceptance passes.
- Decide whether to commit Phase 2 on this branch or on a new one.

## 10. Acceptance criteria (Master §20.2)

| Criterion | Status |
|---|---|
| Connector built only from documented API behaviour; evidence recorded | Done |
| Secure credential handling | Done |
| Connection test, account discovery, customer mapping with verification | Done |
| Reviewed device discovery; no cross-platform merging | Done |
| Scheduled polling with limits, retries, isolation and idempotency | Done |
| Alarms with severity mapping and original values; dedup; clear/reopen | Done |
| Stale/disconnected data never shown as current | Done |
| Customer scoping on every query, command and job | Done (IT) |
| Remote action gated and audited | Done (IT) |
| Load at 1,000 and 5,000 devices | Done (synthetic, SQLite); PostgreSQL and real network not measured |
| Live data from a real Utelogy account | **Done** (2026-12-11, three accounts; section 8) |

**Phase 2 stops here.** Phase 3 will not start without your instruction.
