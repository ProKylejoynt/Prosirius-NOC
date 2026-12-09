# Prosirius NOC Monitoring Platform
## Master Architecture and Requirements Specification

**Status:** Baseline specification for phased implementation  
**Delivery target:** Claude Code  
**Primary sponsor:** Prosirius  
**Primary users:** NOC engineers and NOC management  
**Hosting target:** `PRO-UTELOGY-DEMO`, Windows 11 x64, Intel Core i7-12700, 8 GB RAM  

---

## 1. Purpose

Build a locally hosted, browser-based NOC monitoring platform that consolidates monitoring information from Utelogy Cloud, Crestron XiO Cloud, Yealink YMCS, MAXHUB Pivot Plus, and future supported platforms. The platform must help Prosirius NOC engineers monitor multiple customers without constantly switching portals, while retaining direct links to source portals where source-side work is required.

The product is a monitoring and operational visibility platform, not a replacement for the source monitoring systems or Zoho Desk. Monitoring data remains source-owned where practical; incident workflow remains primarily in Zoho Desk.

## 2. Success outcomes

The delivered platform must:

1. Give 10–20 simultaneous NOC users a single view of 1,000–5,000 monitored devices.
2. Organise data as **Customer → Site → Room → Device**.
3. Show live health, alarms, availability, platform connectivity, and recent events without presenting stale source data as current.
4. Keep records from different monitoring sources separate, even when they represent the same physical device.
5. Enforce Microsoft Entra ID authentication, fixed-role access, customer scoping, and server-side authorisation.
6. Allow administrators to configure supported connector instances, mappings, polling, alarm rules, reporting, backups, branding, and application settings.
7. Integrate first with the verified Utelogy REST API, followed by XiO Cloud, YMCS, MAXHUB Pivot Plus, and Zoho Desk.
8. Generate customer-specific PDF and Excel reports manually or on fully configurable schedules; scheduled outputs are stored for download and are not emailed.
9. Run continuously as a Windows service, recover automatically, restore monitoring, and notify administrators of interruptions.
10. Remain operable within the 8 GB RAM constraint, or produce benchmark evidence and a documented capacity recommendation before production acceptance.

## 3. Scope

### 3.1 In scope

- Internal browser access on the Prosirius office network.
- Modern enterprise UI plus a dedicated dark NOC display mode.
- Engineer workstations and large NOC screens.
- Customer, site, room, device, mapping, integration, and settings administration.
- Monitoring status, alarms, health, diagnostics and metadata exposed by verified APIs.
- Device availability and performance, active faults, historical availability, room/AV status, network infrastructure, customer-site connectivity, firmware, configuration, trends, and reporting where verified source capabilities expose them.
- Source links and verified source-supported remote actions.
- Microsoft Entra ID authentication.
- Six fixed application roles.
- Customer-scoped access and future external customer identity readiness.
- Configurable dashboards, widgets, and large-screen rotation.
- Zoho Desk ticket creation and ticket visibility/linking.
- Customer reports, schedules, storage, and download.
- Audit, application health, backups, recovery, updates, and Windows deployment.

### 3.2 Deferred or explicitly out of scope for the initial release

- Public internet exposure.
- The future secure external customer portal; the architecture must support it, but it is a separately authorised phase.
- Custom role creation.
- Automatic email delivery of scheduled reports.
- Two-way Zoho Desk ticket synchronisation.
- Automatic cross-platform device merging or deduplication.
- Invented or undocumented API operations.
- Reimplementing Zoho Desk as an internal ticketing system.
- A first-run setup wizard.
- Excel/CSV import of initial customer hierarchy.

## 4. Confirmed operating context

