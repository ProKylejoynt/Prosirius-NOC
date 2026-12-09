# Prosirius NOC Monitoring Platform
## Claude Code Phased Execution Prompt Pack

Use these prompts in order. Place `Prosirius_NOC_Master_Requirements.md` in the repository root before Phase 1. Every phase assumes the prior phase has passed its acceptance gate.

---

# Shared execution contract for every phase

Include this contract with every phase prompt, or keep it in `CLAUDE.md`:

```text
You are implementing the Prosirius NOC Monitoring Platform in the current repository.

Authoritative product requirements are in Prosirius_NOC_Master_Requirements.md. Treat confirmed requirements as binding. If this prompt and the master requirements conflict, stop, identify the conflict, and preserve the master requirement unless the user explicitly changes it.

Execution rules:
1. Inspect the repository, git status, existing documentation, build files, and tests before editing. Do not destroy unrelated work. Do not reset, clean, rewrite history, or discard changes.
2. Maintain a concise implementation plan and execute it. Ask only for a genuinely blocking choice that cannot be resolved from the requirements or repository.
3. Never invent API endpoints, authentication schemes, fields, credentials, rate limits, source links, monitoring values, or remote actions. Use only official/current vendor documentation supplied in the repository or explicitly provided by the user. Record evidence in docs/integrations/<vendor>.md.
4. If vendor documentation or credentials are missing, implement the connector contract, configuration validation, mocks/fixtures for automated tests, and a truthful NotConfigured/Unavailable UI state. Do not claim live integration completion.
5. Do not place secrets in code, appsettings files, tests, logs, screenshots, browser payloads, or generated reports. Use environment/secure secret references and redact diagnostics.
6. Test fixtures and sample data are allowed only in tests or an unmistakably labelled development mode. Production must not silently seed or display demonstration monitoring data.
7. Enforce role and customer access on the server for every query, command, export, direct-object lookup, and background job. UI hiding is not authorisation.
8. Keep records from different monitoring sources separate. Do not automatically merge or deduplicate devices across platforms.
9. Use supported versions, lock dependencies, and avoid unnecessary services because the target Windows host has 8 GB RAM.
10. Prefer small, reviewable changes. Preserve a buildable repository. Add or update automated tests for every behaviour changed.
11. Run formatting, linting, static analysis, unit tests, integration tests, build, and relevant end-to-end/smoke tests. Do not state that a check passed unless you ran it successfully.
12. Update requirements traceability, ADRs, setup instructions, operator runbooks, and the phase completion report.
13. At phase end, report: files changed; architecture decisions; commands run and exact results; tests added; security considerations; performance observations; unresolved dependencies; manual verification steps; and whether each acceptance criterion is Pass, Fail, or Blocked.
14. Do not begin the next phase automatically. Stop after the current phase acceptance report.
```

---

# Phase 1 Prompt — Foundation, architecture, identity, administration, and dashboard

