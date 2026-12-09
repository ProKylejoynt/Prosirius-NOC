# ADR 0001 — Application topology: modular monolith

- **Status:** Accepted (Phase 1)
- **Date:** 2026-12-08
- **Requirements:** Master §5.1, §5.4, §5.7, §6, §16.4

## Context

The platform runs on one 8 GB Windows 11 host. It serves 10–20 users and will poll up to 1,000–5,000 devices across five external platforms. Separate services would each cost memory, an install, monitoring, and a recovery configuration, which is operational overhead with no scaling benefit on a single host.

## Decision

The platform is a **single ASP.NET Core process** (`Prosirius.Noc.Web`) that hosts the REST API, the built React SPA, and background workers. Clear module boundaries are enforced by project references.

| Project | Responsibility | May reference |
|---|---|---|
| `Prosirius.Noc.Domain` | Entities, value objects, invariants (hierarchy, identity, monitoring rules, dashboards, settings). No I/O. | — |
| `Prosirius.Noc.Connectors.Abstractions` | Connector contracts and capability manifests (ADR 0007). | Domain |
| `Prosirius.Noc.Reporting.Abstractions` | Report data provider and renderer contracts with metric provenance. | Domain |
| `Prosirius.Noc.Application` | Use cases, authorisation guards, customer scope, audit, validation. | Domain, abstractions |
| `Prosirius.Noc.Infrastructure` | EF Core persistence, secret protection, connector catalogue, scope state. | Application |
| `Prosirius.Noc.Migrations.Sqlite` / `.PostgreSql` | Provider-specific migrations (ADR 0004). | Infrastructure |
| `Prosirius.Noc.Web` | Hosting, authentication, endpoints, middleware, background services, SPA hosting. | All of the above |
| `web/` | React + TypeScript UI, built into `Prosirius.Noc.Web/wwwroot`. | API over HTTP only |

Data ownership is kept separate within one database: monitoring records and alarms, operational configuration, integration configuration and secrets (secrets in a separate encrypted table, ADR 0006), audit (append-only), and report/backup/update placeholders.

## Consequences

- There is one Windows service to install, monitor and recover (ADR 0009).
- One failing connector must not stop the others. Isolation happens inside the process through per-connector scheduling, bounded retries and cancellation (ADR 0008), not process boundaries.
- If benchmark evidence later shows the single process cannot meet the targets, splitting out a worker process needs a new ADR.