| Area | Requirement |
|---|---|
| Host | `PRO-UTELOGY-DEMO` |
| Operating system | Windows 11, 64-bit |
| Processor | 12th Gen Intel Core i7-12700 |
| Memory | 8 GB installed; treat as a hard validation constraint, not presumed sufficient |
| Access | Browser on the Prosirius office network |
| Internal address | Internal DNS hostname |
| Users | 10–20 concurrent engineers/users |
| Device scale | 1,000–5,000 monitored devices |
| Internet | Unrestricted outbound connectivity to cloud services |
| Runtime | Continuous Windows service operation, including with no user logged in |
| Default polling | Five minutes |
| Polling override | Configurable by platform, customer, and device, subject to source API limitations |
| Development method | Phased delivery; every phase must be working and testable |
| Coding environment | Claude Code |

## 5. Architecture principles

1. **Modular monolith first.** Prefer a resource-efficient ASP.NET Core application with clear domain and connector module boundaries rather than operationally expensive microservices on an 8 GB host.
2. **Current supported versions.** Use a supported ASP.NET Core LTS release, React with TypeScript, and supported package versions. Record exact versions and lock dependencies during Phase 1.
3. **Database decision gate.** PostgreSQL is the leading recommendation, but the final production database must be selected by an ADR comparing PostgreSQL, SQL Server Express, and SQLite against concurrency, background polling, reporting, backup, maintenance, and the 8 GB constraint. SQLite may be used for tests or local development but must not be silently selected for production without evidence.
4. **One deployable web application where practical.** Serve the built frontend through the backend or an equivalent simple topology to minimise Windows service overhead.
5. **Connector isolation.** Each external platform uses a connector implementing shared contracts for connection tests, discovery, polling, alarm normalisation, source links, capabilities, and health.
6. **Capability-driven UI.** Show actions only when the verified connector reports support, and enforce the same permission and capability checks server-side.
7. **Data ownership separation.** Separate monitoring data, operational configuration, incident references, reporting outputs, and audit records.
8. **No silent simulation.** Test fixtures and mocks are allowed only in tests or an unmistakably labelled development mode. Production must not fabricate devices, alarms, API responses, or successful actions.
9. **No secret leakage.** Secrets never appear in source control, logs, browser responses, report exports, or ordinary settings tables.
10. **Observability by design.** Structured logs, correlation IDs, connector health, job health, metrics, and audit events are required.

## 6. Recommended logical components

- **Web UI:** React + TypeScript, responsive layouts, normal and dark NOC modes.
- **Application/API:** ASP.NET Core REST endpoints and server-rendered/static hosting as appropriate.
- **Authentication/authorisation:** Microsoft Entra ID plus fixed application roles, application permissions, and customer assignments.
- **Operational database:** selected through the Phase 1 ADR.
- **Background workers:** connector polling, report generation, backups, housekeeping, health checks, and notification dispatch.
- **Connector framework:** Utelogy, XiO Cloud, YMCS, MAXHUB, Zoho Desk, and future developer-supplied connector types.
- **Reporting:** PDF and Excel rendering with immutable generated-output metadata.
- **Secret protection:** Windows-compatible encrypted secret store; store references separately from normal configuration.
- **Deployment:** Windows service(s), installation/update scripts or installer, service recovery, rollback, and operator runbooks.

## 7. Data model requirements

The final schema may vary, but it must represent at least:

- Customer, Site, Room, and Device.
- IntegrationType, IntegrationInstance, IntegrationCapability, and IntegrationHealth.
- CustomerIntegrationMapping and source customer/tenant references.
- SourceDevice/MonitoringRecord with stable source identity.
- MonitoringSnapshot or current-state projection.
- Alarm, AlarmOccurrence, severity mapping, lifecycle/source identifiers, and deduplication key.
- Source link and optional verified remote-action capability.
- User, fixed Role, EntraGroupMapping, Permission, UserCustomerAssignment.
- Dashboard, Widget, Layout, display playlist, and rotation interval.
- ZohoCustomerMapping and TicketReference.
- ReportDefinition, ReportSchedule, ReportRun, ReportArtifact, and branding configuration.
- BackupDefinition, BackupRun, UpdatePackage, application setting, and notification configuration.
- AuditEvent, system health sample, job execution, and connector error record.

