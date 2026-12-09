# ADR 0004 — Production database selection

- **Status:** **Accepted (2026-12-09).** PostgreSQL is the production database. The target-host benchmark ran on 2026-12-08 (Results below) and Prosirius **approved the acceptance thresholds** on 2026-12-09. Every threshold was met except host free memory (≥ 2 GB), which other software on the host caused. Prosirius chose to **plan a RAM upgrade of the host to 16 GB** (see Decision on the shortfall).
- **Date:** 2026-12-08
- **Requirements:** Master §5.3, §6, §15.1, §16.1, §19 gate 9; Q44.

## Context

The platform runs as a single Windows service on `PRO-UTELOGY-DEMO` (Windows 11 x64, i7-12700, **8 GB RAM**). That host also has to run the service, background polling for 1,000–5,000 devices, report generation, backups, and the operating system. The workload has these traits:

- **Concurrency:** 10–20 interactive users, plus continuous background writers (pollers for up to five connector types, audit, health samples, job records). Writes happen at the same time as reads.
- **Polling volume:** 5,000 devices on a five-minute default interval is about 17 current-state upserts per second on average. Bursts are larger, and connector fan-out is staggered (ADR 0008).
- **Reporting:** aggregate queries over 90-day fallback history (Master §7.2), covering availability per site, room and device, incident statistics, and trends. These must not block polling.
- **Backup/restore:** scheduled, encrypted, checksummed backups to multiple destinations, with restore tests (§15.1–15.2).
- **Migrations:** versioned and transactional, and applied during administrator-uploaded updates with rollback (§15.3).
- **Operations:** no dedicated DBA. Windows-native operation, automatic start, and recovery after a restart.

## Options compared

| Criterion | PostgreSQL | SQL Server Express | SQLite |
|---|---|---|---|
| Concurrent readers + writers | MVCC; readers never block writers. Well suited to pollers and users at the same time. | Good, with row versioning (RCSI) enabled. | One writer at a time per database file. WAL mode allows concurrent readers, but every poller write, audit write and user write is serialised. Lock-timeout risk under bursty polling. |
| Reporting queries | Strong: window functions, partial indexes, BRIN/time-range indexing, table partitioning for history. | Strong SQL. **Edition caps:** buffer pool limited (about 1.4 GB), compute limited to the lesser of 1 socket or 4 cores, and a per-database size cap. Verify current-version limits against Microsoft documentation when deciding. | Adequate SQL, but long aggregate reads compete with the single writer. No parallel query. |
| Migrations | Transactional DDL. A failed migration rolls back cleanly, which suits update rollback (§15.3). | Mostly transactional DDL. | Limited `ALTER TABLE`. EF Core rebuilds tables for many changes. Transactional, but heavier. |
| Backup / restore | `pg_dump` / `pg_restore` (logical, consistent, compressible), plus physical base backups and WAL archiving for point-in-time recovery. Scriptable on Windows. | Native `BACKUP DATABASE`. **Express has no SQL Agent**, so schedules need the app's scheduler or Task Scheduler. | File copy only when quiesced, or the online backup API / `VACUUM INTO`. Simple, but no PITR. |
| Resource footprint (8 GB) | Configurable. `shared_buffers` ≈ 512 MB–1 GB with modest `work_mem` fits beside the service. The benchmark verifies this. | The engine self-manages memory within the Express cap. Footprint is moderate. | Smallest: in-process, no separate service. |
| Windows deployment | Official Windows installer, runs as a Windows service, ships with the PostgreSQL service account. | Native Windows service, familiar to Windows administrators. Licence-free with caps. | Nothing to install. |
| Growth headroom | No edition caps. Scales up on the same or a bigger host. | Hard caps; moving to Standard means licensing cost. | Not intended for multi-user server workloads at this concurrency. |
| EF Core support (this codebase) | **Implemented.** Npgsql provider 10.0.4 and its own migration assembly (`Prosirius.Noc.Migrations.PostgreSql`), generated and checked for model drift by tests. | Not implemented. Needs the provider, a third migration assembly, and test coverage. | **Implemented** for development and tests (`Prosirius.Noc.Migrations.Sqlite`). |

## Decision