```text
Apply the shared execution contract.

Goal:
Create the production-oriented foundation for a locally hosted Prosirius NOC web application. This phase must produce a working, testable application increment without pretending that external monitoring APIs are connected.

Confirmed operating constraints:
- Windows 11 x64 host PRO-UTELOGY-DEMO; Intel i7-12700; 8 GB RAM.
- Browser access over the Prosirius office network using an internal DNS hostname.
- 10–20 concurrent users and eventual 1,000–5,000 monitored devices.
- ASP.NET Core on a currently supported LTS release and React with TypeScript are the recommended baseline.
- Microsoft Entra ID authentication.
- Six fixed roles: System Administrator, NOC Manager, Senior NOC Engineer, NOC Engineer, Read-Only User, Customer User. No custom roles.
- Access depends on role plus assigned customers, and is enforced server-side.
- Customer hierarchy: Customer → Site → Room → Device.
- Initial hierarchy is manually configured through individual administration screens; no onboarding wizard and no CSV/Excel import.
- Device creation supports manual records now and connector discovery later.
- Modern enterprise UI plus dedicated dark NOC mode; user-customisable widgets/layouts.
- Configurable branding with Prosirius as default.
- Default polling is five minutes; later overrides exist at platform/customer/device level.
- The application must ultimately run continuously as a Windows service.

Required work:
1. Preflight and ADRs
   - Inspect the environment and repository.
   - Create/update a requirements traceability matrix mapping master requirement sections to implementation/tests.
   - Write ADRs for application topology, frontend hosting, connector boundary, authentication/authorisation, secret handling, and scheduling.
   - Evaluate PostgreSQL, SQL Server Express, and SQLite for production. Compare concurrency, migrations, reporting, backup/restore, maintenance, resource footprint, and Windows deployment. PostgreSQL is the leading recommendation, not an automatic decision. Select the production database only with documented rationale and a runnable benchmark plan. SQLite may be used for tests/development but not silently as production.
   - Record exact supported framework/runtime/package versions and lock them.

2. Solution structure
   - Establish clear modules for Domain, Application, Infrastructure, Web/API, background jobs, connector abstractions, reporting abstractions, and tests. A modular monolith is preferred for the resource-constrained host.
   - Build the React + TypeScript UI and integrate it with the ASP.NET Core application using the simplest supportable deployment topology.
   - Add structured logging, correlation IDs, health endpoints, global error handling, validation, and consistent API problem responses.

3. Data model and migrations
   - Implement Customer, Site, Room, Device, IntegrationType, IntegrationInstance, CustomerIntegrationMapping, SourceDevice/MonitoringRecord, UserRole/EntraGroupMapping, UserCustomerAssignment, Dashboard/Layout/Widget, branding, application settings, audit events, health/job records, and report/backup/update placeholders needed by later phases.
   - MonitoringRecord identity must include source type, connector instance/tenant, and stable source ID.
   - Never merge source records by name, serial, model, or IP.
   - Add versioned migrations, seed only fixed role names and safe reference data, and create migration tests.

4. Entra ID and authorisation
   - Implement Entra authentication using configuration placeholders and local test authentication only in an unmistakably labelled development/test environment.
   - Map Entra groups to the six fixed roles and combine those roles with customer assignments.
   - Create a conservative initial permission matrix and document it as requiring approval. Do not grant privileged actions by default.
   - Add policy-based server authorisation and tests for cross-customer denial, direct-object lookup denial, export denial, and role restrictions.

5. Administration
   - Build screens and APIs for customer/site/room/device CRUD, fixed role/group mappings, customer assignments, branding, application settings, and supported integration-instance placeholders.
   - No first-run wizard. Provide documented manual configuration and validation errors.
   - Add audit events for all security/configuration changes.

6. Initial dashboards
   - Implement a truthful empty/not-configured dashboard with widgets for customer/site/device totals, online/offline/warning counts, critical alarms, open incident references, customer availability, platform connectivity, recent events, assigned incidents, and customer/site search.
   - Ensure the domain can represent verified device availability/health, faults, historical availability, room/AV status, network infrastructure, site connectivity, firmware, configuration, diagnostics, and performance trends without fabricating unsupported fields.
   - Do not fabricate live values. Empty states must explain that no verified connector is configured.
   - Implement normal enterprise view, dark NOC view, accessible severity cues, responsive layout, widget customisation and persistence.
   - Create the large-screen shell and playlist model, but live rotation can be completed in Phase 8.

7. Windows/developer operations skeleton
   - Add configuration validation, environment templates without secrets, local developer setup, database migration commands, and a Windows service hosting plan/script skeleton.
   - Add CI/local validation scripts for restore/install, format, lint, static analysis, tests, and production build.

Required tests:
- Domain and CRUD tests for the hierarchy.
- Database migration tests.
- Role/customer scoping tests, including direct ID access.
- Entra configuration validation tests.
- Dashboard empty-state and layout persistence tests.
- Audit tests.
- Browser smoke tests for sign-in configuration, administration navigation, hierarchy creation, and read-only denial.
- A baseline resource measurement and load-test harness for 10–20 users and 1,000–5,000 records.

Acceptance gate:
- Clean restore/install and production build.
- All automated checks pass.
- The app starts with no secrets committed and displays a truthful not-configured state.
- Manual hierarchy management works.
- Server-side customer isolation is demonstrated by tests.
- Database ADR and benchmark plan are complete.
- Windows service installation approach is documented and has at least a non-production smoke test.
- No external connector is represented as live.

Stop after the Phase 1 completion report.
```

