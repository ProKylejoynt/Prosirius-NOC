using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Application.Integrations;
using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Domain.Integrations;
using Prosirius.Noc.Domain.Monitoring;
using Prosirius.Noc.Domain.Operations;

namespace Prosirius.Noc.Application.Monitoring;

public sealed record PollSummary(
    Guid InstanceId,
    bool Succeeded,
    int Observed,
    int Updated,
    int PendingDiscovery,
    int AlarmsOpened,
    int AlarmsCleared,
    IReadOnlyDictionary<string, int> Warnings,
    string? Error,
    TimeSpan NextInterval);

/// <summary>
/// Polls one integration instance: for each verified customer mapping, asks the connector for current observations
/// and applies them to existing monitoring records by exact source identity (idempotent). New source objects are not
/// created here; they wait for an approved discovery review. A failure marks only this instance Disconnected, which
/// makes its records Unknown through <see cref="LiveStateEvaluator"/>. Must run in an explicit system scope.
/// </summary>
public sealed class PollingService(INocDbContext db, ConnectorRuntime runtime, IAuditWriter audit, TimeProvider clock)
{
    public const string RemovedFromSourceText = "Not returned by the source in the latest poll";
    public const string NoLongerReportedReason = "No longer reported by the source";
    public const string ClearedAtSourceReason = "Cleared at source";

    public static string JobName(Guid instanceId) => $"poll:{instanceId:N}";

    public async Task<PollSummary> PollInstanceAsync(Guid instanceId, CancellationToken ct)
    {
        var instance = await db.IntegrationInstances.SingleOrDefaultAsync(i => i.Id == instanceId, ct)
            ?? throw new InvalidOperationException("Integration instance not found.");
        var connector = runtime.Require(instance);
        var manifest = connector.Manifest;
        var severities = new SeverityMapper(manifest.Severities);
        var now = clock.GetUtcNow().UtcDateTime;
        var interval = await runtime.InstanceIntervalAsync(instance, ct);
        var previousHealth = instance.HealthState;

        var job = new JobExecution { JobName = JobName(instance.Id), StartedUtc = now, Outcome = JobOutcome.Running };
        db.JobExecutions.Add(job);
        instance.LastAttemptUtc = now;
        await db.SaveChangesAsync(ct);

        var totals = new Totals();
        try
        {
            var mappings = await db.CustomerIntegrationMappings.AsNoTracking()
                .Where(m => m.IntegrationInstanceId == instance.Id && m.IsVerified)
                .OrderBy(m => m.SourceTenantReference).ToListAsync(ct);
            if (mappings.Count == 0)
            {
                instance.HealthState = IntegrationHealthState.Unknown;
                instance.LastErrorSummary = "No verified customer mapping: nothing is polled.";
                Finish(job, JobOutcome.Succeeded, instance.LastErrorSummary);
                ScheduleNext(instance, interval, now);
                await db.SaveChangesAsync(ct);
                return totals.Summary(instance.Id, true, null, interval);
            }

            var context = runtime.ContextFor(instance);
            foreach (var mapping in mappings)
            {
                var tracked = await db.Alarms.AsNoTracking()
                    .Where(a => a.State == AlarmState.Active)
                    .Join(db.MonitoringRecords.Where(r => r.IntegrationInstanceId == instance.Id && r.SourceTenantId == mapping.SourceTenantReference), a => a.MonitoringRecordId, r => r.Id, (a, r) => new TrackedAlarm(a.SourceAlarmId, a.RaisedUtc))
                    .ToListAsync(ct);
                var result = await connector.PollAsync(context, mapping.SourceTenantReference, new PollRequest(tracked), ct);
                await ApplyAsync(instance, mapping, result, severities, totals, ct);
                await db.SaveChangesAsync(ct);
            }

            instance.HealthState = totals.Warnings.Count > 0 ? IntegrationHealthState.Degraded : IntegrationHealthState.Healthy;
            instance.LastSuccessUtc = clock.GetUtcNow().UtcDateTime;
            instance.ConsecutiveFailureCount = 0;
            var warningText = ConnectorRuntime.DescribeWarnings(totals.Warnings);
            instance.LastErrorSummary = warningText.Length == 0 ? null : ConnectorRuntime.Truncate(warningText, ConnectorRuntime.MaxErrorLength);
            Finish(job, JobOutcome.Succeeded, instance.LastErrorSummary);
            ScheduleNext(instance, interval, now);
            await PurgeFallbackHistoryAsync(now, ct);
            AuditHealthChange(instance, previousHealth);
            await db.SaveChangesAsync(ct);
            return totals.Summary(instance.Id, true, null, interval);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await RecordFailureAsync(instance.Id, job.Id, JobOutcome.Cancelled, "Cancelled by service shutdown.", null, interval, now);
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var error = ConnectorRuntime.DescribeFailure(ex);
            var backoff = Backoff(interval, instance.ConsecutiveFailureCount + 1);
            await RecordFailureAsync(instance.Id, job.Id, JobOutcome.Failed, error, previousHealth, backoff, now);
            return totals.Summary(instance.Id, false, error, backoff);
        }
    }