1. **Production (provisional): PostgreSQL**, the current supported major version at installation time, installed on the same host as a Windows service, listening on localhost only, and reached through a dedicated least-privilege login.
2. **Development and automated tests: SQLite.** The application **refuses to start with SQLite outside Development/Testing** unless `Database:AllowSqliteInProduction=true` is set explicitly. That flag must stay `false` until a future ADR approves otherwise (enforced in `StartupValidator`).
3. **SQL Server Express is not selected.** Its edition caps (memory, cores, database size) and missing SQL Agent conflict with the 90-day history and reporting requirements. Supporting it would add a third migration stream without a demonstrated benefit. It could be revisited if Prosirius operations require SQL Server for organisational reasons; that would be an explicit new ADR.
4. **The decision becomes final only after** the benchmark below is run on `PRO-UTELOGY-DEMO` (or an equivalent 8 GB host) and meets the acceptance thresholds. If it does not, this ADR is reopened. SQLite is not used as a silent fallback.

## Consequences

- PostgreSQL has to be installed and patched on the host. Installation, service account, localhost binding, and backup tooling are covered in `docs/operations/deployment.md` and `docs/operations/backup-recovery.md`.
- The application provides **both** migration streams. A test checks both against the model (`MigrationTests`), so development on SQLite cannot drift from production.
- Unique constraints (such as the monitoring source identity) are enforced by the database on both providers.
- Production connection-string passwords are never stored in `appsettings*.json`. The start-up validator rejects an inline password outside development (see `configuration.md`).

## Benchmark plan (runnable)

**Status: Run on 2026-12-08** on `PRO-UTELOGY-DEMO`, with PostgreSQL 17.12. Every step uses tools in this repository or standard PostgreSQL tools; nothing is simulated. Deviations from the plan are listed under Results.

### Setup

1. Install PostgreSQL (current supported major) on the target host. Create the role `noc_app` and the database `noc`. Set `shared_buffers=768MB`, `work_mem=16MB`, `maintenance_work_mem=128MB`, `effective_cache_size=2GB`, and `max_connections=50`.
2. Publish the application (`docs/operations/deployment.md`). Configure `Database:Provider=PostgreSql` and put the connection string in the protected `{DataDirectory}\config\secrets.json` (`docs/operations/configuration.md`). Run `Prosirius.Noc.Web.exe --migrate`.
3. Start the application in a **non-production benchmark environment**: `ASPNETCORE_ENVIRONMENT=Development` (this enables the labelled development sign-in personas from `appsettings.Development.json`), overridden with `NOC_Database__Provider=PostgreSql` and `NOC_ConnectionStrings__Noc=<benchmark database>`. Use a throw-away database. Never point it at a production database.

### Load

Run the load harness (`tools/Prosirius.Noc.LoadHarness`, see `docs/operations/load-testing.md`):

- `--devices 1000 --users 10 --duration 120` and `--devices 5000 --users 20 --duration 300`.
- Each scenario seeds a clearly labelled `LOADTEST-` hierarchy through the public API, then runs concurrent dashboard, list, search and detail reads with a share of administrative writes.

**Repeat the identical runs on SQLite** (development host) as the comparison baseline. The Phase 1 SQLite baseline is recorded in `docs/operations/performance-baseline.md`.

### Measure

- p50/p95/p99 latency and error rate per request class (from the harness).
- Process working set and private bytes for `Prosirius.Noc.Web` and the `postgres` processes, sampled every 5 s: `Get-Counter '\Process(*)\Working Set - Private'`. Host free memory: `\Memory\Available MBytes`.
- CPU: `\Processor(_Total)\% Processor Time`.
- Database size: `SELECT pg_database_size('noc')`. Table and index sizes via `pg_total_relation_size`.
- Backup and restore duration for `pg_dump -Fc` / `pg_restore` of the 5,000-device database. The restore goes to a scratch database and is checked with row counts.
- Recovery time: stop the service, start it, then measure time to `/health/ready` = 200.

The Phase 2+ polling write load is added when the first connector is real. Simulated monitoring data is not used to stand in for it in this benchmark.

### Acceptance thresholds (approved by Prosirius, 2026-12-09)

- p95 < 500 ms for dashboard and list reads at 20 users and 5,000 devices. Error rate < 0.1 %.
- Combined service + database private memory < 3 GB at steady state, leaving ≥ 2 GB available on the host.
- CPU at steady state < 40 % averaged over the run.
- Restore of the 5,000-device database < 10 minutes, verified.

If PostgreSQL cannot meet these thresholds within 8 GB, record the measured shortfall and a scale-up recommendation (Master §16.1). Do not lower the thresholds silently.

## Results (2026-12-08, `PRO-UTELOGY-DEMO`)