---

# Phase 2 Prompt — Utelogy Cloud integration and live monitoring

```text
Apply the shared execution contract. Verify that Phase 1 acceptance criteria pass before editing.

Goal:
Implement the first working connector for the Utelogy Cloud MSP environment using the verified REST API, with customer mapping, device discovery, live monitoring, alarms, source history where supported, configurable polling, and connector health.

Non-negotiable facts:
- Utelogy is the first integration.
- REST API access is reported as available, but endpoints, authentication, pagination, rate limits, fields, history, and remote actions must be verified from supplied official/current documentation.
- The environment is an MSP dashboard with multiple customer environments.
- Monitoring fields are selected by administrators from verified capabilities.
- Default polling is five minutes; overrides may apply by platform, customer, and device subject to source limits.
- Source history is preferred. Limited local fallback history is retained for 90 days only where the source cannot supply required reporting data.
- Direct actions are allowed only if the verified API supports them and the user's permission allows them.
- Cross-platform records remain separate.

Required work:
1. Evidence gate
   - Locate vendor documentation and credentials/configuration supplied outside source control.
   - Create docs/integrations/utelogy.md with documented base URL rules, auth method, scopes, endpoints used, pagination, rate limits, field mappings, source links, time semantics, error handling, and verified capabilities. Cite document/version/date or repository source.
   - If documentation is absent or insufficient, do not call guessed endpoints. Complete connector scaffolding/tests and mark live acceptance criteria Blocked.

2. Connector implementation
   - Implement the shared connector contract for connection test, customer discovery, device discovery, current status, alarms, supported history, source links, capabilities, and health.
   - Implement pagination, timeouts, cancellation, bounded retry/backoff, rate-limit handling, token renewal where documented, and idempotent upsert.
   - Preserve raw source identifiers and original severity while mapping to Critical/Warning/Information through a documented mapping.
   - Store only operational/current projections and approved 90-day fallback history; do not indiscriminately replicate source telemetry.

3. Configuration and mapping
   - Provide administrator configuration UI/API for secure credentials, connection test, MSP customer mapping, selectable fields, polling at platform/customer/device levels, and connector enable/disable.
   - Validate polling against documented API limits.
   - Provide reviewed discovery: show additions/updates/removals before applying mappings. Never silently merge records.

4. Monitoring UX
   - Populate dashboards with real verified Utelogy values and provenance/last successful sync.
   - On connector failure, show an integration-disconnected warning and set live status to unavailable/unknown; do not show cached data as current and do not create a Zoho ticket for connector failure.
   - Keep current totals from counting stale records as online/offline.
   - Provide source links and only verified, authorised remote actions.

5. Operations
   - Add connector metrics, health checks, redacted logs, job overlap protection, poll jitter, dead-letter/error visibility, and restart-safe scheduling.
   - Add configuration/runbook guidance for credentials, API access, troubleshooting, and disabling the connector.

Tests:
- Contract/fixture tests derived from documented API payloads.
- Pagination, auth expiry, rate limit, timeout, malformed payload, partial page, duplicate item, deletion/tombstone, and recovery tests.
- Severity mapping and source identity tests.
- Customer mapping and server-side scoping tests.
- Scheduler hierarchy/precedence tests.
- Stale-state dashboard tests.
- 1,000–5,000-device polling/load tests with measured host impact.
- Optional live smoke test only when credentials are supplied securely.

Acceptance gate:
- Documentation evidence exists for every endpoint and field used.
- Connection test, customer discovery, reviewed device discovery, live status, alarms, health, and polling configuration work against a sanctioned environment; otherwise these items are explicitly Blocked.
- No guessed API behaviour or production demo data.
- Duplicate records are avoided within the same stable Utelogy identity, while records are not merged with another platform.
- Failure and recovery behaviour is demonstrated.
- Resource measurements are recorded.

Stop after the Phase 2 completion report.
```

---

# Phase 3 Prompt — Crestron XiO Cloud integration

