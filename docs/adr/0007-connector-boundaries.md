# ADR 0007 — Connector boundaries and capability gating

- **Status:** Accepted (Phase 1)
- **Date:** 2026-12-08
- **Requirements:** Master §5.5, §5.6, §5.8, §7.1, §11, §12, §19; CLAUDE.md ("do not invent API functionality or use simulated monitoring data as though it were live")

## Decision

- Each external platform (Utelogy, Crestron XiO Cloud, Yealink YMCS, MAXHUB Pivot Plus, Zoho Desk) is a separate connector that implements `IMonitoringConnector` in `Prosirius.Noc.Connectors.Abstractions`. The interface covers connection test, tenant discovery, device discovery, polling, and source-link construction. Each connector ships a `ConnectorManifest` that declares every capability as `Verified`, `Unverified` or `NotSupported`, together with its documented minimum polling interval.
- **Evidence gate:** a capability can be `Verified` only when it is backed by official, current vendor documentation recorded in `docs/integrations/<vendor>.md`. In Phase 1 **no connector is implemented**. Every manifest uses `ConnectorManifest.AwaitingDocumentation`, so every capability is `Unverified`.
- The server refuses to enable an integration instance whose type has no implementation (`IntegrationService`). The UI shows such instances as **Not configured**.
- Calling an unsupported capability throws `CapabilityNotSupportedException`. Callers must not fall back to guessed behaviour.
- **Identity:** a monitoring record is identified by `SourceIdentity(platform, connector instance, source tenant, source object id)` with exact, case-sensitive matching and a unique database index. **Records are never merged by name, serial, model, MAC or IP.** The same physical device seen by two platforms produces two records.
- **Normalisation rules live in the domain, not in connectors:**
  - Severity mapping (`SeverityMapper`): unmapped source severities stay unmapped and are flagged. They are never guessed.
  - Live state (`LiveStateEvaluator`): data older than two polling intervals is `Stale`, and a disconnected or unconfigured integration yields `Unknown`, never stale-current.
  - Polling interval resolution (`PollingIntervalResolver`).
- **Alarm deduplication key:** source identity + source alarm id (escaped). This lets Phase 6 tell a repeated notification apart from a new alarm.

## Consequences

- Phase 2+ connectors plug in through `IConnectorCatalog` without changing domain or UI contracts.
- Contract tests per connector use redacted recorded fixtures or vendor sandboxes only. Fixtures exist only in test projects.
- The dashboard reports `NotConfigured` with null values until a verified connector exists. It never shows zeros that look like real measurements.