### 7.1 Identity and duplication rules

- A monitoring record is uniquely identified using source platform, connector instance/tenant, and stable source object ID.
- Do not merge records by device name, serial number, IP address, or model.
- The same physical device monitored by Utelogy and XiO Cloud must appear as two independent monitoring records, each preserving source-specific fields and status.
- Repeated notifications for the same existing alarm must not create additional Zoho tickets. A newly generated alarm may create a new ticket according to that customer's policy.

### 7.2 Monitoring history

- Prefer historical data from source platforms.
- Maintain limited local history only when the source cannot supply the reporting period or required metric.
- Retain that fallback local history for 90 days.
- Where a source supports customer-specific retention configuration, expose it subject to the source's limits.
- Record provenance for every report metric: source, retrieval time, period, and whether it came from source history or local fallback.

## 8. Authentication, roles, and authorisation

### 8.1 Authentication

- Initial access: users in the Prosirius Microsoft Entra tenant.
- Future state: external customer authentication through a secure external portal.
- Map Entra groups to fixed application roles and combine those role grants with application-level customer assignments.
- All authorisation must be enforced by the backend.

### 8.2 Fixed roles

1. System Administrator
2. NOC Manager
3. Senior NOC Engineer
4. NOC Engineer
5. Read-Only User
6. Customer User

No custom roles are required. The exact permission matrix is an approval gate in Phase 1. Seed conservative defaults and document them; do not grant remote actions, integration management, updates, secret management, or unrestricted cross-customer access by default.

### 8.3 Customer scoping

- Access is determined by both role and assigned customers.
- Every customer-bound query, command, export, direct-object lookup, and background operation must enforce tenant/customer scope.
- Customer User is architecturally reserved for future customer-specific access and must never see another customer's data.

## 9. Customer and asset administration

- Initial customers, sites, and rooms are created manually through administration screens.
- Customer onboarding uses individual administration screens, not a guided wizard.
- Administrators can create and manage customer hierarchy, assign engineers, associate connector instances, map source customers, configure alarms, configure reporting, and configure Zoho Desk mapping.
- Devices can be added through verified API discovery or created manually.
- Discovery must present reviewable changes before persistent mapping; it must not silently merge or delete records.

## 10. Monitoring dashboard and NOC experience

### 10.1 Main dashboard

Include all confirmed components:

- Total monitored customers, sites, and devices.
- Online, offline, and warning counts.
- Critical active alarms.
- Open incident/ticket references.
- Customer availability overview.
- Monitoring platform connection status.
- Recent monitoring events.
- Engineer-assigned incident references.
- Customer and site search.

The monitoring domain must be able to represent device availability/health, active faults, historical availability, room and AV-system status, network infrastructure, customer-site connectivity, firmware versions, configuration information, performance trends, and connector-specific metrics that are explicitly verified. A platform that does not expose one of these categories must report the capability as unsupported or unavailable rather than synthesize it.

### 10.2 Layout and display

- Modern enterprise interface for normal use.
- Dedicated dark NOC monitoring view.
- User-customisable widgets and layouts.
- Large-screen mode with automatic rotation and configurable intervals.
- Rotation views: overall NOC, customer monitoring, critical alarms, active incidents, and platform connectivity.
- Configurable Prosirius-default branding with customer branding available for reports.

### 10.3 Alarm model

- Normalised severities: **Critical**, **Warning**, **Information**.
- Each connector must use a documented mapping from source severity to Prosirius severity while retaining the original source severity.
- Distinguish device outage from connector/platform communication failure.
- On connector failure, show an integration-disconnected warning. Do not create a Zoho ticket solely because the connector disconnected, and do not present cached device status as current.
- The system may show a clearly labelled last-successful-sync timestamp and unavailable/unknown live state, but must exclude stale status from current operational totals.

### 10.4 Notifications