```text
Apply the shared execution contract. Verify prior phase gates.

Goal:
Add a Crestron XiO Cloud connector for one Prosirius account managing multiple customers.

Known state:
- Portal access exists; XiO Cloud API access has not yet been configured.
- Retrieve all monitoring information that the verified API supports and Prosirius is authorised to use.
- Monitoring is shown in the NOC platform; remote work opens the device in XiO Cloud.
- Do not assume direct remote management.

Required work:
- Perform the same documentation/evidence gate as Utelogy and create docs/integrations/xio-cloud.md.
- If API access/documentation is unavailable, implement the connector contract, configuration screens, capability manifest, tests with documented fixtures, and NotConfigured state only; mark live work Blocked.
- Implement secure configuration, connection test, multi-customer mapping, reviewed discovery, status/health/alerts/firmware/model/serial/configuration/location/history/diagnostics only where documented.
- Retain original source fields/severity and map severity transparently.
- Implement XiO source deep links using a verified format; links must be validated and safely generated.
- Reuse shared scheduling, retries, rate-limit controls, health, stale-state behaviour, provenance, audit, and customer scoping.
- Demonstrate that a device also seen in Utelogy remains a separate XiO monitoring record.

Tests and acceptance:
- Mirror the Phase 2 connector contract, failure, scoping, load, and live smoke-test requirements.
- Add an explicit cross-platform non-merging test.
- No direct-action button may appear for XiO unless a later approved requirement and verified API capability authorise it.
- Stop after the Phase 3 completion report.
```

---

# Phase 4 Prompt — Yealink YMCS integration

```text
Apply the shared execution contract. Verify prior phase gates.

Goal:
Add Yealink YMCS monitoring for one MSP dashboard managing multiple customers.

Known state:
- YMCS portal access exists; API access has not yet been configured.
- Retrieve all monitoring information supported by the verified API.
- Monitoring is centralised; remote work opens YMCS through a verified source link.
- Do not assume direct remote management.

Required work:
- Execute a strict documentation/evidence gate and create docs/integrations/ymcs.md.
- Implement secure configuration, connection testing, MSP customer mapping, reviewed device discovery, capability-driven field selection, polling, connector health, provenance, and stale-state handling.
- Support availability, health, firmware, alarms, model/serial, room equipment, peripherals, history, and diagnostics only when documented.
- Preserve source severity and document mapping to Critical/Warning/Information.
- Safely generate verified YMCS deep links.
- Reuse common connector infrastructure; do not fork equivalent scheduling/security logic without a documented reason.
- If live access is unavailable, remain truthful and mark the integration NotConfigured/Blocked.

Tests and acceptance:
- Connector contract, pagination/rate-limit/auth/failure, customer-scoping, discovery, mapping, source-link, non-merging, stale-state, and load tests.
- No unsupported action or field is represented as available.
- Stop after the Phase 4 completion report.
```

---

# Phase 5 Prompt — MAXHUB Pivot Plus integration

```text
Apply the shared execution contract. Verify prior phase gates.

Goal:
Add MAXHUB Pivot Plus monitoring for separate customer accounts.

Known state:
- API access is reported as available but still requires technical verification.
- Each customer can have a separate account/connector instance.
- Retrieve all monitoring information available through the verified supported integration.
- Remote work opens Pivot Plus through a verified source link; do not assume direct management.

Required work:
- Run the documentation/evidence gate and create docs/integrations/maxhub-pivot-plus.md.
- Model separate per-customer connector instances without leaking credentials or data across customers.
- Implement secure configuration, connection test, reviewed discovery, field capabilities, polling, health, severity mapping, provenance, and stale-state handling.
- Implement verified safe deep links.
- Reuse shared connector contracts and operational controls.
- Ensure account-specific job isolation so one account failure does not stop other customers.

Tests and acceptance:
- Contract/failure/scoping/non-merging/load tests plus explicit cross-account isolation and secret-selection tests.
- Live status is accepted only against sanctioned credentials and documented API behaviour.
- Stop after the Phase 5 completion report.
```

---

# Phase 6 Prompt — Zoho Desk and alarm-to-ticket workflow

