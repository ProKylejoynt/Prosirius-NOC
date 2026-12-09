using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Domain.Operations;
using Prosirius.Noc.Infrastructure.Access;
using Prosirius.Noc.Infrastructure.Persistence;

namespace Prosirius.Noc.Web.Background;

/// <summary>Shared, in-memory scheduler health used by health endpoints and the system status page.</summary>
public sealed class SchedulerState
{
    private long _lastTickTicks;

    public DateTime StartedUtc { get; } = DateTime.UtcNow;

    public DateTime? LastTickUtc => Interlocked.Read(ref _lastTickTicks) is var t && t == 0 ? null : new DateTime(t, DateTimeKind.Utc);

    public int DueConnectorJobs { get; set; }

    public void Tick(DateTime utc) => Interlocked.Exchange(ref _lastTickTicks, utc.Ticks);
}

/// <summary>
/// The in-process scheduler loop. Phase 1 has no connector implementations, so each tick only records scheduler
/// health and counts enabled instances whose connector exists (always zero). Later phases dispatch polling here
/// with jitter, overlap protection and per-instance isolation (see docs/adr/0008-scheduling.md).
/// </summary>
public sealed class MonitoringSchedulerService(IServiceScopeFactory scopes, SchedulerState state, TimeProvider clock, ILogger<MonitoringSchedulerService> logger) : BackgroundService
{
    public static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TickInterval, clock);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                using var _ = scope.ServiceProvider.GetRequiredService<ICustomerScopeAccessor>().BeginSystemScope("scheduler tick");
                var db = scope.ServiceProvider.GetRequiredService<NocDbContext>();
                var catalog = scope.ServiceProvider.GetRequiredService<Connectors.Abstractions.IConnectorCatalog>();
                var enabled = await db.IntegrationInstances.AsNoTracking().Where(i => i.IsEnabled).Select(i => i.TypeKey).ToListAsync(stoppingToken);
                state.DueConnectorJobs = enabled.Count(k => catalog.GetImplementation(k) is not null);
                state.Tick(clock.GetUtcNow().UtcDateTime);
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
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

/// <summary>
/// Records service start/stop in the audit log and detects recovery after an unclean stop (crash, power loss or
/// forced kill) using a run marker in the data directory. Administrator notification channels arrive in Phase 8;
/// until then the interruption is surfaced through audit and system status.
/// </summary>
public sealed class ServiceLifecycleMonitor(IServiceScopeFactory scopes, IHostApplicationLifetime lifetime, NocRuntimeInfo runtime, ILogger<ServiceLifecycleMonitor> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var marker = runtime.RunMarkerPath;
        runtime.RecoveredFromUncleanStop = File.Exists(marker);
        Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
        File.WriteAllText(marker, DateTime.UtcNow.ToString("O"));

        lifetime.ApplicationStarted.Register(() => _ = WriteAsync(runtime.RecoveredFromUncleanStop ? "service.recovered-after-interruption" : "service.started", runtime.RecoveredFromUncleanStop ? AuditOutcome.Failure : AuditOutcome.Success));
        if (runtime.RecoveredFromUncleanStop)
        {
            logger.LogWarning("The previous run did not stop cleanly; monitoring jobs resume from persisted state.");
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await WriteAsync("service.stopping", AuditOutcome.Success);
        try
        {
            File.Delete(runtime.RunMarkerPath);
        }
        catch (IOException ex)
        {
            logger.LogWarning("Could not remove run marker: {Message}", ex.Message);
        }
    }

    private async Task WriteAsync(string action, AuditOutcome outcome)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ScopedAccessState>().Set(new AccessContext(null, "system", false, new HashSet<Domain.Identity.FixedRole>(), new HashSet<Domain.Identity.Permission>(), CustomerScope.None));
            await scope.ServiceProvider.GetRequiredService<IAuditWriter>().WriteNowAsync(new AuditEntry(AuditCategories.System, action, outcome, "Service", runtime.ServiceName, null, new { runtime.Version, runtime.EnvironmentName }));
        }
        catch (Exception ex)
        {
            logger.LogError("Could not write lifecycle audit event {Action}: {Type}", action, ex.GetType().Name);
        }
    }
}

public sealed class NocRuntimeInfo
{
    public required string ServiceName { get; init; }
    public required string Version { get; init; }
    public required string EnvironmentName { get; init; }
    public required string DataDirectory { get; init; }
    public required string AuthenticationMode { get; init; }
    public required string DatabaseProvider { get; init; }
    public bool RecoveredFromUncleanStop { get; set; }

    public string RunMarkerPath => Path.Combine(DataDirectory, "state", "service.running");
}

public sealed record SystemStatusDto(
    string Version,
    string Environment,
    string AuthenticationMode,
    string DatabaseProvider,
    bool DatabaseReachable,
    DateTime StartedUtc,
    double UptimeSeconds,
    long WorkingSetBytes,
    long ManagedHeapBytes,
    double ProcessorTimeSeconds,
    int ProcessorCount,
    DateTime? SchedulerLastTickUtc,
    bool SchedulerHealthy,
    bool RecoveredFromUncleanStop,
    long? DataDiskFreeBytes,
    string BackupStatus,
    string RestoreTestStatus);

/// <summary>Current self-monitoring snapshot. Backup/restore status stays "Not configured" until Phase 8.</summary>
public sealed class SystemStatusService(NocDbContext db, SchedulerState scheduler, NocRuntimeInfo runtime, TimeProvider clock)
{
    public async Task<SystemStatusDto> GetAsync(CancellationToken ct)
    {
        using var process = Process.GetCurrentProcess();
        var now = clock.GetUtcNow().UtcDateTime;
        long? diskFree = null;
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(runtime.DataDirectory));
            if (root is not null)
            {
                diskFree = new DriveInfo(root).AvailableFreeSpace;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            diskFree = null;
        }

        var lastTick = scheduler.LastTickUtc;
        return new SystemStatusDto(
            runtime.Version,
            runtime.EnvironmentName,
            runtime.AuthenticationMode,
            runtime.DatabaseProvider,
            await db.Database.CanConnectAsync(ct),
            scheduler.StartedUtc,
            (now - scheduler.StartedUtc).TotalSeconds,
            process.WorkingSet64,
            GC.GetTotalMemory(false),
            process.TotalProcessorTime.TotalSeconds,
            Environment.ProcessorCount,
            lastTick,
            lastTick is not null && now - lastTick < MonitoringSchedulerService.TickInterval * 3,
            runtime.RecoveredFromUncleanStop,
            diskFree,
            "Not configured (Phase 8)",
            "Not configured (Phase 8)");
    }
}