- Notification channels are configurable by customer and severity.
- Supported targets are dashboard, email, and Microsoft Teams, but each outbound channel requires verified configuration, secure credentials, failure handling, throttling, and audit.
- Do not invent delivery integrations; an unconfigured channel must be visibly unavailable.

## 11. Platform integrations

### 11.1 Shared connector requirements

Every connector must support, where verified by official/current documentation:

- Administrator configuration form.
- Secure credential reference.
- Connection test.
- Customer/tenant mapping.
- Device discovery and incremental synchronisation.
- Selectable monitoring fields.
- Polling configuration and source-limit validation.
- Health status, last success, next run, failure count, and error summary.
- Pagination, retries with bounded exponential backoff, rate-limit handling, timeouts, cancellation, and idempotency.
- Stable source identifiers and source links.
- Contract tests and redacted diagnostic logs.
- A capability manifest declaring what the connector actually supports.

A new connector type requires developer work. Administrators configure instances of already supported connector types; they do not create arbitrary API connectors from the UI.

### 11.2 Utelogy Cloud — first working integration

- Environment: Utelogy Cloud MSP dashboard, with multiple customers and separate environments represented.
- Access: confirmed REST API access; actual endpoints, authentication, pagination, limits, and fields require verified documentation.
- Scope: selected monitoring information, device discovery, live status, alarms, customer mapping, source history where available, connector health, and configurable polling.
- Actions: direct actions only if verified by the API and allowed by role; otherwise provide source-platform access.
- Do not guess the initially selected field list. Make it administrator-selectable from verified connector capabilities.

### 11.3 Crestron XiO Cloud

- One Prosirius account managing multiple customers.
- Portal access exists; API access is not yet configured.
- Retrieve all monitoring information supported by verified API access.
- Remote workflow: monitoring in the NOC platform with direct links to XiO Cloud; no assumed direct management.

### 11.4 Yealink YMCS

- One MSP dashboard managing multiple customers.
- Portal access exists; API access is not yet configured.
- Retrieve all monitoring information supported by the verified API.
- Remote workflow: monitoring with direct links to YMCS; no assumed direct management.

### 11.5 MAXHUB Pivot Plus

- Separate accounts per customer.
- API access is reported as available but must still be verified technically.
- Retrieve all monitoring information available through the supported integration.
- Remote workflow: monitoring with direct links to Pivot Plus; no assumed direct management.

## 12. Zoho Desk integration

- One Prosirius Zoho Desk organisation supports multiple customers.
- Customer mapping: attempt name-based matching, but require administrator verification before activation.
- Ticket creation mode is configurable per customer; support manual and/or automatic creation according to policy.
- Each newly generated alarm may create its own ticket. Repeated notifications for the same existing alarm do not create duplicate tickets.
- The NOC application displays ticket information and provides a direct Zoho Desk link.
- Ticket assignment from the NOC workflow opens the ticket in Zoho Desk for assignment; it does not perform unapproved two-way synchronisation.
- Retain alarm-to-ticket references and audited creation attempts.
- Do not build an internal ticket-status authority that competes with Zoho Desk.

## 13. Reporting

### 13.1 Outputs and content

- PDF and Excel.
- Customer and user-selectable reporting period.
- Executive summary.
- Overall customer availability.
- Availability by site, room, and device.
- Incident history and statistics.
- Response and resolution times.
- Recurring problems.
- Device health trends.
- Firmware compliance.
- Recommendations and observations.
- Prosirius and customer branding.

### 13.2 Scheduling and delivery

- Manual generation and fully configurable schedules.
- Scheduled reports are generated, stored, and available for authorised download.
- No automatic report email delivery.
- Report artefacts must be access-controlled, immutable after completion, checksummed, auditable, and subject to a documented retention policy.
- Failed or partial source retrieval must be explicit in the report; never substitute invented values.

## 14. Security and audit