**Setup as run.**
- PostgreSQL 17.12 (EDB installer), Windows service `postgresql-x64-17`. Login `noc_app` and databases `noc` / `noc_bench` were created by `deploy/windows/New-NocDatabase.ps1`. The connection strings are only in the protected `secrets.json`.
- **Deviation:** the server ran on installer defaults, not the tuning in Setup step 1: `shared_buffers` 128 MB, `work_mem` 4 MB, `maintenance_work_mem` 64 MB, `effective_cache_size` 4 GB, `max_connections` 100. Changing server settings was left to the operator. The defaults already met the latency thresholds.
- `listen_addresses` was `*` during the benchmark; `pg_hba.conf` admitted only 127.0.0.1 and ::1 (scram-sha-256). On 2026-12-09 the operator set it to `localhost` (`ALTER SYSTEM`), as Decision 1 requires. PostgreSQL now listens only on 127.0.0.1:5432 and [::1]:5432.
- The application was the `dotnet publish -c Release` build, run as a console process in the `Development` environment (labelled harness sign-in) against `noc_bench`. The schema was dropped and re-migrated before each scenario. The harness ran on the same host.

| Scenario | Requests | Errors | p95 all / dashboard / device list (ms) | p99 all (ms) | Throughput |
|---|---:|---:|---|---:|---:|
| 1,000 devices, 10 users, 120 s | 4,660 | 0 | 11.4 / 11.7 / 10.8 | 14.3 | 38.8 req/s |
| 5,000 devices, 20 users, 300 s | 23,257 | 0 | 12.0 / 13.3 / 11.2 | 15.5 | 77.5 req/s |

Resources, sampled every 5 s during the load phase (min/avg/max):

| Scenario | PostgreSQL private MB (all processes) | Service private MB | Combined max | Host available MB | Host CPU % |
|---|---|---|---:|---|---|
| 1,000 / 10 | 85 / 86 / 86 | 88 / 95 / 115 | 202 MB | 579 / 772 / 833 | 2 / 5 / 14 |
| 5,000 / 20 | 87 / 139 / 145 | 70 / 83 / 136 | 277 MB | 686 / 823 / 1,166 | 2 / 5 / 8 |

Database size after the 5,000-device run was 14 MB. **Backup/restore:** `pg_dump -Fc` took 0.23 s (736 KB). `pg_restore -j 4` into the emptied benchmark schema took 0.26 s. Row counts were identical before and after (customers 1, sites 20, rooms 500, devices 5,000, audit events 6,683, users 1).

| Threshold (proposed) | Result |
|---|---|
| p95 < 500 ms for dashboard/list reads at 20 users / 5,000 devices; error rate < 0.1 % | **Met:** p95 ≤ 13.3 ms, 0 errors in 23,257 requests |
| Service + database private memory < 3 GB at steady state | **Met:** peak 277 MB |
| ≥ 2 GB available on the host | **Not met:** 579–1,166 MB available. With the NOC stopped the host had about 1.1 GB available. Other resident software uses the rest: Claude desktop about 1.7 GB private, VS Code about 1.1 GB, Power BI Enterprise Gateway about 0.8 GB, Utelogy U-Server about 0.7 GB, Defender about 0.6 GB. Commit was 12.7 of 15.5 GB and memory compression held about 1.1 GB. |
| CPU < 40 % averaged | **Met:** host average about 5 % |
| Restore of the 5,000-device database < 10 minutes, verified | **Met:** 0.26 s, row counts verified |

**Not yet measured:** recovery time as a Windows service (measured with the service install; see `docs/operations/deployment.md`) and connector polling load (Phase 2+, real connectors only).

**Shortfall and recommendation (Master §16.1).** The NOC's own footprint (about 0.3 GB) is small. The free-memory shortfall comes from software sharing the 8 GB host. Options for Prosirius:
1. Re-measure with development tools (Claude desktop, VS Code) closed, because they will not run on the production host.
2. Move the Power BI gateway or U-Server elsewhere.
3. Scale the host to 16 GB.

The threshold has not been lowered.

**Decision on the shortfall (Prosirius, 2026-12-09):** plan an upgrade of `PRO-UTELOGY-DEMO` to **16 GB RAM**.
- Re-measure host free memory after the upgrade (load harness plus the sampling in Measure), and record the result here.
- Until then, the NOC runs on the 8 GB host. Its own footprint is about 0.3 GB, but the host is under memory pressure from other resident software. Watch System status and Windows memory counters.