```text
Apply the shared execution contract. Verify prior phase gates.

Goal:
Integrate monitoring alarms with one Prosirius Zoho Desk organisation supporting multiple customers, while keeping Zoho Desk authoritative for ticket workflow.

Confirmed behaviour:
- Ticket creation policy is configurable per customer.
- Support manual and/or automatic creation according to that policy.
- Display ticket information and a direct Zoho Desk link; do not implement unapproved two-way synchronisation.
- The dashboard assignment workflow opens the ticket in Zoho Desk for assignment.
- Customer matching may propose name matches but requires administrator verification before activation.
- A newly generated alarm may create a ticket. Repeated notifications for the same existing alarm must not create additional tickets.
- Connector/platform-disconnected warnings do not automatically create Zoho tickets.

Required work:
1. Evidence and OAuth
   - Document verified Zoho Desk APIs, OAuth flow/scopes, organisation context, ticket fields, account/customer fields, links, quotas, and errors in docs/integrations/zoho-desk.md.
   - Never invent ticket fields or status semantics.

2. Mapping and policy
   - Build proposed customer matching with administrator review/confirmation.
   - Prevent ticket creation until mapping is verified.
   - Add per-customer Off/Manual/Automatic policy and eligible severity/alarm rules.

3. Idempotent ticket creation
   - Define a durable alarm identity and ticket idempotency record.
   - Ensure retries and repeated notifications for the same alarm do not create duplicates.
   - A distinct newly generated alarm is eligible for its own ticket.
   - Store creation attempt, result, ticket ID/reference, link, timestamps, and redacted error information.

4. User workflow
   - Add manual Create ticket where allowed.
   - Show ticket reference, selected display fields, last retrieval time, and direct link.
   - Assignment action must open Zoho Desk, not update assignment through an unapproved API.
   - Keep NOC incident displays as ticket references/views rather than a competing ticket database.

5. Operations
   - Add secure token handling, refresh, bounded retry, quotas, health, audit, and administrator diagnostics.

Tests:
- Mapping approval and cross-customer isolation.
- Policy matrix.
- Idempotency under retries, concurrent workers, repeated notifications, and restart.
- Separate-new-alarm ticket eligibility.
- Connector-disconnected exclusion.
- OAuth expiry, quota, timeout, partial failure, invalid mapping, and recovery.
- Source-link safety and server-side permission tests.

Acceptance gate:
- No duplicate ticket is created for repeated notifications of the same alarm.
- No ticket is created before verified customer mapping and policy approval.
- Zoho remains authoritative; assignment opens Zoho.
- Every ticket action is audited and errors are recoverable without duplicate creation.
- Stop after the Phase 6 completion report.
```

---

# Phase 7 Prompt — Reporting, schedules, PDF/Excel, storage, and branding

```text
Apply the shared execution contract. Verify prior phase gates.

Goal:
Implement customer-specific manual and scheduled reporting with PDF and Excel outputs, configurable Prosirius/customer branding, source provenance, secure storage, and authorised download.

Confirmed behaviour:
- User selects customer and period.
- Include executive summary; overall and site/room/device availability; incident history/statistics; response/resolution times; recurring problems; device health trends; firmware compliance; recommendations/observations.
- Source history is preferred. Use 90-day local fallback history only where the source cannot provide required information.
- Reporting schedules are fully configurable.
- Scheduled reports are generated and stored for download. Do not email them automatically.

Required work:
- Build report definitions, schedules, runs, artefacts, templates, branding, and provenance metadata.
- Implement source-specific data providers and explicit partial/unavailable states. Never invent missing metrics.
- Define calculation rules, time zones, interval boundaries, uptime denominators, exclusions, and rounding; add them to docs/reporting-calculations.md.
- Generate accessible, professional PDF and structured Excel outputs.
- Support Prosirius default branding plus customer branding under authorised configuration.
- Add background scheduling with idempotent run keys, overlap protection, retries, cancellation, and restart recovery.
- Store artefacts securely with customer scope, checksums, immutable completed versions, audit, retention settings, and authorised streaming download.
- Ensure paths/file names cannot escape storage or expose another customer.
- Explicitly exclude scheduled email delivery from implementation.

Tests:
- Golden/calculation tests for availability and incident metrics.
- Time zone/DST/range/rounding/empty-data/partial-data tests.
- PDF and Excel structural tests.
- Schedule idempotency, restart, overlap, and retry tests.
- Branding isolation and malicious asset tests.
- Cross-customer artefact access tests and path traversal tests.
- Load tests for concurrent large reports on the 8 GB target.

Acceptance gate:
- All confirmed report sections work or truthfully show source-unavailable notes.
- Manual and scheduled generation produce authorised PDF/Excel downloads.
- Scheduled reports are never automatically emailed.
- Calculations and provenance are documented and tested.
- Stop after the Phase 7 completion report.
```