- Use secure defaults, input validation, output encoding, CSRF protections where applicable, safe CORS, security headers, and least privilege.
- Encrypt connector secrets separately from ordinary application settings using a Windows-compatible protected secret mechanism.
- Redact credentials, tokens, personal data, customer-sensitive payloads, and connection strings from logs.
- Use HTTPS on the internal DNS hostname. The certificate and binding method are an infrastructure decision to document during deployment; do not silently fall back to production HTTP.
- Protect against cross-customer object reference attacks and export leakage.
- Validate update packages before installation; require signing or an equivalent integrity/trust mechanism, maintenance mode, rollback, and audit.
- Audit: successful and failed logins; integration changes; role/group/customer assignment changes; ticket creation and assignment workflow; remote actions; report generation/download; application errors; backup/restore; update operations; and security-sensitive settings changes.

## 15. Backup, recovery, updates, and self-monitoring

### 15.1 Backups

- Configurable schedules and multiple administrator-configured destinations.
- Back up the selected database, application configuration, integration configuration/secret references, mappings, role/customer assignments, report templates/definitions, and required report artefacts.
- Concrete destinations must be selected during deployment; support an extensible destination interface and verify every configured target.
- Encrypt backups, record checksums, define retention, and perform restore tests.

### 15.2 Recovery

- Start automatically with Windows.
- Restart after failure using Windows service recovery.
- Resume safe/idempotent monitoring jobs after restart.
- Notify administrators about interruptions and recovery.
- Provide runbooks for service restart, database restore, connector reauthentication, and rollback.

### 15.3 Updates

- Administrators upload update packages through the dashboard.
- Update flow must validate package integrity/trust, check compatibility, back up state, stop jobs safely, apply migrations transactionally, restart, verify health, and roll back on failure.
- Never execute arbitrary uploaded content.

### 15.4 Self-monitoring

Monitor and display:

- CPU and RAM utilisation.
- Disk capacity and free space.
- Database health.
- Connector and background service health.
- Application uptime.
- Failed API requests.
- Job queue/scheduler health.
- Last successful backup and restore-test status.

## 16. Non-functional requirements

### 16.1 Performance and capacity

- Validate 10–20 concurrent users and 1,000–5,000 devices.
- Respect per-connector API quotas and avoid synchronized polling spikes.
- Measure steady-state memory, CPU, database size, report-job impact, and recovery time on the target host.
- Define an explicit capacity threshold and scale-up recommendation if 8 GB cannot meet acceptance criteria.

### 16.2 Reliability

- Idempotent polling and ticket creation.
- Bounded retries; no infinite retry loops.
- Isolation so one failing connector does not stop others.
- Cancellation and graceful shutdown.
- Database migrations are versioned and reversible where feasible.

### 16.3 Accessibility and usability

- Keyboard-accessible navigation, visible focus, semantic status text, and colour-independent alarm cues.
- Responsive layouts for workstations and large screens.
- Search, filtering, sorting, saved layout behaviour, and clear empty/error/loading states.

### 16.4 Maintainability

- Layered modular structure, documented connector contracts, ADRs, API documentation, and operator/developer runbooks.
- Automated formatting, linting, static analysis, unit tests, integration tests, and end-to-end smoke tests.
- Dependency and secret scanning in CI or the local validation pipeline.

## 17. Testing strategy

Required automated and manual test layers:

1. Domain/unit tests for severity mapping, scoping, deduplication, polling schedules, and reporting calculations.
2. Authorisation tests for all roles, assigned customers, and direct-object access.
3. Connector contract tests using redacted recorded fixtures or vendor sandboxes based on verified documentation.
4. Database integration and migration tests.
5. Browser end-to-end tests for authentication, administration, dashboards, reporting, and large-screen mode.
6. Failure tests for rate limits, timeouts, expired tokens, malformed payloads, connector outages, Windows restart, database loss, partial report data, and failed updates.
7. Backup and restore tests.
8. Performance tests at the target device and concurrency range.
9. Security tests for secret exposure, injection, CSRF, access control, malicious files, and update-package handling.

A phase is not complete while tests are skipped without a documented blocker.

## 18. Global acceptance criteria

The system is release-ready only when:

