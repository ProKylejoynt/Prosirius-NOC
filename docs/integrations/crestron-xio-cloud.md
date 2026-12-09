# Crestron XiO Cloud — integration evidence

- **Connector type key:** `crestron-xio-cloud`
- **Planned phase:** Phase 3
- **Requirements:** Master §11.3; Q16–Q19
- **Evidence status: NONE. Connector not implemented. Live acceptance: Blocked.**

## Required before implementation

XiO Cloud API enablement, documentation, credentials, rate limits and source-link format (§19 gate 3). Per Q17 the API is currently **not configured** on the Prosirius account.

## Evidence register

Each endpoint, field, authentication flow, scope, rate limit, pagination rule, source-link format and remote action the connector uses must appear here with its source. Anything not listed here must not be implemented (ADR 0007).

| Item | Kind (endpoint / field / auth / limit / link / action) | Source document and version/date | Section / URL | Verified by / date | Notes |
|---|---|---|---|---|---|
| — | — | *No documentation supplied yet* | — | — | — |

## Current behaviour

- The integration type is registered, and its manifest declares every capability **Unverified** (`ConnectorManifest.AwaitingDocumentation`).
- Administrators can create an instance record, but **cannot enable it**. The server rejects enabling a type with no implementation.
- The UI shows **Not configured**. No data is collected and no values are displayed.
