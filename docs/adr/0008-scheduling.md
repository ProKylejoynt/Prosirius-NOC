# ADR 0008 — Background scheduling

- **Status:** Accepted (Phase 1 skeleton; connector job execution implemented in Phase 2, 2026-12-09)
- **Date:** 2026-12-08
- **Requirements:** Master §4 (polling), §15.2, §15.4, §16.2; Q7, Q65

## Decision

- Use **in-process hosted services** (`BackgroundService` with `PeriodicTimer`) inside the single service process. No external scheduler, message broker or Windows Task Scheduler entries.
- `MonitoringSchedulerService` ticks every 30 s in an explicit, audited **system customer scope**. In Phase 1 it only counts enabled instances that have implementations (always 0) and records a heartbeat. The heartbeat is visible on the System status page, so a stalled scheduler can be detected.
- Polling interval precedence (`PollingIntervalResolver`): **device > customer > platform > default (300 s)**. The result is bounded to 60–86,400 s and never below the connector's documented minimum.
- **Rules for Phase 2+ connector jobs:**
  - One job per integration instance, run with bounded concurrency.
  - Start times are jittered to avoid synchronised spikes.
  - Every call has a timeout. Retries are bounded with exponential backoff, and there are no infinite loops.
  - Cancellation is honoured on shutdown.
  - Upserts by source identity make jobs idempotent.
  - A failing connector marks only its own instance `Disconnected` and its records `Unknown`. Other connectors keep running.
  - Each run writes a `JobExecution` record.
- A failing tick is logged and retried on the next tick. It never terminates the service.
- **Phase 2 implementation (`Background/MonitoringScheduler.cs`, `PollingService`):**
  - Due instances are polled every 30 s tick, at most 2 at a time.
  - One run per instance at a time (overlap protection).
  - Jitter of up to 10 % of the interval, capped at 30 s.
  - Failure backoff is interval × 2^(n−1), capped at 30 min.
  - The instance interval is the shortest of its customer and device overrides (never below the connector minimum), because one API call returns all of an account's devices.
  - Jobs interrupted by a stop are marked `Cancelled` at the next start.
  - Per-instance run statistics appear on the System page.
  - `Monitoring:SchedulerEnabled=false` exists only for automated tests that drive `PollingService` directly.
- Measured polling load: `docs/operations/performance-baseline.md` (Phase 2 section).
- Reports, backups and housekeeping (Phases 7–8) use the same pattern with their own hosted services and `JobExecution` records.

## Consequences

- Scheduling stops when the service stops. Windows service recovery (ADR 0009) restarts it, and idempotent jobs resume safely.
- A future multi-process or high-availability deployment would need distributed locking. That is out of scope for the single-host design.