- Entra authentication and backend authorisation pass role/customer isolation tests.
- The selected database and deployment topology have a documented ADR and pass target-host capacity tests.
- Utelogy works against verified API documentation and real/sandbox credentials supplied outside source control.
- Unconfigured connectors show a truthful unavailable/not-configured state rather than simulated success.
- Cross-source monitoring records remain independent.
- Connector failures show warnings and current status becomes unavailable/unknown rather than stale-current.
- Alarm-to-ticket deduplication satisfies the new-alarm/repeated-notification rule.
- Scheduled reports are stored and downloadable but not emailed.
- Windows service recovery restores monitoring and records/notifies the interruption.
- Backup restore has been demonstrated.
- No credentials or sensitive payloads appear in logs, code, exports, or browser responses.
- All high-severity security findings and release-blocking test failures are resolved.

## 19. Open verification and approval gates

These are dependencies, not permission to invent values:

1. Official/current API documentation and test credentials for Utelogy.
2. Exact Utelogy field selection and verified remote-action list.
3. XiO Cloud API enablement, documentation, credentials, limits, and source-link format.
4. YMCS API enablement, documentation, credentials, limits, and source-link format.
5. MAXHUB Pivot Plus API documentation, authentication, limits, and account-level access validation.
6. Zoho Desk API documentation, OAuth setup, ticket field mappings, and customer/account matching fields.
7. Entra tenant/app registration values and approved group-to-role mappings.
8. Approval of the conservative fixed-role permission matrix.
9. Final production database decision after benchmark/ADR.
10. Internal DNS name, certificate method, service identity, firewall rules, and installation privileges.
11. Backup destinations, credentials, retention, and administrator notification channel.
12. Report artefact retention and branding assets.
13. Source API quotas and minimum legal polling intervals.

If a gate is missing, implement interfaces, validation, tests, and a truthful not-configured state; do not fabricate production behaviour.

## 20. Delivery phases

1. Foundation, architecture, authentication, administration, database decision, dashboards, and Windows skeleton.
2. Utelogy integration and live monitoring.
3. Crestron XiO Cloud integration.
4. Yealink YMCS integration.
5. MAXHUB Pivot Plus integration.
6. Zoho Desk integration and alarm-to-ticket workflow.
7. Reporting, schedules, storage, PDF/Excel, and branding.
8. NOC display, notifications, health, backup/recovery, updates, performance, security, and production deployment.
9. Future external customer portal — deferred until separately authorised.

Each phase must leave the repository buildable, tested, documented, and deployable as a coherent increment.

## 21. Decision traceability — Questions 1–80

This ledger preserves the confirmed requirement choices. Later clarifications take precedence where noted.

