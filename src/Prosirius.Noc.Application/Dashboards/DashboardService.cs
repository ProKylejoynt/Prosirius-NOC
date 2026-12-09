using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Application.Integrations;
using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Domain.Common;
using Prosirius.Noc.Domain.Dashboards;
using Prosirius.Noc.Domain.Integrations;
using Prosirius.Noc.Domain.Monitoring;
using Prosirius.Noc.Domain.Operations;

namespace Prosirius.Noc.Application.Dashboards;

/// <summary>Whether a dashboard figure is backed by verified, current data.</summary>
public enum DataAvailability
{
    /// <summary>The figure is computed from current, verified data.</summary>
    Available = 1,

    /// <summary>No verified connector supplies this figure. Values are null, never zero-filled.</summary>
    NotConfigured = 2,

    /// <summary>A connector exists but its data is not current (disconnected or stale).</summary>
    Unavailable = 3,
}

public sealed record Availability(string State, string? Reason)
{
    public static Availability Ok() => new(nameof(DataAvailability.Available), null);

    public static Availability NotConfigured(string reason) => new(nameof(DataAvailability.NotConfigured), reason);

    public static Availability Unavailable(string reason) => new(nameof(DataAvailability.Unavailable), reason);
}

public sealed record HierarchyTotals(int Customers, int Sites, int Rooms, int Devices);
public sealed record DeviceStatusCounts(Availability Availability, int? Online, int? Offline, int? Warning, int? Unknown, int MonitoringRecords, DateTime? OldestCurrentSyncUtc, int? Critical = null);
public sealed record AlarmCounts(Availability Availability, int? Critical, int? Warning, int? Information);
public sealed record PlatformStatus(string TypeKey, string DisplayName, string ImplementationStatus, int Instances, int Enabled, string Health, DateTime? LastSuccessUtc, string Message);
public sealed record DashboardSummary(
    DateTime GeneratedUtc,
    HierarchyTotals Totals,
    DeviceStatusCounts DeviceStatus,
    AlarmCounts Alarms,
    Availability OpenTicketReferences,
    Availability CustomerAvailability,
    Availability RecentEvents,
    Availability AssignedIncidents,
    IReadOnlyList<PlatformStatus> Platforms);

public sealed record LayoutDto(string Kind, IReadOnlyList<WidgetPlacement> Widgets, bool IsDefault);
public sealed record PlaylistDto(Guid? Id, string Name, int IntervalSeconds, IReadOnlyList<NocView> Views);

/// <summary>
/// Builds the main and NOC dashboard data. No value is fabricated: categories without a verified, current
/// source are returned with null values and a NotConfigured/Unavailable state that the UI renders as such.
/// </summary>
public sealed class DashboardService(INocDbContext db, IConnectorCatalog catalog, ICurrentAccess access, IAuditWriter audit, ConnectorRuntime runtime, TimeProvider clock)
{
    public const string NoConnectorReason = "No verified monitoring connector is configured. Values appear here only after a connector is implemented from verified vendor documentation and connected.";
    public const string NoTicketingReason = "Zoho Desk integration is not configured. Ticket references appear here only after it is verified and connected.";
    public const string NoHistoryReason = "Availability history needs a verified source-history or fallback-history provider, which is not configured.";

    public async Task<DashboardSummary> GetSummaryAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var totals = new HierarchyTotals(
            await db.Customers.CountAsync(ct),
            await db.Sites.CountAsync(ct),
            await db.Rooms.CountAsync(ct),
            await db.Devices.CountAsync(ct));

        var instances = await db.IntegrationInstances.AsNoTracking().ToListAsync(ct);
        var platforms = catalog.Manifests.Select(m => BuildPlatformStatus(m, instances.Where(i => i.TypeKey == m.TypeKey).ToList())).ToList();

        var liveInstances = instances
            .Where(i => i.IsEnabled && catalog.GetImplementation(i.TypeKey) is not null && catalog.Find(i.TypeKey)?.Kind == IntegrationKind.Monitoring)
            .ToDictionary(i => i.Id);

        var deviceStatus = liveInstances.Count == 0
            ? new DeviceStatusCounts(Availability.NotConfigured(NoConnectorReason), null, null, null, null, await db.MonitoringRecords.CountAsync(r => r.RetiredUtc == null, ct), null)
            : await ComputeDeviceStatusAsync(liveInstances, now, ct);

