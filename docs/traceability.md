# Requirements traceability matrix

Maps `Prosirius_NOC_Master_Requirements.md` to implementation and tests. **Status:** Done (Phase 1 scope delivered and tested) · Partial (Phase 1 part delivered; the rest is in a later phase) · Blocked (waiting on an external gate) · Later (scheduled phase).

Test locations: `UT` = `tests/Prosirius.Noc.UnitTests`, `IT` = `tests/Prosirius.Noc.IntegrationTests`, `FE` = `web/src/**/*.test.ts(x)`, `E2E` = `web/e2e/smoke.spec.ts`, `SMOKE` = `deploy/windows/Test-NocConsoleSmoke.ps1`.

| Master § | Requirement | Implementation | Tests / evidence | Status |
|---|---|---|---|---|
| §4 | Windows 11 host, 8 GB, 10–20 users, 1,000–5,000 devices | ADR 0001, ADR 0009; load harness | `docs/operations/performance-baseline.md` (SQLite and PostgreSQL 17, target host); ADR 0004 Results | Partial: load thresholds met on PostgreSQL. Host free memory below the 2 GB threshold because of other resident software (ADR 0004); polling load in Phase 2+ |
| §4, Q7 | 5-minute default polling, overrides by platform/customer/device within API limits | `PollingIntervalResolver`, `AppSettingKeys.DefaultPollingIntervalSeconds`, Settings page | UT `MonitoringRulesTests` | Partial: overrides UI arrives with connectors |
| §5.1 | Modular monolith | Projects per ADR 0001 | Build | Done |
| §5.2 | Supported LTS versions, recorded and locked | ADR 0002, `global.json`, CPM + lock files, exact npm versions | `scripts/validate.ps1` (locked restore, `npm ci`) | Done |
| §5.3 | Database ADR; no silent SQLite | ADR 0004; `StartupValidator` refuses SQLite in production | IT `StartupValidatorTests`, IT `MigrationTests` (both providers), SMOKE | Done: PostgreSQL accepted 2026-12-09 (thresholds approved; free-memory shortfall addressed by a planned 16 GB upgrade, to be re-measured) |
| §5.4 | One deployable web app | ADR 0003 (SPA served by ASP.NET Core) | E2E, SMOKE | Done |
| §5.5–5.6 | Connector isolation; capability-driven UI | ADR 0007, `IMonitoringConnector`, `ConnectorManifest` | IT `DashboardAndSecurityTests` (cannot enable unimplemented types) | Done (contracts) |
| §5.7 | Data ownership separation | ADR 0001; separate tables for secrets, audit, monitoring, config | IT | Done |
| §5.8 | No silent simulation | Dashboard `NotConfigured` with null values; no seed monitoring data; dev personas labelled | IT dashboard tests, E2E "not-configured", FE `dashboard.test.tsx` | Done |
| §5.9 | No secret leakage | ADR 0006, write-only secrets API, redaction, protected `secrets.json` rule | IT secret tests, UT `SecurityUtilityTests`, IT `StartupValidatorTests`, validate.ps1 secret scan | Done |
| §5.10 | Observability | Serilog JSON, correlation IDs, health endpoints, audit, scheduler heartbeat, System page | IT correlation/health tests, SMOKE | Done (Phase 1 scope) |
| §7 | Data model entities | `Domain/*`, EF configurations, InitialFoundation migrations | IT `MigrationTests` | Partial: alarm occurrence, tickets, report runs and the like are placeholders or later phases |
| §7.1 | Source identity; never merge by name/serial/IP/model | `SourceIdentity`, unique index, no serial/name uniqueness | UT `MonitoringRulesTests`, IT `MigrationTests` (uniqueness) | Done |
| §7.2 | Source history preferred, 90-day fallback, provenance | `MetricProvenance` in reporting abstractions | — | Later (Phases 2, 7) |
| §8.1 | Entra ID; groups → roles + app assignments; backend enforcement | ADR 0005, `NocAuthentication`, `AccessResolver` | IT `StartupValidatorTests`/`EntraConfigurationTests`, IT `RoleAuthorizationTests` | Done: app registration created in the Prosirius tenant 2026-12-09 (authorization-code flow + PKCE, certificate credential, assignment required). Group `PRO_NOC_SG` assigned and mapped to SystemAdministrator 2026-12-09; first Microsoft sign-in confirmed by Prosirius the same day. IT `EntraAuthenticationConfigurationTests` |
| §8.1 (ADR 0010) | Local username/password accounts (requirement change) | ADR 0010, `LocalAccountService`, `PasswordHashing`, `--create-local-admin` | IT `LocalAccountTests`, IT `EntraWithLocalAccountsTests`, UT `PasswordHashingTests`, E2E local sign-in | Done; `noc-admin` created on the target host |
| §8.2 | Six fixed roles; conservative matrix (approved 2026-12-08) | `RoleCatalog`, `docs/security/permission-matrix.md` | UT `IdentityAndSettingsTests`, IT `RoleAuthorizationTests` | Done; approved |
| §8.3 | Customer scoping on every query/command/export/lookup/background op | Query filters, SaveChanges guard, system scope for jobs | IT `CustomerIsolationTests` (direct IDs, commands, export, search, audit, dashboard totals), IT fail-closed filter test | Done |
| §9 | Manual hierarchy admin, no wizard, no CSV import; manual devices | Hierarchy API + screens | IT `HierarchyTests`, E2E hierarchy creation | Done |
| §9 | Discovery with reviewable changes | — | — | Later (Phase 2+) |
| §10.1 | Dashboard widgets with truthful empty states | `DashboardService`, `Widgets.tsx` | IT dashboard tests, FE, E2E | Done (empty states) |
| §10.2 | Enterprise + dark NOC view, custom layouts, responsive, rotation | `DashboardPage`, `NocPage`, layout persistence, playlist model | IT layout tests, FE, E2E layout + NOC rotation | Done (shell); live rotation hardening in Phase 8 |
| §10.3 | Alarm model, severity Critical/Warning/Information, dedup | `Alarm`, `SeverityMapper` (no guessing), dedup key | UT `MonitoringRulesTests` | Partial: lifecycle in Phases 2 and 6 |
| §10.4 | Notifications | — | — | Later (Phase 8) |
| §11 | Connectors (Utelogy, XiO, YMCS, MAXHUB) | Contracts only; `docs/integrations/*.md` evidence registers | — | Blocked (gates 1–5) / Later |
| §11.1 | Stale → unknown, not stale-current | `LiveStateEvaluator` | UT `MonitoringRulesTests` | Done (domain rule) |
| §12 | Zoho Desk | Type registered; evidence register | — | Blocked (gate 6) / Later |
| §13 | Reporting | `Reporting.Abstractions` with provenance; `ReportDefinition` placeholder | — | Later (Phase 7) |
| §14 | Secure defaults, validation, encoding, CSRF, CORS, headers | Middleware (CSP and other headers, antiforgery), no CORS, ProblemDetails, CSV formula neutralisation, `dangerouslySetInnerHTML` banned by lint | IT `DashboardAndSecurityTests` (CSRF, headers, CORS), UT CSV tests | Done |
| §14 | HTTPS on internal DNS, no production HTTP fallback | `StartupValidator` requires an HTTPS endpoint; HSTS outside development | IT `StartupValidatorTests`, SMOKE | Done; **interim** self-signed certificate for `noc.prosirius.local` on the target host (`AllowInvalid=true`). CA-issued certificate and DNS record pending (gate 10) |
| §14 | Audit categories | `AuditWriter`; sign-in success/failure, denials, hierarchy, access, integration, secrets, settings, dashboard, errors, service lifecycle | IT audit assertions in isolation/role tests | Partial: tickets, reports, backup and update audits arrive with those features |
| §15.1 | Backups | Manual procedure (`backup-recovery.md`); placeholder entity; status "Not configured (Phase 8)" | — | Later (Phase 8); destinations Blocked (gate 11) |
| §15.2 | Auto-start, recovery, resume, notify, runbooks | ADR 0009, install script (delayed auto-start, failure actions), unclean-stop detection + audit, runbooks | SMOKE (unclean stop detected) | Done for Phase 1 on the target host: service installed 2026-12-08, restarted 63 s after a forced kill with `service.recovered-after-interruption` audited, and back automatically after the Windows Update reboots on 2026-12-09. Notification channels in Phase 8 |
| §15.3 | Updates | Manual procedure (`update.md`) | — | Later (Phase 8) |
| §15.4 | Self-monitoring | System page: uptime, memory, CPU time, DB reachability, scheduler health | IT system status test | Partial: disk, connector, backup and failed-request metrics in Phase 8 |
| §16.1 | Validate 10–20 users, 1,000–5,000 devices | Load harness | `performance-baseline.md`, ADR 0004 Results | Partial: met on PostgreSQL for 20 users / 5,000 devices except host free memory (ADR 0004) |
| §16.2 | Idempotent jobs, bounded retries, isolation, cancellation, versioned migrations | ADR 0008, scheduler skeleton, migrations | IT `MigrationTests` | Partial (connector jobs Phase 2) |
| §16.3 | Accessibility: keyboard, focus, text + glyph status cues, states | `StatusBadge` (glyph + text), focus styles, loading/empty/error components | FE "never rely on colour alone", E2E | Done (Phase 1 screens) |
| §16.4 | Format, lint, static analysis, tests, dependency and secret scanning | `scripts/validate.ps1`, analyzers as errors, ESLint, Prettier | validate.ps1 run (Phase 1 report) | Done |
| §17 | Test layers | Unit, authorisation, migration, E2E, performance harness, security tests | 159 .NET + 17 FE + 6 E2E + 9 SMOKE checks | Partial: connector, backup, failure and update tests arrive with those features |
| §19 | Open gates | Truthful NotConfigured states; no invented values | This matrix; Phase 1 report | Gates 1–13 open |