    /// <summary>Failed polls retry sooner than doubling forever: interval × 2^(n-1), capped at 30 minutes, never below the interval.</summary>
    public static TimeSpan Backoff(TimeSpan interval, int consecutiveFailures)
    {
        var factor = Math.Pow(2, Math.Clamp(consecutiveFailures - 1, 0, 6));
        var candidate = TimeSpan.FromSeconds(interval.TotalSeconds * factor);
        var cap = TimeSpan.FromMinutes(30);
        return candidate > cap ? (interval > cap ? interval : cap) : candidate;
    }

    private async Task ApplyAsync(IntegrationInstance instance, Domain.Integrations.CustomerIntegrationMapping mapping, PollResult result, SeverityMapper severities, Totals totals, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var (key, count) in result.Warnings)
        {
            totals.Warnings[key] = totals.Warnings.GetValueOrDefault(key) + count;
        }

        var records = await db.MonitoringRecords
            .Where(r => r.IntegrationInstanceId == instance.Id && r.SourceTenantId == mapping.SourceTenantReference)
            .ToListAsync(ct);
        var byObject = records.ToDictionary(r => r.SourceObjectId, StringComparer.Ordinal);
        var recordIds = records.Select(r => r.Id).ToList();
        var alarms = await db.Alarms.Where(a => recordIds.Contains(a.MonitoringRecordId)).ToListAsync(ct);
        var alarmsByKey = alarms.ToDictionary(a => a.DeduplicationKey, StringComparer.Ordinal);

        var seen = new HashSet<Guid>();
        foreach (var observation in result.Observations)
        {
            totals.Observed++;
            if (!byObject.TryGetValue(observation.SourceObjectId, out var record) || record.RetiredUtc is not null)
            {
                totals.PendingDiscovery++;
                continue;
            }

            if (record.CustomerId != mapping.CustomerId)
            {
                totals.Warnings["records-owned-by-another-customer"] = totals.Warnings.GetValueOrDefault("records-owned-by-another-customer") + 1;
                continue;
            }

            seen.Add(record.Id);
            SetState(record, observation.State, observation.SourceStateText, observation.ObservedUtc);
            totals.Updated++;

            foreach (var observed in observation.Alarms)
            {
                var mapped = severities.Map(observed.SourceSeverity);
                if (!mapped.IsMapped)
                {
                    totals.Warnings["unmapped-severity"] = totals.Warnings.GetValueOrDefault("unmapped-severity") + 1;
                    continue;
                }

                var key = Alarm.BuildDeduplicationKey(record.Identity, observed.SourceAlarmId);
                if (alarmsByKey.TryGetValue(key, out var alarm))
                {
                    if (observed.IsActive)
                    {
                        if (alarm.State == AlarmState.Cleared)
                        {
                            alarm.State = AlarmState.Active;
                            alarm.ClearedUtc = null;
                            alarm.ClearedReason = null;
                            alarm.NotificationCount++;
                            alarm.LastNotifiedUtc = now;
                            totals.Opened++;
                        }

                        Update(alarm, observed, mapped);
                    }
                    else if (alarm.State == AlarmState.Active)
                    {
                        Update(alarm, observed, mapped);
                        alarm.State = AlarmState.Cleared;
                        alarm.ClearedUtc = observed.ClearedUtc ?? now;
                        alarm.ClearedReason = ClearedAtSourceReason;
                        totals.Cleared++;
                    }
                }
                else if (observed.IsActive)
                {
                    alarm = new Alarm
                    {
                        CustomerId = record.CustomerId,
                        MonitoringRecordId = record.Id,
                        SourceAlarmId = observed.SourceAlarmId,
                        DeduplicationKey = key,
                        RaisedUtc = observed.RaisedUtc,
                        LastNotifiedUtc = now,
                        State = AlarmState.Active,
                    };
                    Update(alarm, observed, mapped);
                    db.Alarms.Add(alarm);
                    alarmsByKey[key] = alarm;
                    totals.Opened++;
                }
            }
        }

        foreach (var record in records.Where(r => r.RetiredUtc is null && r.CustomerId == mapping.CustomerId && !seen.Contains(r.Id)))
        {
            SetState(record, LiveState.Unknown, RemovedFromSourceText, now);
        }

