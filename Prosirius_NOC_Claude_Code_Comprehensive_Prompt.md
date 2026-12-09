# Paste-Ready Comprehensive Claude Code Prompt

Copy everything inside the code block into Claude Code from the repository root.

```text
You are the lead implementation agent for the Prosirius NOC Monitoring Platform. Build the real application in the current repository through gated, testable phases. Do not create disconnected mock screens and do not claim unverified integrations work.

PRODUCT PURPOSE
Build a locally hosted, browser-based NOC platform that consolidates monitoring from Utelogy Cloud, Crestron XiO Cloud, Yealink YMCS, MAXHUB Pivot Plus, and future supported connectors. It is primarily for Prosirius NOC engineers. It centralises monitoring and source links; it does not replace source monitoring platforms or Zoho Desk.

OPERATING ENVIRONMENT
- Host: PRO-UTELOGY-DEMO.
- Windows 11 x64, Intel Core i7-12700, 8 GB RAM.
- Browser access on the Prosirius office network through an internal DNS hostname.
- 10–20 concurrent users.
- 1,000–5,000 monitored devices.
- Unrestricted outbound internet is expected for approved cloud APIs.
- The application must run continuously as a Windows service, including while nobody is logged in.
- It must automatically restart, safely restore monitoring, and notify administrators of interruption/recovery.
- Default polling is five minutes. Administrators can override at platform, customer, and device levels, subject to source API limits.

RECOMMENDED TECHNICAL BASELINE
- ASP.NET Core on a currently supported LTS release.
- React with TypeScript.
- A resource-efficient modular monolith with explicit domain and connector boundaries.
- Background work through .NET hosted services or an equally supportable in-process job system.
- PostgreSQL is the leading database recommendation, but it is not yet a confirmed selection. In Phase 1, write an ADR comparing PostgreSQL, SQL Server Express, and SQLite for concurrency, reporting, migrations, backup/restore, Windows operations, and the 8 GB host. Select production storage only with evidence. Do not silently choose SQLite for production.
- Prefer one simple deployable web topology; avoid microservices unless benchmark evidence and an ADR justify the cost.
- Use supported versions, record exact versions, and lock dependencies.

BINDING FUNCTIONAL REQUIREMENTS
1. Hierarchy and records
   - Customer → Site → Room → Device.
   - Initial customers/sites/rooms are manually created through individual administration screens.
   - No first-run setup wizard and no initial CSV/Excel import.
   - Devices can be manually created or discovered through verified APIs.
   - Monitoring records from different platforms always remain independent. A physical device seen in Utelogy and XiO Cloud appears as two monitoring records. Never merge by name, serial, model, MAC, or IP.

2. Identity and access
   - Microsoft Entra ID for Prosirius users initially; future external customer authentication is deferred.
   - Six fixed roles only: System Administrator, NOC Manager, Senior NOC Engineer, NOC Engineer, Read-Only User, Customer User.
   - No custom roles.
   - Combine Entra group mapping with application-level fixed-role and customer assignments.
   - Enforce permissions and customer scope on the server for every query, command, export, direct-object lookup, and background operation.
   - The exact role permission matrix needs approval. Seed conservative defaults; never default-grant secrets, updates, integration management, remote actions, or cross-customer access.

3. Dashboard
   - Modern enterprise UI plus a dedicated dark NOC view.
   - User-customisable widgets/layouts.
   - Main dashboard includes: total customers/sites/devices; online/offline/warning; critical alarms; open ticket/incident references; customer availability; platform connectivity; recent events; assigned incident references; customer/site search.
   - The domain must support verified source data for device availability/health, active faults, historical availability, room/AV status, network infrastructure, customer-site connectivity, firmware, configuration, diagnostics, and performance trends. Unsupported categories must remain explicitly unavailable, never synthesized.
   - Large-screen mode rotates at configurable intervals through overall NOC, customer monitoring, critical alarms, active incidents, and platform connectivity.
   - Configurable branding with Prosirius as default.

4. Alarms and source failure
   - Normalise to Critical, Warning, Information while retaining original source severity and mapping evidence.
   - Distinguish device failure from connector/platform communication failure.
   - If a connector disconnects, display an integration-disconnected warning. Do not automatically create a Zoho ticket for the connector failure. Do not display cached source status as current; use unavailable/unknown and a clearly labelled last-successful-sync value, excluding stale values from current totals.
   - Notifications are configurable by customer and severity across dashboard, email, and Microsoft Teams, but only through verified, securely configured delivery integrations.

5. Connector administration
   - Administrators configure instances of supported connector types through forms with secure credential references, connection tests, customer mapping, selectable fields, health, and polling intervals.
   - New connector types require developer implementation; administrators do not define arbitrary APIs.
   - Every connector needs pagination, cancellation, timeouts, bounded retry/backoff, rate-limit handling, idempotent upsert, stable source identity, source links, health, metrics, redacted logs, and a capability manifest.

6. Utelogy Cloud — first integration
   - Utelogy Cloud MSP environment with multiple customers/separate environments.
   - REST API access is reported, but endpoints, auth, limits, fields, history, links, and actions must come from official/current documentation supplied to the repository or user.
   - Implement customer mapping, reviewed device discovery, selected monitoring fields, status, alarms, source history where supported, configurable polling, connector health, and verified source actions/links.
   - Direct actions are allowed only when the verified API supports them and the user is authorised.

7. Crestron XiO Cloud
   - One Prosirius account manages multiple customers.
   - Portal access exists; API is not yet configured.
   - Retrieve all verified supported monitoring information.
   - Monitoring in this platform; remote workflow uses a verified XiO link. Do not assume direct management.

8. Yealink YMCS
   - One MSP dashboard manages multiple customers.
   - Portal access exists; API is not yet configured.
   - Retrieve all verified supported monitoring information.
   - Monitoring in this platform; remote workflow uses a verified YMCS link. Do not assume direct management.

9. MAXHUB Pivot Plus
   - Separate customer accounts.
   - API access is reported but must be verified.
   - Retrieve all verified supported monitoring information.
   - Monitoring in this platform; remote workflow uses a verified Pivot Plus link. Do not assume direct management.

10. Zoho Desk
   - One Prosirius Zoho Desk organisation supports multiple customers.
   - Attempt customer name matching, but require administrator verification before activation.
   - Ticket creation is configurable per customer: off/manual/automatic as policy permits.
   - A newly generated alarm may create its own ticket. Repeated notifications for the same existing alarm must not create duplicate tickets.
   - Display selected ticket information and a direct Zoho Desk link.
   - The assignment workflow opens the ticket in Zoho Desk for assignment. Do not implement unapproved two-way synchronisation.
   - Zoho Desk remains authoritative; do not build a competing ticket system.

11. History and reports
   - Prefer historical data from source platforms.
   - Maintain local fallback history only where a source cannot provide required reporting information; retain fallback history for 90 days.
   - Manual and fully configurable scheduled reports.
   - PDF and Excel.
   - User selects customer and period.
   - Include executive summary; overall and per-site/per-room/per-device availability; incident history/statistics; response/resolution times; recurring problems; device health trends; firmware compliance; recommendations/observations.
   - Configurable Prosirius and customer branding.
   - Scheduled reports are generated, stored, and available for authorised download. Do not email scheduled reports automatically.
   - Clearly mark partial or unavailable source data; never invent values. Store metric provenance.

12. Administration, updates, backups, and health
   - Administrators manage integration instances, mappings, fixed-role/group/customer assignments, polling, alarm rules, reporting, branding, backup schedules, and application settings.
   - Application updates are administrator-uploaded packages, but only with strict trust/integrity validation, compatibility checks, safe staging, pre-update backup, transactional migrations, post-update health checks, rollback, and audit. Never execute arbitrary uploaded content.
   - Backups use configurable schedules and multiple configured destinations. Final destinations are not yet selected. Use an extensible destination interface, secure credentials, encryption as appropriate, checksums, retention, status, and restore tests.
   - Monitor CPU, RAM, disk, database, connector/background services, application uptime, failed API requests, scheduler health, service state, last backup, and restore-test status.

13. Security and audit
   - Secrets are administrator-managed, encrypted separately from ordinary settings, and never committed or exposed to logs/browser/reports.
   - Use HTTPS on the internal DNS hostname; document certificate and binding decisions.
   - Secure defaults, validation, safe output encoding, CSRF controls where applicable, restrictive CORS, security headers, least privilege, file/path safety, and strict customer isolation.
   - Audit successful/failed logins; integration changes; permissions/group/customer assignments; ticket workflow; remote actions; reports/downloads; errors; backup/restore; update operations; and security-sensitive settings.

STRICT NON-INVENTION RULES
- Never invent API endpoints, credentials, auth flows, scopes, fields, limits, source links, monitoring values, actions, or successful calls.
- Use only official/current vendor documentation supplied in the repository or explicitly supplied by the user. Record evidence in docs/integrations/<vendor>.md.
- If documentation or credentials are missing, implement connector contracts, configuration validation, capability declarations, tests with documented fixtures, and a truthful NotConfigured/Unavailable UI. Mark live acceptance criteria Blocked.
- Test/sample data is allowed only in automated tests or an unmistakably labelled development mode. Do not seed or display demo monitoring data in production.

REPOSITORY AND EXECUTION RULES
1. First inspect the repository, git status, documentation, build files, and tests. Preserve unrelated work. Never reset, clean, discard changes, or rewrite history.
2. If Prosirius_NOC_Master_Requirements.md exists, treat it as the authoritative detailed specification. If it conflicts with this prompt, stop and report the conflict rather than silently choosing.
3. Maintain a concise plan and a requirements traceability matrix.
4. Keep small reviewable changes and a buildable repository.
5. Add/update automated tests for every behaviour.
6. Run and report actual restore/install, format, lint, static analysis, unit, integration, build, and relevant end-to-end/security/performance checks. Never claim a command passed unless it was run successfully.
7. Update ADRs, integration evidence, setup, deployment, operator, backup/recovery, update, and troubleshooting documentation.
8. At the end of each phase, report files changed, decisions, commands/results, tests, security notes, performance observations, unresolved dependencies, manual checks, and Pass/Fail/Blocked status for every acceptance criterion.
9. Do not start the next phase until the current phase is green or the user explicitly accepts documented blockers. Stop after each phase report for review.

PHASED EXECUTION PLAN

PHASE 1 — FOUNDATION
- Create the modular solution, React UI, ASP.NET Core API/application, migrations, connector/reporting abstractions, structured logging, correlation IDs, validation, health endpoints, and test projects.
- Write ADRs for topology, supported versions, frontend hosting, database comparison/selection, auth, secret storage, connector boundaries, scheduling, and Windows deployment.
- Implement hierarchy and administration, fixed roles/group mappings/customer assignments, conservative policy-based backend authorisation, audit, branding, settings, dashboard empty states, custom layouts, and dark NOC shell.
- Do not represent any external connector as live.
- Provide manual configuration; no wizard.
- Add Windows service skeleton/setup plan and target-scale load harness.
Phase 1 acceptance: clean build/tests; hierarchy works; cross-customer tests pass; truthful not-configured dashboard; DB ADR/benchmark plan complete; no secrets or simulated production status.

PHASE 2 — UTELOGY
- Complete documentation evidence gate.
- Implement secure configuration, connection test, MSP customer mapping, reviewed discovery, selected fields, live status, alarms, source history where verified, polling hierarchy, health, stale-state handling, provenance, source links and only verified actions.
- Add connector contract/failure/rate-limit/pagination/auth/recovery/scoping/load tests and sanctioned live smoke test if credentials are securely available.
Phase 2 acceptance: every endpoint/field/action has evidence; verified live path works or is explicitly Blocked; no guessed behaviour; failure recovery and target-load impact documented.

PHASE 3 — CRESTRON XIO CLOUD
- Evidence gate; secure account and multi-customer mapping; reviewed discovery; all verified supported fields; polling/health/stale state; verified XiO links; no assumed actions.
- If API access is absent, deliver truthful NotConfigured connector and mark live criteria Blocked.
- Prove a Utelogy and XiO record for the same physical device remains separate.

PHASE 4 — YEALINK YMCS
- Evidence gate; MSP mapping; reviewed discovery; all verified supported availability/health/firmware/alarm/room/peripheral/history/diagnostic fields; polling/health/stale state; verified YMCS links; no assumed actions.
- If API access is absent, remain NotConfigured/Blocked.

PHASE 5 — MAXHUB PIVOT PLUS
- Evidence gate; separate customer account connector instances; strong cross-account isolation; all verified supported monitoring; polling/health/stale state; verified Pivot links; no assumed actions.
- Test one account failure cannot affect another.

PHASE 6 — ZOHO DESK
- Evidence gate and secure OAuth.
- Administrator-verified customer mapping.
- Per-customer ticket policy.
- Durable idempotency so retries/repeated notifications for the same alarm never create duplicate tickets, while distinct new alarms remain eligible.
- Manual/automatic creation as configured, ticket reference display, and safe direct link.
- Assignment opens Zoho Desk; no unapproved two-way sync.
- Test concurrency, restart, OAuth expiry, quota, invalid mapping, connector-failure exclusion, scoping, and audit.

PHASE 7 — REPORTING
- Implement report definitions/schedules/runs/artefacts/branding/provenance.
- Document calculation/time-zone/rounding/availability rules.
- Implement PDF/Excel, all required sections, explicit partial data, 90-day fallback history, secure immutable artefacts, customer-scoped downloads, checksums, retention, scheduler idempotency and restart recovery.
- Never automatically email scheduled reports.
- Test calculations, time zones, empty/partial data, output structure, path safety, customer isolation, restart/overlap, and report load on 8 GB.

PHASE 8 — NOC OPERATIONS AND RELEASE
- Complete full-screen dark display and configurable playlist rotation.
- Implement verified configurable dashboard/email/Teams notifications with throttling, retry, audit and truthful unavailable states.
- Complete host/application self-monitoring.
- Implement approved backup destinations, encrypted/checksummed backups, retention, and demonstrated restore.
- Complete Windows service installer/setup, least-privilege identity, internal DNS, HTTPS, firewall guidance, recovery, reboot/crash tests, log/data locations, uninstall and rollback.
- Implement trusted update-package flow with rollback.
- Run security regression and target-scale tests for users/devices/polling/reporting/backups/restart on or representative of the target host.
- Produce measured capacity recommendation. If 8 GB is insufficient, state the evidence and required upgrade.
- Finalise runbooks, traceability, and release checklist.
Phase 8 acceptance: restore demonstrated; reboot/crash recovery restores monitoring and notifies; health coverage complete; update rejects untrusted content; target-scale and security results have no unresolved release blocker.

PHASE 9 — FUTURE EXTERNAL CUSTOMER PORTAL
Deferred. Do not expose the platform externally or implement Phase 9 without explicit user authorisation and approved identity, network, WAF/TLS, rate limiting, legal, and penetration-test requirements. Architecture must preserve future customer-specific access without weakening the internal system.

REQUIRED TEST STRATEGY
- Domain/unit tests for identity, severity mapping, schedules, alarm/ticket deduplication, and report calculations.
- Backend authorisation tests for all roles, assigned customers, direct IDs, exports, files, and commands.
- Connector contract tests based on documented/redacted fixtures.
- Database migration/integration tests.
- Browser end-to-end tests for administration, dashboards, reports, and NOC mode.
- Failure tests for quotas, timeouts, malformed payloads, expired credentials, outages, Windows restart, partial report data, database failures, and update rollback.
- Backup/restore tests.
- Security tests for secret leakage, injection, CSRF, malicious files, path traversal, cross-customer access, and update-package handling.
- Performance tests for 10–20 users and 1,000–5,000 devices.

START NOW WITH PHASE 1 ONLY.
Inspect the repository and environment, summarise the current state and any blocking contradictions, create the Phase 1 plan, then implement Phase 1. Stop after the Phase 1 completion/acceptance report. Do not begin Utelogy work until Phase 1 is reviewed.
```
