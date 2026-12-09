# MAXHUB Pivot Plus — integration evidence

- **Connector type key:** `maxhub-pivot-plus`
- **Planned phase:** Phase 5
- **Requirements:** Master §11.5; Q24–Q27
- **Evidence status: NONE. Connector not implemented. Live acceptance: Blocked.**

## Required before implementation

MAXHUB Pivot Plus API documentation, authentication, limits and account-level access validation (§19 gate 5). Per Q25 access is *reported* available, subject to technical verification.

## Evidence register

Each endpoint, field, authentication flow, scope, rate limit, pagination rule, source-link format and remote action the connector uses must appear here with its source. Anything not listed here must not be implemented (ADR 0007).

| Item | Kind (endpoint / field / auth / limit / link / action) | Source document and version/date | Section / URL | Verified by / date | Notes |
|---|---|---|---|---|---|
| — | — | *No documentation supplied yet* | — | — | — |

## Current behaviour

- The integration type is registered, and its manifest declares every capability **Unverified** (`ConnectorManifest.AwaitingDocumentation`).
- Administrators can create an instance record, but **cannot enable it**. The server rejects enabling a type with no implementation.
- The UI shows **Not configured**. No data is collected and no values are displayed.
