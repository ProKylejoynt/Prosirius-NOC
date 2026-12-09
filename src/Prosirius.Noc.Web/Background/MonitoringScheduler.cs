using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Monitoring;
using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Domain.Operations;
using Prosirius.Noc.Infrastructure.Persistence;

namespace Prosirius.Noc.Web.Background;

/// <summary>Per-instance polling statistics kept in memory for the system status page.</summary>
public sealed record ConnectorRunStats(Guid InstanceId, DateTime LastRunUtc, bool LastSucceeded, double LastDurationMs, int Observed, int Updated, int PendingDiscovery, int AlarmsOpened, int AlarmsCleared, long TotalRuns, long FailedRuns, string? LastError);

/// <summary>Shared, in-memory scheduler health used by health endpoints and the system status page.</summary>
public sealed class SchedulerState
{
    private readonly ConcurrentDictionary<Guid, ConnectorRunStats> _stats = new();
    private readonly ConcurrentDictionary<Guid, byte> _running = new();
    private long _lastTickTicks;

    public DateTime StartedUtc { get; } = DateTime.UtcNow;

    public DateTime? LastTickUtc => Interlocked.Read(ref _lastTickTicks) is var t && t == 0 ? null : new DateTime(t, DateTimeKind.Utc);

    public int DueConnectorJobs { get; set; }

    public IReadOnlyCollection<ConnectorRunStats> ConnectorStats => _stats.Values.ToList();

    public IReadOnlyCollection<Guid> RunningInstances => _running.Keys.ToList();

    public void Tick(DateTime utc) => Interlocked.Exchange(ref _lastTickTicks, utc.Ticks);

    /// <summary>Overlap protection: returns false when a poll of the instance is already running.</summary>
    public bool TryBeginRun(Guid instanceId) => _running.TryAdd(instanceId, 0);

    public void EndRun(Guid instanceId) => _running.TryRemove(instanceId, out _);

    public void Record(PollSummary summary, DateTime runUtc, double durationMs)
    {
        ArgumentNullException.ThrowIfNull(summary);
        _stats.AddOrUpdate(
            summary.InstanceId,
            _ => Build(summary, runUtc, durationMs, 1, summary.Succeeded ? 0 : 1),
            (_, previous) => Build(summary, runUtc, durationMs, previous.TotalRuns + 1, previous.FailedRuns + (summary.Succeeded ? 0 : 1)));
    }

    private static ConnectorRunStats Build(PollSummary s, DateTime runUtc, double durationMs, long total, long failed) =>
        new(s.InstanceId, runUtc, s.Succeeded, durationMs, s.Observed, s.Updated, s.PendingDiscovery, s.AlarmsOpened, s.AlarmsCleared, total, failed, s.Error);
}

/// <summary>
/// The in-process scheduler loop (ADR 0008). Each tick finds enabled instances whose connector is implemented and
/// whose NextRunUtc is due, and polls them with bounded concurrency, per-instance overlap protection and isolation:
/// one failing connector never affects another. NextRunUtc is persisted (with jitter), so scheduling survives
/// restarts; polls interrupted by a stop are marked Cancelled at the next start.
/// </summary>
public sealed class MonitoringSchedulerService(IServiceScopeFactory scopes, SchedulerState state, TimeProvider clock, ILogger<MonitoringSchedulerService> logger) : BackgroundService
{
    public static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(30);
    public const int MaxConcurrentPolls = 2;

    private readonly SemaphoreSlim _slots = new(MaxConcurrentPolls, MaxConcurrentPolls);
    private readonly ConcurrentDictionary<Task, byte> _inFlight = new();