        var alarms = liveInstances.Count == 0
            ? new AlarmCounts(Availability.NotConfigured(NoConnectorReason), null, null, null)
            : await ComputeAlarmsAsync(deviceStatus, liveInstances, ct);

        var ticketing = catalog.GetImplementation(IntegrationTypeKeys.ZohoDesk) is null
            ? Availability.NotConfigured(NoTicketingReason)
            : Availability.Unavailable("Ticket references are delivered in Phase 6.");

        return new DashboardSummary(
            now,
            totals,
            deviceStatus,
            alarms,
            ticketing,
            Availability.NotConfigured(NoHistoryReason),
            liveInstances.Count == 0 ? Availability.NotConfigured(NoConnectorReason) : Availability.Unavailable("The event feed is not implemented yet. Active alarms are listed on the Alarms page."),
            ticketing,
            platforms);
    }

    private async Task<DeviceStatusCounts> ComputeDeviceStatusAsync(Dictionary<Guid, IntegrationInstance> liveInstances, DateTime now, CancellationToken ct)
    {
        var intervals = new Dictionary<Guid, TimeSpan>();
        foreach (var instance in liveInstances.Values)
        {
            intervals[instance.Id] = await runtime.InstanceIntervalAsync(instance, ct);
        }

        var ids = liveInstances.Keys.ToArray();
        var records = await db.MonitoringRecords.AsNoTracking()
            .Where(r => ids.Contains(r.IntegrationInstanceId) && r.RetiredUtc == null)
            .Select(r => new { r.IntegrationInstanceId, r.ReportedState, r.LastSuccessfulSyncUtc })
            .ToListAsync(ct);

        int online = 0, offline = 0, warning = 0, critical = 0, unknown = 0;
        DateTime? oldest = null;
        foreach (var r in records)
        {
            var instance = liveInstances[r.IntegrationInstanceId];
            var effective = LiveStateEvaluator.Evaluate(r.ReportedState, r.LastSuccessfulSyncUtc, instance.HealthState, intervals[instance.Id], now);
            if (!effective.IsCurrent)
            {
                unknown++;
                continue;
            }

            oldest = oldest is null || effective.LastSuccessfulSyncUtc < oldest ? effective.LastSuccessfulSyncUtc : oldest;
            switch (effective.State)
            {
                case LiveState.Online: online++; break;
                case LiveState.Offline: offline++; break;
                case LiveState.Warning: warning++; break;
                case LiveState.Critical: critical++; break;
                default: unknown++; break;
            }
        }

        var anyCurrent = online + offline + warning + critical > 0;
        var availability = anyCurrent || records.Count == 0
            ? Availability.Ok()
            : Availability.Unavailable("No monitoring record has current data; stale values are excluded from totals.");
        return new DeviceStatusCounts(availability, online, offline, warning, unknown, records.Count, oldest, critical);
    }

    /// <summary>Counts active alarms only from connected instances and current records, so stale alarms never inflate totals.</summary>
    private async Task<AlarmCounts> ComputeAlarmsAsync(DeviceStatusCounts status, Dictionary<Guid, IntegrationInstance> liveInstances, CancellationToken ct)
    {
        if (status.Availability.State != nameof(DataAvailability.Available))
        {
            return new AlarmCounts(status.Availability, null, null, null);
        }

        var connected = liveInstances.Values
            .Where(i => i.HealthState is IntegrationHealthState.Healthy or IntegrationHealthState.Degraded)
            .Select(i => i.Id).ToArray();
        var active = await db.Alarms.AsNoTracking()
            .Where(a => a.State == AlarmState.Active)
            .Join(db.MonitoringRecords.AsNoTracking().Where(r => r.RetiredUtc == null && connected.Contains(r.IntegrationInstanceId)), a => a.MonitoringRecordId, r => r.Id, (a, r) => a)
            .GroupBy(a => a.Severity).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        int Count(NormalisedSeverity s) => active.FirstOrDefault(a => a.Key == s)?.Count ?? 0;
        return new AlarmCounts(Availability.Ok(), Count(NormalisedSeverity.Critical), Count(NormalisedSeverity.Warning), Count(NormalisedSeverity.Information));
    }

    private PlatformStatus BuildPlatformStatus(ConnectorManifest manifest, List<IntegrationInstance> instances)
    {
        var implemented = catalog.GetImplementation(manifest.TypeKey) is not null;
        if (!implemented)
        {
            return new PlatformStatus(manifest.TypeKey, manifest.DisplayName, manifest.ImplementationStatus.ToString(), instances.Count, 0, nameof(IntegrationHealthState.NotConfigured), null,
                "Not configured — awaiting verified vendor documentation and credentials.");
        }

        var enabled = instances.Where(i => i.IsEnabled).ToList();
        var worst = enabled.Count == 0 ? IntegrationHealthState.Disabled : enabled.Max(i => i.HealthState);
        var message = worst == IntegrationHealthState.Disconnected ? "Integration disconnected — device status is unknown until it recovers." : worst.ToString();
        return new PlatformStatus(manifest.TypeKey, manifest.DisplayName, manifest.ImplementationStatus.ToString(), instances.Count, enabled.Count, worst.ToString(),
            enabled.Max(i => i.LastSuccessUtc), message);
    }

    // ---- Layouts ----
    public async Task<LayoutDto> GetLayoutAsync(DashboardKind kind, CancellationToken ct)
    {
        var userId = RequireUser();
        var layout = await db.DashboardLayouts.AsNoTracking().SingleOrDefaultAsync(l => l.UserId == userId && l.Kind == kind, ct);
        return layout is null
            ? new LayoutDto(kind.ToString(), DashboardLayout.DefaultWidgets(kind), true)
            : new LayoutDto(kind.ToString(), layout.Widgets, false);
    }

    public async Task<LayoutDto> SaveLayoutAsync(DashboardKind kind, IReadOnlyList<WidgetPlacement> widgets, CancellationToken ct)
    {
        var userId = RequireUser();
        var normalised = DashboardLayout.Normalise(widgets);
        var layout = await db.DashboardLayouts.SingleOrDefaultAsync(l => l.UserId == userId && l.Kind == kind, ct);
        if (layout is null)
        {
            layout = new DashboardLayout { UserId = userId, Kind = kind };
            db.DashboardLayouts.Add(layout);
        }

        layout.Widgets = normalised;
        audit.Stage(new AuditEntry(AuditCategories.Dashboard, "layout.save", AuditOutcome.Success, "DashboardLayout", layout.Id.ToString(), null, new { kind = kind.ToString(), widgets = normalised.Count }));
        await db.SaveChangesAsync(ct);
        return new LayoutDto(kind.ToString(), layout.Widgets, false);
    }

    public async Task<LayoutDto> ResetLayoutAsync(DashboardKind kind, CancellationToken ct)
    {
        var userId = RequireUser();
        var layout = await db.DashboardLayouts.SingleOrDefaultAsync(l => l.UserId == userId && l.Kind == kind, ct);
        if (layout is not null)
        {
            db.DashboardLayouts.Remove(layout);
            await db.SaveChangesAsync(ct);
        }

        return new LayoutDto(kind.ToString(), DashboardLayout.DefaultWidgets(kind), true);
    }

    // ---- Large-screen playlist ----
    public async Task<PlaylistDto> GetDefaultPlaylistAsync(CancellationToken ct)
    {
        var p = await db.DisplayPlaylists.AsNoTracking().FirstOrDefaultAsync(x => x.IsDefault, ct);
        return p is null
            ? new PlaylistDto(null, "Default NOC rotation", 30, DisplayPlaylist.DefaultViews)
            : new PlaylistDto(p.Id, p.Name, p.IntervalSeconds, p.Views);
    }

    public async Task<PlaylistDto> SaveDefaultPlaylistAsync(PlaylistDto request, CancellationToken ct)
    {
        DisplayPlaylist.Validate(request.Name, request.IntervalSeconds, request.Views);
        var p = await db.DisplayPlaylists.FirstOrDefaultAsync(x => x.IsDefault, ct);
        if (p is null)
        {
            p = new DisplayPlaylist { IsDefault = true };
            db.DisplayPlaylists.Add(p);
        }

        p.Name = request.Name.Trim();
        p.IntervalSeconds = request.IntervalSeconds;
        p.Views = request.Views;
        audit.Stage(new AuditEntry(AuditCategories.Settings, "playlist.save", AuditOutcome.Success, "DisplayPlaylist", p.Id.ToString(), null, new { p.Name, p.IntervalSeconds, views = p.ViewsCsv }));
        await db.SaveChangesAsync(ct);
        return new PlaylistDto(p.Id, p.Name, p.IntervalSeconds, p.Views);
    }

    private Guid RequireUser() => access.Current.UserId ?? throw new DomainValidationException("user", "A signed-in application user is required.");
}