        if (result.NoLongerReportedAlarmIds.Count > 0)
        {
            var gone = result.NoLongerReportedAlarmIds.ToHashSet(StringComparer.Ordinal);
            foreach (var alarm in alarms.Where(a => a.State == AlarmState.Active && gone.Contains(a.SourceAlarmId)))
            {
                alarm.State = AlarmState.Cleared;
                alarm.ClearedUtc = now;
                alarm.ClearedReason = NoLongerReportedReason;
                totals.Cleared++;
            }
        }
    }

    private void SetState(MonitoringRecord record, LiveState state, string? text, DateTime observedUtc)
    {
        if (record.ReportedState != state || record.LastSuccessfulSyncUtc is null)
        {
            db.StateChanges.Add(new StateChange
            {
                CustomerId = record.CustomerId,
                MonitoringRecordId = record.Id,
                FromState = record.LastSuccessfulSyncUtc is null ? LiveState.Unknown : record.ReportedState,
                ToState = state,
                SourceStateText = text is null ? null : ConnectorRuntime.Truncate(text, 200),
                ChangedUtc = observedUtc,
            });
        }

        record.ReportedState = state;
        record.SourceStateText = text is null ? null : ConnectorRuntime.Truncate(text, 200);
        record.LastSuccessfulSyncUtc = observedUtc;
    }

    private static void Update(Alarm alarm, ObservedAlarm observed, SeverityMappingResult mapped)
    {
        alarm.Severity = mapped.Severity!.Value;
        alarm.SourceSeverity = ConnectorRuntime.Truncate(observed.SourceSeverity, 100);
        alarm.SeverityMappingEvidence = ConnectorRuntime.Truncate(mapped.Evidence, 500);
        alarm.Summary = ConnectorRuntime.Truncate(observed.Summary, 1000);
        alarm.AcknowledgedAtSource = observed.Acknowledged;
        alarm.AcknowledgedBy = observed.Acknowledged && observed.AcknowledgedBy is { } by ? ConnectorRuntime.Truncate(by, 200) : alarm.AcknowledgedAtSource ? alarm.AcknowledgedBy : null;
        alarm.AcknowledgedUtc = observed.Acknowledged ? observed.AcknowledgedUtc ?? alarm.AcknowledgedUtc : null;
    }

    private static void ScheduleNext(IntegrationInstance instance, TimeSpan interval, DateTime startedUtc)
    {
        // Jitter spreads instances so polls do not synchronise (ADR 0008): up to 10% of the interval, max 30 s.
        var jitterSeconds = Random.Shared.NextDouble() * Math.Min(30, interval.TotalSeconds * 0.1);
        instance.NextRunUtc = startedUtc + interval + TimeSpan.FromSeconds(jitterSeconds);
    }

    private void Finish(JobExecution job, JobOutcome outcome, string? summary)
    {
        job.Outcome = outcome;
        job.FinishedUtc = clock.GetUtcNow().UtcDateTime;
        job.ErrorSummary = summary is null ? null : ConnectorRuntime.Truncate(summary, 1000);
    }

    private void AuditHealthChange(IntegrationInstance instance, IntegrationHealthState? previous)
    {
        if (previous is null || previous == instance.HealthState)
        {
            return;
        }

        audit.Stage(new AuditEntry(
            AuditCategories.Integration,
            "instance.health-changed",
            instance.HealthState == IntegrationHealthState.Disconnected ? AuditOutcome.Failure : AuditOutcome.Success,
            "IntegrationInstance",
            instance.Id.ToString(),
            null,
            new { from = previous.ToString(), to = instance.HealthState.ToString(), summary = instance.LastErrorSummary }));
    }

    private async Task RecordFailureAsync(Guid instanceId, Guid jobId, JobOutcome outcome, string error, IntegrationHealthState? previousHealth, TimeSpan nextIn, DateTime startedUtc)
    {
        // Discard partial changes from the failed run; persisted state stays as of the last successful mapping.
        if (db is DbContext context)
        {
            context.ChangeTracker.Clear();
        }

        var instance = await db.IntegrationInstances.SingleAsync(i => i.Id == instanceId, CancellationToken.None);
        var job = await db.JobExecutions.SingleOrDefaultAsync(j => j.Id == jobId, CancellationToken.None);
        if (job is not null)
        {
            Finish(job, outcome, error);
        }

        if (outcome == JobOutcome.Failed)
        {
            instance.HealthState = IntegrationHealthState.Disconnected;
            instance.ConsecutiveFailureCount++;
            instance.LastErrorSummary = ConnectorRuntime.Truncate(error, ConnectorRuntime.MaxErrorLength);
            AuditHealthChange(instance, previousHealth);
        }

        instance.NextRunUtc = startedUtc + nextIn;
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private async Task PurgeFallbackHistoryAsync(DateTime now, CancellationToken ct)
    {
        var cutoff = now.AddDays(-StateChange.RetentionDays);
        await db.StateChanges.Where(s => s.ChangedUtc < cutoff).ExecuteDeleteAsync(ct);
    }

    private sealed class Totals
    {
        public int Observed { get; set; }
        public int Updated { get; set; }
        public int PendingDiscovery { get; set; }
        public int Opened { get; set; }
        public int Cleared { get; set; }
        public Dictionary<string, int> Warnings { get; } = new(StringComparer.Ordinal);

        public PollSummary Summary(Guid id, bool ok, string? error, TimeSpan next) =>
            new(id, ok, Observed, Updated, PendingDiscovery, Opened, Cleared, Warnings, error, next);
    }
}
