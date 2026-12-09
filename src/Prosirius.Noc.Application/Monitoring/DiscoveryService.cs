using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Application.Integrations;
using Prosirius.Noc.Domain.Common;
using Prosirius.Noc.Domain.Monitoring;
using Prosirius.Noc.Domain.Operations;

namespace Prosirius.Noc.Application.Monitoring;

public sealed record DiscoveryChangeDto(
    Guid Id,
    string Kind,
    string SourceObjectId,
    string SourceObjectKind,
    string? ParentSourceObjectId,
    string DisplayName,
    string? PreviousDisplayName,
    IReadOnlyDictionary<string, string> ProposedAttributes,
    IReadOnlyDictionary<string, string>? PreviousAttributes,
    string Decision);

public sealed record DiscoveryRunDto(
    Guid Id,
    Guid IntegrationInstanceId,
    Guid MappingId,
    Guid CustomerId,
    string SourceTenantId,
    string Status,
    DateTime StartedUtc,
    DateTime? AppliedUtc,
    string? Notes,
    int Additions,
    int Updates,
    int Removals,
    IReadOnlyList<DiscoveryChangeDto>? Changes);

public sealed record DiscoveryApplyRequest(IReadOnlyList<Guid> ApprovedChangeIds);

/// <summary>
/// Reviewed discovery (Master §9): a run proposes additions, updates and removals for one verified customer mapping.
/// Nothing changes until an administrator approves individual changes. Records keep their exact source identity and
/// are never merged with records from other platforms or other instances.
/// </summary>
public sealed class DiscoveryService(INocDbContext db, ConnectorRuntime runtime, ICurrentAccess access, IAuditWriter audit, TimeProvider clock)
{
    public async Task<DiscoveryRunDto> StartAsync(Guid mappingId, CancellationToken ct)
    {
        var mapping = await db.CustomerIntegrationMappings.SingleOrDefaultAsync(m => m.Id == mappingId, ct) ?? throw new NotFoundException();
        if (!mapping.IsVerified)
        {
            throw new DomainValidationException("mapping", "Verify the customer mapping before discovering devices.");
        }

        var instance = await db.IntegrationInstances.SingleAsync(i => i.Id == mapping.IntegrationInstanceId, ct);
        var connector = runtime.Require(instance);
        var now = clock.GetUtcNow().UtcDateTime;
        var run = new DiscoveryRun
        {
            CustomerId = mapping.CustomerId,
            IntegrationInstanceId = instance.Id,
            CustomerIntegrationMappingId = mapping.Id,
            SourceTenantId = mapping.SourceTenantReference,
            StartedUtc = now,
            StartedByUserId = access.Current.UserId,
            Status = DiscoveryRunStatus.PendingReview,
        };

        Connectors.Abstractions.DiscoveryResult result;
        try
        {
            result = await connector.DiscoverDevicesAsync(runtime.ContextFor(instance), mapping.SourceTenantReference, ct);
        }
        catch (Exception ex) when (ex is Connectors.Abstractions.ConnectorException)
        {
            run.Status = DiscoveryRunStatus.Failed;
            run.ErrorSummary = ConnectorRuntime.DescribeFailure(ex);
            db.DiscoveryRuns.Add(run);
            audit.Stage(new AuditEntry(AuditCategories.Integration, "discovery.start", AuditOutcome.Failure, "DiscoveryRun", run.Id.ToString(), mapping.CustomerId, new { instance = instance.Id, run.ErrorSummary }));
            await db.SaveChangesAsync(ct);
            return ToDto(run, [], includeChanges: true);
        }

        var selected = ConnectorRuntime.SelectedFields(instance.SettingsJson);
        var existing = await db.MonitoringRecords.AsNoTracking()
            .Where(r => r.IntegrationInstanceId == instance.Id && r.SourceTenantId == mapping.SourceTenantReference)
            .ToListAsync(ct);
        var byObject = existing.ToDictionary(r => r.SourceObjectId, StringComparer.Ordinal);
        var changes = new List<DiscoveryChange>();
        var discoveredIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var device in result.Devices)
        {
            if (!discoveredIds.Add(device.SourceObjectId))
            {
                continue; // a duplicate item in one source response is proposed once
            }

            var attributes = ConnectorRuntime.AttributesJson(device.Attributes, selected);
            var name = ConnectorRuntime.Truncate(device.DisplayName, 200);
            byObject.TryGetValue(device.SourceObjectId, out var record);
            if (record is null || record.RetiredUtc is not null)
            {
                changes.Add(Change(run, DiscoveryChangeKind.Add, device.SourceObjectId, device.ObjectKind, device.ParentSourceObjectId, name, attributes, record));
            }
            else if (record.DisplayName != name || record.AttributesJson != attributes || record.ParentSourceObjectId != device.ParentSourceObjectId || record.SourceObjectKind != device.ObjectKind)
            {
                changes.Add(Change(run, DiscoveryChangeKind.Update, device.SourceObjectId, device.ObjectKind, device.ParentSourceObjectId, name, attributes, record));
            }
        }