    public override void Dispose()
    {
        _slots.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RecoverInterruptedJobsAsync(stoppingToken);
        using var timer = new PeriodicTimer(TickInterval, clock);
        do
        {
            try
            {
                await TickAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // A failing tick must never stop the scheduler; the next tick retries.
                logger.LogError("Scheduler tick failed: {Type}", ex.GetType().Name);
            }
        }
        while (await WaitAsync(timer, stoppingToken));

        // Let running polls observe cancellation and record their outcome before the host stops.
        await Task.WhenAll(_inFlight.Keys).WaitAsync(TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            return await timer.WaitForNextTickAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task TickAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        using var systemScope = scope.ServiceProvider.GetRequiredService<ICustomerScopeAccessor>().BeginSystemScope("scheduler tick");
        var db = scope.ServiceProvider.GetRequiredService<NocDbContext>();
        var catalog = scope.ServiceProvider.GetRequiredService<IConnectorCatalog>();
        var now = clock.GetUtcNow().UtcDateTime;
        var enabled = await db.IntegrationInstances.AsNoTracking().Where(i => i.IsEnabled).Select(i => new { i.Id, i.TypeKey, i.NextRunUtc }).ToListAsync(stoppingToken);
        var due = enabled.Where(i => catalog.GetImplementation(i.TypeKey) is not null && (i.NextRunUtc is null || i.NextRunUtc <= now)).ToList();
        state.DueConnectorJobs = due.Count;
        state.Tick(now);

        foreach (var instance in due)
        {
            if (!state.TryBeginRun(instance.Id))
            {
                continue; // the previous poll of this instance is still running
            }

            var task = RunPollAsync(instance.Id, stoppingToken);
            _inFlight.TryAdd(task, 0);
            _ = task.ContinueWith(t => _inFlight.TryRemove(t, out _), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private async Task RunPollAsync(Guid instanceId, CancellationToken stoppingToken)
    {
        try
        {
            await _slots.WaitAsync(stoppingToken);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                using var _ = scope.ServiceProvider.GetRequiredService<ICustomerScopeAccessor>().BeginSystemScope("connector poll");
                var started = clock.GetTimestamp();
                var runUtc = clock.GetUtcNow().UtcDateTime;
                var summary = await scope.ServiceProvider.GetRequiredService<PollingService>().PollInstanceAsync(instanceId, stoppingToken);
                var elapsed = clock.GetElapsedTime(started).TotalMilliseconds;
                state.Record(summary, runUtc, elapsed);
                if (summary.Succeeded)
                {
                    logger.LogInformation(
                        "Polled instance {InstanceId}: {Observed} observed, {Updated} updated, {Pending} awaiting discovery review, {Opened} alarms opened, {Cleared} cleared in {ElapsedMs} ms",
                        instanceId,
                        summary.Observed,
                        summary.Updated,
                        summary.PendingDiscovery,
                        summary.AlarmsOpened,
                        summary.AlarmsCleared,
                        (int)elapsed);
                }
                else
                {
                    logger.LogWarning("Poll of instance {InstanceId} failed: {Error}", instanceId, summary.Error);
                }
            }
            finally
            {
                _slots.Release();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down; the polling service records the job as Cancelled.
        }
        catch (Exception ex)
        {
            logger.LogError("Poll of instance {InstanceId} could not run: {Type}", instanceId, ex.GetType().Name);
        }
        finally
        {
            state.EndRun(instanceId);
        }
    }

    private async Task RecoverInterruptedJobsAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            using var _ = scope.ServiceProvider.GetRequiredService<ICustomerScopeAccessor>().BeginSystemScope("scheduler recovery");
            var db = scope.ServiceProvider.GetRequiredService<NocDbContext>();
            var now = clock.GetUtcNow().UtcDateTime;
            var interrupted = await db.JobExecutions.Where(j => j.Outcome == JobOutcome.Running).ToListAsync(ct);
            foreach (var job in interrupted)
            {
                job.Outcome = JobOutcome.Cancelled;
                job.FinishedUtc = now;
                job.ErrorSummary = "Interrupted by a service stop; the next scheduled run resumes from persisted state.";
            }

            if (interrupted.Count > 0)
            {
                await db.SaveChangesAsync(ct);
                logger.LogWarning("Marked {Count} interrupted job(s) as cancelled", interrupted.Count);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError("Could not recover interrupted jobs: {Type}", ex.GetType().Name);
        }
    }
}