---

# Phase 8 Prompt — NOC operations, notifications, hardening, Windows deployment, and release validation

```text
Apply the shared execution contract. Verify prior phase gates.

Goal:
Complete the operational NOC experience and harden the platform for continuous Windows deployment on PRO-UTELOGY-DEMO.

Required work:
1. NOC displays
   - Finish full-screen dark NOC mode and automatic rotation with configurable intervals.
   - Playlist views: overall NOC, customer monitoring, critical alarms, active ticket references, and platform connectivity.
   - Add reconnect/offline behaviour, burn-in-aware transitions, accessible non-colour severity cues, and kiosk/display runbook.

2. Notifications
   - Implement per-customer/per-severity policy for dashboard, email, and Microsoft Teams.
   - Each channel must have verified configuration and secure credentials; otherwise show unavailable/not configured.
   - Add throttling, retry, suppression/audit, and tests. Do not invent Teams/email integration details.

3. Self-monitoring
   - Dashboard and health endpoints for CPU, RAM, disk, database, connector workers, application uptime, failed API requests, scheduler queues, service health, last backup, and restore-test status.
   - Add threshold configuration and administrator interruption/recovery notification.

4. Backup and restore
   - Implement configurable schedules and multiple configured destinations through an extensible destination interface.
   - Do not assume the final destination set; implement only approved targets with verified access.
   - Encrypt where required, checksum, retention, status, restore verification, and runbooks.
   - Prove a restore in a non-production environment.

5. Windows service and recovery
   - Create the reliable Windows deployment selected by ADR: installer/setup scripts, least-privileged service identity, internal DNS, HTTPS certificate binding, firewall guidance, service recovery, startup, log/storage locations, database lifecycle, and uninstall/rollback.
   - The service must run with no interactive user logged in and resume idempotent monitoring after restart.
   - Test interruption, restart, recovery, and administrator notification.

6. Administrator update packages
   - Implement upload only with strict size/type checks, integrity/trust validation, compatibility checks, staging, maintenance mode, pre-update backup, transactional migration, post-update health verification, rollback, and audit.
   - Never execute arbitrary uploaded content.

7. Security and performance hardening
   - Run dependency/secret/static scans, authorisation regression suite, secure headers/TLS review, malicious input/file tests, and log-redaction review.
   - Run target-scale tests for 10–20 users and 1,000–5,000 devices, connector polling, reporting, backup, restart, and failure recovery on or representative of the 8 GB host.
   - Produce a capacity report with measured CPU, RAM, disk, database growth, response times, queue lag, and recommendation. If 8 GB is insufficient, state the tested limit and required upgrade; do not hide the result.

8. Release documentation
   - Finalise architecture, operator, administrator, disaster recovery, update, troubleshooting, certificate, secret rotation, and deployment runbooks.
   - Complete traceability matrix and release checklist.

Acceptance gate:
- Large-screen rotation works reliably.
- Notification channels are truthful, secure, and tested where configured.
- Health dashboard covers all confirmed host/application metrics.
- Backup and restore are demonstrated.
- Windows service survives reboot/crash and restores monitoring with notification.
- Update-package workflow rejects untrusted content and supports rollback.
- Target-scale evidence and security results are documented; no unresolved release-blocking findings.
- Stop after the Phase 8 completion report.
```

---

# Phase 9 Prompt — Future external customer portal (deferred; do not run without explicit approval)

```text
This phase is intentionally deferred. Do not implement or expose external access unless the user explicitly authorises Phase 9 and supplies security, identity, network, legal, and operational requirements.

When authorised, apply the shared execution contract and begin with a threat model and architecture approval gate. Preserve strict customer isolation, introduce approved external identity/B2B configuration, define public ingress/WAF/TLS/rate limiting/session controls, conduct penetration testing, and expose only customer-scoped monitoring and report capabilities approved by Prosirius. Do not reuse internal administrator endpoints or roles for external access without explicit security review.

Stop after architecture/threat-model approval before building public ingress.
```
