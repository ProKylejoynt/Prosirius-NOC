# Zoho Desk — integration evidence

- **Connector type key:** `zoho-desk`
- **Planned phase:** Phase 6
- **Requirements:** Master §12; Q38–Q43, Q71–Q72
- **Evidence status: NONE. Connector not implemented. Live acceptance: Blocked.**

## Required before implementation

Zoho Desk API documentation, OAuth setup, ticket field mappings and customer/account matching fields (§19 gate 6).

## Evidence register

Each endpoint, field, authentication flow, scope, rate limit, pagination rule, source-link format and remote action the connector uses must appear here with its source. Anything not listed here must not be implemented (ADR 0007).

| Item | Kind (endpoint / field / auth / limit / link / action) | Source document and version/date | Section / URL | Verified by / date | Notes |
|---|---|---|---|---|---|
| — | — | *No documentation supplied yet* | — | — | — |

## Current behaviour

- The integration type is registered, and its manifest declares every capability **Unverified** (`ConnectorManifest.AwaitingDocumentation`).
- Administrators can create an instance record, but **cannot enable it**. The server rejects enabling a type with no implementation.
- The UI shows **Not configured**. No data is collected and no values are displayed.