| Q | Confirmed decision |
|---:|---|
| 1 | Browser access on the Prosirius office network. |
| 2 | Host on the Windows 11 PC `PRO-UTELOGY-DEMO`; i7-12700, 8 GB RAM, x64. |
| 3 | Design for 10–20 simultaneous users. |
| 4 | Microsoft Entra ID authentication. |
| 5 | Support all listed monitoring categories, subject to verified source capabilities. |
| 6 | Customer → Site → Room → Device. |
| 7 | Five-minute default refresh, adjustable. |
| 8 | Support all proposed engineer interactions, controlled by assigned rights; managers report per customer. |
| 9 | Utelogy Cloud. |
| 10 | Utelogy REST API. |
| 11 | MSP dashboard supporting multiple customers and separate environments. |
| 12 | Administrator-selected Utelogy monitoring information. |
| 13 | Direct actions and source-platform access according to permissions and verified capabilities. |
| 14 | Source-based history; customer-configurable retention where supported. |
| 15 | PDF and Excel; selectable customer/period; uptime and incident statistics; Prosirius and customer branding; manual and scheduled generation. |
| 16 | One Prosirius XiO Cloud account managing multiple customers. |
| 17 | XiO portal access; API not configured. |
| 18 | All XiO information supported by the verified API. |
| 19 | Monitor in the NOC platform and link to XiO Cloud. |
| 20 | One YMCS MSP dashboard managing multiple customers. |
| 21 | YMCS portal access; API not configured. |
| 22 | All YMCS information supported by the verified API. |
| 23 | Monitor in the NOC platform and link to YMCS. |
| 24 | Separate MAXHUB Pivot Plus account per customer. |
| 25 | MAXHUB API access reported available, subject to technical verification. |
| 26 | All monitoring information available through the supported MAXHUB integration. |
| 27 | Monitor in the NOC platform and link to Pivot Plus. |
| 28 | Administrators manage instances of supported connector types through the application. |
| 29 | Include all proposed main-dashboard components. |
| 30 | Hybrid appearance: modern enterprise UI plus dark NOC view. |
| 31 | Support engineer workstations and large NOC screens. |
| 32 | Critical, Warning, Information severity model. |
| 33 | All proposed incident functions, with Zoho Desk managing ticket workflow. |
| 34 | Notification channels configurable per customer and severity. |
| 35 | Use all six proposed fixed roles; no custom roles. |
| 36 | Include all proposed report content. |
| 37 | On integration failure, display an integration-disconnected warning. |
| 38 | One Prosirius Zoho Desk organisation supporting multiple customers. |
| 39 | Ticket creation configurable per customer. |
| 40 | Display ticket information and link to Zoho Desk. |
| 41 | Each newly generated alarm may create a ticket; Question 72 prevents repeat-notification duplicates. |
| 42 | Assignment starts from the NOC workflow; Question 71 clarifies that it opens Zoho Desk. |
| 43 | Propose automatic customer matches and require administrator verification. |
| 44 | Evaluate the database before final selection. |
| 45 | Prefer source history; Questions 73 and 75 add a limited 90-day local fallback only when needed. |
| 46 | Design for 1,000–5,000 devices. |
| 47 | Run continuously as a Windows service with no logged-in user required. |
| 48 | Configurable backup schedules. |
| 49 | Automatic large-screen rotation with configurable intervals. |
| 50 | Future secure external customer portal. |
| 51 | Prosirius tenant users initially; external customer authentication later. |
| 52 | Combine Entra groups with application-level permissions. |
| 53 | Customer access determined by role and assigned customers. |
| 54 | Administrators manage credentials through the dashboard; encrypt secrets separately. |
| 55 | Audit all proposed categories. |
| 56 | Use an internal DNS hostname. |
| 57 | Administrators upload application update packages through the dashboard. |
| 58 | Use multiple backup destinations. |
| 59 | Monitor all proposed host, application, database, integration, and job-health signals. |
| 60 | Restart, restore monitoring, and notify administrators after interruption. |
| 61 | Recommend the technology stack from the requirements. |
| 62 | Recommend the most reliable Windows deployment. |
| 63 | Host has unrestricted outbound internet access. |
| 64 | Integration setup includes form, test, mapping, field selection, health, and refresh control. |
| 65 | Polling configurable by platform, customer, and device, subject to API limits. |
| 66 | Customer onboarding through individual administration screens. |
| 67 | Devices added through automatic API discovery and manual creation. |
| 68 | User-customisable widgets and layouts. |
| 69 | Fully configurable report schedules; Question 74 resolves delivery. |
| 70 | Phased development. |
| 71 | Ticket assignment opens the ticket in Zoho Desk. |
| 72 | Repeated notifications for the same existing alarm do not create additional tickets. |
| 73 | Maintain limited local history where a source cannot provide it. |
| 74 | Scheduled reports are stored for download and are not emailed automatically. |
| 75 | Retain fallback local monitoring history for 90 days. |
| 76 | First working integration is Utelogy. |
| 77 | Populate initial customers, sites, and rooms manually through administration screens. |
| 78 | Configurable branding with Prosirius as default. |
| 79 | Manual configuration; no first-run wizard. |
| 80 | Execute development with Claude Code. |
