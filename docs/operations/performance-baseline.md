# Phase 1 performance baseline

**Measured:** 2026-12-08. **Status:** SQLite (development provider) baseline, plus the ADR 0004 PostgreSQL 17 benchmark on the same host (section below). The full PostgreSQL threshold assessment is in ADR 0004.

## Environment

| Item | Value |
|---|---|
| Machine | **The target host `PRO-UTELOGY-DEMO`** (12th Gen Intel Core i7-12700, 20 logical processors, 7.7 GB usable RAM). Its NetBIOS name is truncated to `PRO-UTELOGY-DEM`; an earlier draft of this document wrongly called it a different machine. |
| OS | Windows 11 Pro x64 |
| Server build | `dotnet publish -c Release` of `Prosirius.Noc.Web` (.NET 10), run as a console process, `Development` environment (required for the harness's labelled sign-in), loopback HTTP |
| Database | SQLite, fresh file per scenario |
| Client | `tools/Prosirius.Noc.LoadHarness` on the same machine. The client competes for CPU, which makes the results conservative. |
| Data | `LOADTEST-` hierarchy seeded through the public API: 10 devices per room, 25 rooms per site. Hierarchy records only; **no monitoring data exists in Phase 1**, so polling write load is not part of this baseline. |
| Workload | Every virtual user has its own signed-in session (`admin` persona) and 250 ms think time. Request mix: dashboard summary 25 %, device lists 20 %, customer/site/room lists 10 % each, device detail 10 %, search 10 %, device update 5 %. |

## Results

### 1,000 devices, 10 concurrent users, 60 s

Seeding 4 sites, 100 rooms and 1,000 devices took 6.1 s.

| Request | Count | Errors | p50 ms | p95 ms | p99 ms | max ms |
|---|---:|---:|---:|---:|---:|---:|
| dashboard-summary | 576 | 0 | 5.5 | 9.8 | 13.2 | 31.0 |
| devices-list | 482 | 0 | 5.7 | 10.6 | 13.1 | 20.4 |
| customers-list | 273 | 0 | 5.1 | 9.7 | 11.2 | 20.2 |
| sites-list | 201 | 0 | 5.3 | 10.3 | 13.8 | 18.3 |
| rooms-list | 233 | 0 | 6.0 | 10.3 | 13.7 | 15.0 |
| device-detail | 223 | 0 | 4.6 | 8.9 | 10.5 | 12.1 |
| search | 244 | 0 | 5.1 | 10.3 | 12.3 | 26.7 |
| device-update | 117 | 0 | 9.0 | 160.6 | 165.1 | 310.5 |
| **all** | **2,349** | **0** | **5.5** | **10.6** | **14.8** | 310.5 |

Throughput was 39 req/s. Server working set was 128 MB idle and 174/188/213 MB min/avg/max under load; managed heap peaked at 30 MB. Average CPU was 1.1 % of the host. The database was 5.6 MB.

### 5,000 devices, 20 concurrent users, 120 s

Seeding 20 sites, 500 rooms and 5,000 devices took 20.4 s.

| Request | Count | Errors | p50 ms | p95 ms | p99 ms | max ms |
|---|---:|---:|---:|---:|---:|---:|
| dashboard-summary | 2,350 | 0 | 5.9 | 10.7 | 14.9 | 41.5 |
| devices-list | 1,880 | 0 | 5.5 | 10.2 | 13.9 | 26.3 |
| customers-list | 982 | 0 | 5.0 | 9.7 | 12.6 | 27.3 |
| sites-list | 894 | 0 | 5.8 | 10.5 | 14.6 | 26.0 |
| rooms-list | 902 | 0 | 6.1 | 11.0 | 13.3 | 26.1 |
| device-detail | 927 | 0 | 4.2 | 8.5 | 11.6 | 16.1 |
| search | 965 | 0 | 5.1 | 9.3 | 12.7 | 31.7 |
| device-update | 449 | 0 | 8.8 | 163.1 | 311.2 | 466.5 |
| **all** | **9,349** | **0** | **5.5** | **10.8** | **17.8** | 466.5 |

Throughput was 78 req/s. Server working set was 156/165/199 MB min/avg/max (204 MB peak by the OS counter); managed heap peaked at 45 MB. Average CPU was 1.7 % of the host. The database was 9.6 MB.

## PostgreSQL 17 (ADR 0004 benchmark)

Same host, build, harness and workload as above, against PostgreSQL 17.12 on installer defaults (`shared_buffers` 128 MB). Each scenario starts from a freshly migrated `noc_bench` database. Durations follow the ADR plan (120 s and 300 s); the SQLite runs above used 60 s and 120 s.

| Scenario | Requests | Errors | p50 ms | p95 ms | p99 ms | device-update p95 / p99 ms | req/s |
|---|---:|---:|---:|---:|---:|---|---:|
| 1,000 devices, 10 users, 120 s | 4,660 | 0 | 7.6 | 11.4 | 14.3 | 14.2 / 18.1 | 38.8 |
| 5,000 devices, 20 users, 300 s | 23,257 | 0 | 7.7 | 12.0 | 15.5 | 13.8 / 17.6 | 77.5 |

- **Memory:** PostgreSQL private bytes across all its processes peaked at 145 MB, the service at 136 MB, and the two combined at 277 MB.
- **Host free memory:** only 579–1,166 MB was available during the runs, and about 1.1 GB with the NOC stopped, because of other software on the host (ADR 0004 Results).
- **CPU:** about 5 % of the host on average.
- **Database size:** 14 MB at 5,000 devices.
- **Backup/restore:** `pg_dump -Fc` 0.23 s; `pg_restore` 0.26 s with row counts verified.

Compared with SQLite: reads are about 2 ms slower at p50 (a network round trip to a separate server instead of an in-process file). **Writes no longer show the single-writer effect:** device-update p95 falls from about 160 ms to about 14 ms and p99 from 311 ms to 18 ms at 20 users.

## Observations

- Reads stay at about 10 ms p95 from 1,000 to 5,000 devices because every list is paged (maximum 200 rows) and indexed.
- **Writes on SQLite show the single-writer effect:** device-update p95 is about 160 ms and p99 reaches 311 ms at 20 users, against a p50 of about 9 ms. The occasional waits come from serialised writes and audit inserts, plus WAL checkpoints. This happens with only about 4 writes/s and before any polling load. It supports ADR 0004's position against SQLite for production, where connector polling will add continuous writes.
- The process footprint (about 200 MB) is small next to the 8 GB host budget. The real memory question is the database server plus connector polling, which the PostgreSQL benchmark and Phase 2 measure.

## Phase 2: Utelogy polling load

**Measured:** 2026-12-09 on `PRO-UTELOGY-DEMO` (20 logical processors). Test `tests/Prosirius.Noc.IntegrationTests/Load/UtelogyPollingLoadTests.cs` (it runs only when `NOC_POLLING_LOAD` is set).

- **What runs:** the real Utelogy connector code (HTTP client, JSON parsing, retry wrapper), reviewed discovery through the public API, then `PollingService` against a throw-away **SQLite** database.
- **The Utelogy side:** the TEST fake in `tests/Shared/UtelogyFake.cs`, called in-process through an `HttpMessageHandler`. Network latency to the real portal is not included.
- **Data:** synthetic and labelled TEST. Each run has 10 assets per room, active alerts on 10 % of assets, and every 50th room not reporting. On the third poll a third of the alerts are cleared and new ones are raised.
- **Polls:** 5 per size. "Steady" means polls 2–5.

| Assets | Rooms | Active alerts at end | Discovery + apply | First poll | Steady poll (median / max) | CPU per steady poll | Managed heap after | DB file |
|---|---|---|---|---|---|---|---|---|
| 1,000 | 100 | 91 | 0.5 s | 0.36 s | 0.24 / 0.25 s | 0.23 s | 25 MB | 2.1 MB |
| 5,000 | 500 | 458 | 1.7 s | 0.97 s | 0.49 / 0.51 s | 0.73 s | 38 MB | 8.9 MB |

**Reading:**
- At the 300 s minimum interval, one 5,000-asset account uses about 0.25 % of one core on average. Each poll costs less than 1 CPU-second. A first run earlier the same day gave figures within 0.1 s.
- Polling holds the database for well under a second per poll, so on SQLite it does not lengthen the single-writer waits noted above.
- Real polls will be dominated by network time to `portal.utelogy.com`. Utelogy publishes no paging, so each list is one response. The connector caps responses at 64 MB and requests at 30 s.

**Not yet measured:**
- Polling against PostgreSQL (the test host fixture is SQLite-only).
- Response time and size from the real portal: this needs a configured key (live acceptance, `docs/operations/utelogy.md`).

Reproduce:

```powershell
$env:NOC_POLLING_LOAD = '1000,5000'; $env:NOC_POLLING_LOAD_OUT = "$env:TEMP\noc-polling-load.txt"
dotnet test --project tests\Prosirius.Noc.IntegrationTests -c Release -- --filter-class "*UtelogyPollingLoadTests"
```

## Not yet measured (carried to later phases)

- PostgreSQL with the ADR 0004 tuning applied, and a re-measure of host free memory with development tools closed (ADR 0004 Results).
- Report-generation impact and backup/restore times: Phases 7 and 8. Polling against the real Utelogy portal: at live acceptance.
- Recovery time on the target host as a Windows service: needs an elevated install (see the Phase 1 report).

## Reproduce

See `docs/operations/load-testing.md`.