        foreach (var record in existing.Where(r => r.RetiredUtc is null && !discoveredIds.Contains(r.SourceObjectId)))
        {
            changes.Add(Change(run, DiscoveryChangeKind.Remove, record.SourceObjectId, record.SourceObjectKind, record.ParentSourceObjectId, record.DisplayName, record.AttributesJson, record));
        }

        var notes = ConnectorRuntime.DescribeWarnings(result.Warnings);
        run.ErrorSummary = notes.Length == 0 ? null : ConnectorRuntime.Truncate(notes, ConnectorRuntime.MaxErrorLength);
        if (changes.Count == 0)
        {
            run.Status = DiscoveryRunStatus.Applied;
            run.AppliedUtc = now;
            run.AppliedByUserId = access.Current.UserId;
        }

        foreach (var pending in await db.DiscoveryRuns.Where(r => r.CustomerIntegrationMappingId == mapping.Id && r.Status == DiscoveryRunStatus.PendingReview).ToListAsync(ct))
        {
            pending.Status = DiscoveryRunStatus.Superseded;
        }

        db.DiscoveryRuns.Add(run);
        db.DiscoveryChanges.AddRange(changes);
        audit.Stage(new AuditEntry(AuditCategories.Integration, "discovery.start", AuditOutcome.Success, "DiscoveryRun", run.Id.ToString(), mapping.CustomerId, new
        {
            instance = instance.Id,
            additions = changes.Count(c => c.Kind == DiscoveryChangeKind.Add),
            updates = changes.Count(c => c.Kind == DiscoveryChangeKind.Update),
            removals = changes.Count(c => c.Kind == DiscoveryChangeKind.Remove),
            notes = run.ErrorSummary,
        }));
        await db.SaveChangesAsync(ct);
        return ToDto(run, changes, includeChanges: true);
    }

    public async Task<IReadOnlyList<DiscoveryRunDto>> ListAsync(Guid mappingId, CancellationToken ct)
    {
        var runs = await db.DiscoveryRuns.AsNoTracking().Where(r => r.CustomerIntegrationMappingId == mappingId).OrderByDescending(r => r.StartedUtc).Take(20).ToListAsync(ct);
        var ids = runs.Select(r => r.Id).ToList();
        var changes = await db.DiscoveryChanges.AsNoTracking().Where(c => ids.Contains(c.DiscoveryRunId)).ToListAsync(ct);
        return runs.Select(r => ToDto(r, changes.Where(c => c.DiscoveryRunId == r.Id).ToList(), includeChanges: false)).ToList();
    }

    public async Task<DiscoveryRunDto> GetAsync(Guid runId, CancellationToken ct)
    {
        var run = await db.DiscoveryRuns.AsNoTracking().SingleOrDefaultAsync(r => r.Id == runId, ct) ?? throw new NotFoundException();
        var changes = await db.DiscoveryChanges.AsNoTracking().Where(c => c.DiscoveryRunId == runId).OrderBy(c => c.Kind).ThenBy(c => c.DisplayName).ToListAsync(ct);
        return ToDto(run, changes, includeChanges: true);
    }

    /// <summary>Applies the approved changes of a pending run; every other change in the run is rejected.</summary>
    public async Task<DiscoveryRunDto> ApplyAsync(Guid runId, DiscoveryApplyRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var run = await db.DiscoveryRuns.SingleOrDefaultAsync(r => r.Id == runId, ct) ?? throw new NotFoundException();
        if (run.Status != DiscoveryRunStatus.PendingReview)
        {
            throw new ConflictException("Only a discovery run awaiting review can be applied. Start a new discovery.");
        }

        var mapping = await db.CustomerIntegrationMappings.SingleOrDefaultAsync(m => m.Id == run.CustomerIntegrationMappingId, ct) ?? throw new NotFoundException();
        if (!mapping.IsVerified || mapping.CustomerId != run.CustomerId || mapping.SourceTenantReference != run.SourceTenantId)
        {
            throw new ConflictException("The customer mapping changed since this discovery ran. Start a new discovery.");
        }

        var instance = await db.IntegrationInstances.SingleAsync(i => i.Id == run.IntegrationInstanceId, ct);
        var approved = (request.ApprovedChangeIds ?? []).ToHashSet();
        var changes = await db.DiscoveryChanges.Where(c => c.DiscoveryRunId == run.Id).ToListAsync(ct);
        if (approved.Except(changes.Select(c => c.Id)).Any())
        {
            throw new DomainValidationException("approvedChangeIds", "Every approved change must belong to this discovery run.");
        }

        var records = await db.MonitoringRecords
            .Where(r => r.IntegrationInstanceId == instance.Id && r.SourceTenantId == run.SourceTenantId)
            .ToDictionaryAsync(r => r.SourceObjectId, StringComparer.Ordinal, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        int added = 0, updated = 0, retired = 0;
        foreach (var change in changes)
        {
            if (!approved.Contains(change.Id))
            {
                change.Decision = DiscoveryDecision.Rejected;
                continue;
            }

            change.Decision = DiscoveryDecision.Approved;
            records.TryGetValue(change.SourceObjectId, out var record);
            switch (change.Kind)
            {
                case DiscoveryChangeKind.Add:
                    if (record is null)
                    {
                        record = MonitoringRecord.Create(new SourceIdentity(instance.TypeKey, instance.Id, run.SourceTenantId, change.SourceObjectId), run.CustomerId, change.DisplayName);
                        db.MonitoringRecords.Add(record);
                        records[change.SourceObjectId] = record;
                    }
                    else if (record.CustomerId != run.CustomerId)
                    {
                        throw new ConflictException("A record with this source identity belongs to another customer.");
                    }

                    record.RetiredUtc = null;
                    Assign(record, change);
                    added++;
                    break;
                case DiscoveryChangeKind.Update when record is not null && record.RetiredUtc is null:
                    Assign(record, change);
                    updated++;
                    break;
                case DiscoveryChangeKind.Remove when record is not null && record.RetiredUtc is null:
                    record.RetiredUtc = now;
                    record.ReportedState = LiveState.Unknown;
                    record.SourceStateText = "Removed from monitoring by discovery review";
                    foreach (var alarm in await db.Alarms.Where(a => a.MonitoringRecordId == record.Id && a.State == AlarmState.Active).ToListAsync(ct))
                    {
                        alarm.State = AlarmState.Cleared;
                        alarm.ClearedUtc = now;
                        alarm.ClearedReason = "Object removed from monitoring";
                    }

                    retired++;
                    break;
                default:
                    change.Decision = DiscoveryDecision.Rejected; // the record changed since the run; nothing to apply
                    break;
            }
        }

        run.Status = DiscoveryRunStatus.Applied;
        run.AppliedUtc = now;
        run.AppliedByUserId = access.Current.UserId;
        if (added > 0 && instance.IsEnabled)
        {
            instance.NextRunUtc = now; // poll new records at the next scheduler tick
        }

        audit.Stage(new AuditEntry(AuditCategories.Integration, "discovery.apply", AuditOutcome.Success, "DiscoveryRun", run.Id.ToString(), run.CustomerId, new { added, updated, retired, rejected = changes.Count(c => c.Decision == DiscoveryDecision.Rejected) }));
        await db.SaveChangesAsync(ct);
        return ToDto(run, changes, includeChanges: true);
    }

    private static void Assign(MonitoringRecord record, DiscoveryChange change)
    {
        record.DisplayName = change.DisplayName;
        record.SourceObjectKind = change.SourceObjectKind;
        record.ParentSourceObjectId = change.ParentSourceObjectId;
        record.AttributesJson = change.ProposedAttributesJson;
    }

    private static DiscoveryChange Change(DiscoveryRun run, DiscoveryChangeKind kind, string objectId, string objectKind, string? parent, string name, string attributes, MonitoringRecord? existing) => new()
    {
        CustomerId = run.CustomerId,
        DiscoveryRunId = run.Id,
        Kind = kind,
        SourceObjectId = objectId,
        SourceObjectKind = ConnectorRuntime.Truncate(objectKind, 32),
        ParentSourceObjectId = parent,
        DisplayName = name,
        ProposedAttributesJson = attributes,
        PreviousDisplayName = existing?.DisplayName,
        PreviousAttributesJson = existing?.AttributesJson,
        MonitoringRecordId = existing?.Id,
        Decision = DiscoveryDecision.Pending,
    };

    private static DiscoveryRunDto ToDto(DiscoveryRun run, IReadOnlyList<DiscoveryChange> changes, bool includeChanges) => new(
        run.Id,
        run.IntegrationInstanceId,
        run.CustomerIntegrationMappingId,
        run.CustomerId,
        run.SourceTenantId,
        run.Status.ToString(),
        run.StartedUtc,
        run.AppliedUtc,
        run.ErrorSummary,
        changes.Count(c => c.Kind == DiscoveryChangeKind.Add),
        changes.Count(c => c.Kind == DiscoveryChangeKind.Update),
        changes.Count(c => c.Kind == DiscoveryChangeKind.Remove),
        includeChanges
            ? changes.Select(c => new DiscoveryChangeDto(
                c.Id,
                c.Kind.ToString(),
                c.SourceObjectId,
                c.SourceObjectKind,
                c.ParentSourceObjectId,
                c.DisplayName,
                c.PreviousDisplayName,
                ConnectorRuntime.ReadAttributes(c.ProposedAttributesJson),
                c.PreviousAttributesJson is null ? null : ConnectorRuntime.ReadAttributes(c.PreviousAttributesJson),
                c.Decision.ToString())).ToList()
            : null);
}
