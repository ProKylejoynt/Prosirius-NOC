using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Application.Integrations;
using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Domain.Common;
using Prosirius.Noc.Domain.Identity;
using Prosirius.Noc.Domain.Integrations;
using Prosirius.Noc.Domain.Monitoring;
using Prosirius.Noc.Domain.Operations;

namespace Prosirius.Noc.Application.Monitoring;

public sealed record MonitoringRecordDto(
    Guid Id,
    Guid CustomerId,
    string CustomerName,
    string SourcePlatform,
    string PlatformDisplayName,
    Guid IntegrationInstanceId,
    string IntegrationInstanceName,
    string SourceTenantId,
    string SourceObjectId,
    string SourceObjectKind,
    string DisplayName,
    string EffectiveState,
    bool IsCurrent,
    string? StateReason,
    string? SourceStateText,
    DateTime? LastSuccessfulSyncUtc,
    int? PollingIntervalSeconds,
    int ActiveAlarms,
    IReadOnlyDictionary<string, string> Attributes,
    string? SourceLink);

public sealed record AlarmDto(
    Guid Id,
    Guid CustomerId,
    string CustomerName,
    Guid MonitoringRecordId,
    string RecordName,
    string SourcePlatform,
    string PlatformDisplayName,
    string SourceAlarmId,
    string Severity,
    string SourceSeverity,
    string SeverityMappingEvidence,
    string State,
    string Summary,
    DateTime RaisedUtc,
    DateTime? ClearedUtc,
    string? ClearedReason,
    bool AcknowledgedAtSource,
    string? AcknowledgedBy,
    DateTime? AcknowledgedUtc,
    bool IsCurrent,
    bool CanAcknowledge);

public sealed record StateChangeDto(DateTime ChangedUtc, string FromState, string ToState, string? SourceStateText);

public sealed record MonitoringRecordDetailDto(MonitoringRecordDto Record, IReadOnlyList<AlarmDto> Alarms, IReadOnlyList<StateChangeDto> FallbackHistory, bool SourceAlarmHistoryAvailable);

public sealed record SourceAlarmHistoryDto(string Availability, string? Message, DateTime FromUtc, DateTime ToUtc, IReadOnlyList<SourceAlarmHistoryItem> Items);

public sealed record SourceAlarmHistoryItem(string SourceAlarmId, string SourceSeverity, string? Severity, string Summary, DateTime RaisedUtc, DateTime? ClearedUtc, bool IsActive, bool Acknowledged);

public sealed record SourceActionResultDto(bool Succeeded, string Summary);

public sealed record RecordPollingRequest(int? PollingIntervalSeconds);

/// <summary>
/// Read access to monitoring records and alarms, source alarm history, and the verified remote action. Customer scope
/// is enforced by the database query filters for every query and direct-object lookup.
/// </summary>
public sealed class MonitoringService(INocDbContext db, ConnectorRuntime runtime, IConnectorCatalog catalog, ICurrentAccess access, IAuditWriter audit, TimeProvider clock)
{
    public const int MaxSourceHistoryDays = 31;

    public async Task<PagedResult<MonitoringRecordDto>> ListRecordsAsync(Guid? customerId, Guid? instanceId, string? search, PageRequest page, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(page);
        var query = db.MonitoringRecords.AsNoTracking().Where(r => r.RetiredUtc == null);
        if (customerId is { } c)
        {
            query = query.Where(r => r.CustomerId == c);
        }

        if (instanceId is { } i)
        {
            query = query.Where(r => r.IntegrationInstanceId == i);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(r => r.DisplayName.Contains(term));
        }

        var total = await query.CountAsync(ct);
        var records = await query.OrderBy(r => r.DisplayName).ThenBy(r => r.Id).Skip(page.Skip).Take(page.SafePageSize).ToListAsync(ct);
        var context = await LoadContextAsync(records, ct);
        return new PagedResult<MonitoringRecordDto>(records.Select(r => ToDto(r, context)).ToList(), page.SafePage, page.SafePageSize, total);
    }

    public async Task<MonitoringRecordDetailDto> GetRecordAsync(Guid id, CancellationToken ct)
    {
        var record = await db.MonitoringRecords.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException();
        var context = await LoadContextAsync([record], ct);
        var alarms = await db.Alarms.AsNoTracking().Where(a => a.MonitoringRecordId == id)
            .OrderBy(a => a.State).ThenByDescending(a => a.RaisedUtc).Take(100).ToListAsync(ct);
        var history = await db.StateChanges.AsNoTracking().Where(s => s.MonitoringRecordId == id)
            .OrderByDescending(s => s.ChangedUtc).Take(200)
            .Select(s => new StateChangeDto(s.ChangedUtc, s.FromState.ToString(), s.ToState.ToString(), s.SourceStateText)).ToListAsync(ct);
        var implementation = catalog.GetImplementation(record.SourcePlatform);
        return new MonitoringRecordDetailDto(
            ToDto(record, context),
            alarms.Select(a => ToAlarmDto(a, record, context)).ToList(),
            history,
            implementation is IAlarmHistorySource);
    }

    public async Task<PagedResult<AlarmDto>> ListAlarmsAsync(Guid? customerId, bool activeOnly, PageRequest page, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(page);
        var query = db.Alarms.AsNoTracking()
            .Join(db.MonitoringRecords.AsNoTracking().Where(r => r.RetiredUtc == null), a => a.MonitoringRecordId, r => r.Id, (a, r) => new { Alarm = a, Record = r });
        if (activeOnly)
        {
            query = query.Where(x => x.Alarm.State == AlarmState.Active);
        }

        if (customerId is { } c)
        {
            query = query.Where(x => x.Alarm.CustomerId == c);
        }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.Alarm.State == AlarmState.Active).ThenByDescending(x => x.Alarm.Severity).ThenByDescending(x => x.Alarm.RaisedUtc)
            .Skip(page.Skip).Take(page.SafePageSize).ToListAsync(ct);
        var context = await LoadContextAsync(rows.Select(r => r.Record).DistinctBy(r => r.Id).ToList(), ct);
        return new PagedResult<AlarmDto>(rows.Select(x => ToAlarmDto(x.Alarm, x.Record, context)).ToList(), page.SafePage, page.SafePageSize, total);
    }

    /// <summary>Reads alarm history directly from the source (source history preferred, Master §11); nothing is stored.</summary>
    public async Task<SourceAlarmHistoryDto> GetSourceAlarmHistoryAsync(Guid recordId, DateTime? fromUtc, DateTime? toUtc, CancellationToken ct)
    {
        var record = await db.MonitoringRecords.AsNoTracking().SingleOrDefaultAsync(r => r.Id == recordId, ct) ?? throw new NotFoundException();
        var to = (toUtc ?? clock.GetUtcNow().UtcDateTime).ToUniversalTime();
        var from = (fromUtc ?? to.AddDays(-7)).ToUniversalTime();
        if (from >= to || to - from > TimeSpan.FromDays(MaxSourceHistoryDays))
        {
            throw new DomainValidationException("fromUtc", $"The window must be positive and at most {MaxSourceHistoryDays} days.");
        }

        var instance = await db.IntegrationInstances.AsNoTracking().SingleAsync(i => i.Id == record.IntegrationInstanceId, ct);
        if (catalog.GetImplementation(instance.TypeKey) is not IAlarmHistorySource source)
        {
            return new SourceAlarmHistoryDto("NotConfigured", "This source does not document alarm history.", from, to, []);
        }

        if (!instance.IsEnabled)
        {
            return new SourceAlarmHistoryDto("Unavailable", "The integration is disabled.", from, to, []);
        }

        try
        {
            var history = await source.ReadAlarmHistoryAsync(runtime.ContextFor(instance), record.SourceTenantId, from, to, ct);
            var mapper = new SeverityMapper(catalog.Find(instance.TypeKey)?.Severities ?? []);
            var items = history.Where(h => h.SourceObjectId == record.SourceObjectId).Select(h =>
            {
                var mapped = mapper.Map(h.Alarm.SourceSeverity);
                return new SourceAlarmHistoryItem(h.Alarm.SourceAlarmId, h.Alarm.SourceSeverity, mapped.Severity?.ToString(), h.Alarm.Summary, h.Alarm.RaisedUtc, h.Alarm.ClearedUtc, h.Alarm.IsActive, h.Alarm.Acknowledged);
            }).Take(1000).ToList();
            return new SourceAlarmHistoryDto("Available", null, from, to, items);
        }
        catch (ConnectorException ex)
        {
            return new SourceAlarmHistoryDto("Unavailable", ConnectorRuntime.DescribeFailure(ex), from, to, []);
        }
    }

    /// <summary>
    /// Acknowledges an alarm in its source platform. Requires the RemoteActionsExecute permission (checked at the
    /// endpoint and again here), a connector that declares the action verified, and the alarm inside the caller's scope.
    /// Every attempt is audited.
    /// </summary>
    public async Task<SourceActionResultDto> AcknowledgeAsync(Guid alarmId, CancellationToken ct)
    {
        if (!access.Current.Has(Permission.RemoteActionsExecute))
        {
            throw new UnauthorizedAccessException("Remote actions are not permitted for this user.");
        }

        var alarm = await db.Alarms.SingleOrDefaultAsync(a => a.Id == alarmId, ct) ?? throw new NotFoundException();
        var record = await db.MonitoringRecords.AsNoTracking().SingleAsync(r => r.Id == alarm.MonitoringRecordId, ct);
        var instance = await db.IntegrationInstances.AsNoTracking().SingleAsync(i => i.Id == record.IntegrationInstanceId, ct);
        var connector = catalog.GetImplementation(instance.TypeKey);
        var actionKey = connector?.Manifest.VerifiedActions.FirstOrDefault(a => a.ActionKey.StartsWith("acknowledge", StringComparison.Ordinal))?.ActionKey;
        if (connector is not ISourceActionExecutor executor || actionKey is null)
        {
            throw new DomainValidationException("alarm", "This source has no verified acknowledge action.");
        }

        if (alarm.State != AlarmState.Active)
        {
            throw new ConflictException("Only active alarms can be acknowledged.");
        }

        if (!instance.IsEnabled)
        {
            throw new ConflictException("The integration is disabled.");
        }

        SourceActionResult result;
        try
        {
            result = await executor.ExecuteAsync(runtime.ContextFor(instance), actionKey, alarm.SourceAlarmId, ct);
        }
        catch (ConnectorException ex)
        {
            result = new SourceActionResult(false, ConnectorRuntime.DescribeFailure(ex));
        }

        var entry = new AuditEntry(AuditCategories.RemoteAction, actionKey, result.Succeeded ? AuditOutcome.Success : AuditOutcome.Failure, "Alarm", alarm.Id.ToString(), alarm.CustomerId,
            new { platform = instance.TypeKey, instance = instance.Id, alarm.SourceAlarmId, record = record.Id, result.Summary });
        if (!result.Succeeded)
        {
            await audit.WriteNowAsync(entry, ct);
            return new SourceActionResultDto(false, result.Summary);
        }

        alarm.AcknowledgedAtSource = true;
        alarm.AcknowledgedBy = ConnectorRuntime.Truncate($"{access.Current.DisplayName} (via Prosirius NOC)", 200);
        alarm.AcknowledgedUtc = clock.GetUtcNow().UtcDateTime;
        audit.Stage(entry);
        await db.SaveChangesAsync(ct);
        return new SourceActionResultDto(true, result.Summary);
    }

    public async Task<MonitoringRecordDto> SetRecordPollingAsync(Guid recordId, RecordPollingRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var record = await db.MonitoringRecords.SingleOrDefaultAsync(r => r.Id == recordId, ct) ?? throw new NotFoundException();
        PollingIntervalResolver.Validate(request.PollingIntervalSeconds, "pollingIntervalSeconds", catalog.Find(record.SourcePlatform)?.MinimumPollingIntervalSeconds);
        var before = record.PollingIntervalSeconds;
        record.PollingIntervalSeconds = request.PollingIntervalSeconds;
        audit.Stage(new AuditEntry(AuditCategories.Integration, "record.polling", AuditOutcome.Success, "MonitoringRecord", record.Id.ToString(), record.CustomerId, new { before, after = record.PollingIntervalSeconds }));
        await db.SaveChangesAsync(ct);
        var context = await LoadContextAsync([record], ct);
        return ToDto(record, context);
    }

    private sealed record ViewContext(
        Dictionary<Guid, IntegrationInstance> Instances,
        Dictionary<Guid, TimeSpan> Intervals,
        Dictionary<Guid, string> Customers,
        Dictionary<Guid, int> ActiveAlarms,
        DateTime Now);

    private async Task<ViewContext> LoadContextAsync(IReadOnlyCollection<MonitoringRecord> records, CancellationToken ct)
    {
        var instanceIds = records.Select(r => r.IntegrationInstanceId).Distinct().ToList();
        var instances = await db.IntegrationInstances.AsNoTracking().Where(i => instanceIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var intervals = new Dictionary<Guid, TimeSpan>();
        foreach (var instance in instances.Values)
        {
            intervals[instance.Id] = await runtime.InstanceIntervalAsync(instance, ct);
        }

        var customerIds = records.Select(r => r.CustomerId).Distinct().ToList();
        var customers = await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var recordIds = records.Select(r => r.Id).ToList();
        var active = await db.Alarms.AsNoTracking().Where(a => recordIds.Contains(a.MonitoringRecordId) && a.State == AlarmState.Active)
            .GroupBy(a => a.MonitoringRecordId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        return new ViewContext(instances, intervals, customers, active, clock.GetUtcNow().UtcDateTime);
    }

    private EffectiveLiveState Effective(MonitoringRecord r, ViewContext context)
    {
        if (!context.Instances.TryGetValue(r.IntegrationInstanceId, out var instance) || catalog.GetImplementation(instance.TypeKey) is null)
        {
            return EffectiveLiveState.Stale(r.LastSuccessfulSyncUtc, "Integration not available");
        }

        var health = instance.IsEnabled ? instance.HealthState : IntegrationHealthState.Disabled;
        return LiveStateEvaluator.Evaluate(r.ReportedState, r.LastSuccessfulSyncUtc, health, context.Intervals[instance.Id], context.Now);
    }

    private MonitoringRecordDto ToDto(MonitoringRecord r, ViewContext context)
    {
        var effective = Effective(r, context);
        var instance = context.Instances.GetValueOrDefault(r.IntegrationInstanceId);
        return new MonitoringRecordDto(
            r.Id,
            r.CustomerId,
            context.Customers.GetValueOrDefault(r.CustomerId, "(unknown)"),
            r.SourcePlatform,
            catalog.Find(r.SourcePlatform)?.DisplayName ?? r.SourcePlatform,
            r.IntegrationInstanceId,
            instance?.Name ?? "(unknown)",
            r.SourceTenantId,
            r.SourceObjectId,
            r.SourceObjectKind,
            r.DisplayName,
            effective.State.ToString(),
            effective.IsCurrent,
            effective.Reason,
            effective.IsCurrent ? r.SourceStateText : null,
            r.LastSuccessfulSyncUtc,
            r.PollingIntervalSeconds,
            context.ActiveAlarms.GetValueOrDefault(r.Id),
            ConnectorRuntime.ReadAttributes(r.AttributesJson),
            r.SourceLink);
    }

    private AlarmDto ToAlarmDto(Alarm a, MonitoringRecord r, ViewContext context)
    {
        var effective = Effective(r, context);
        var manifest = catalog.Find(r.SourcePlatform);
        var canAck = a.State == AlarmState.Active
            && access.Current.Has(Permission.RemoteActionsExecute)
            && manifest is not null && manifest.VerifiedActions.Any(x => x.ActionKey.StartsWith("acknowledge", StringComparison.Ordinal))
            && catalog.GetImplementation(r.SourcePlatform) is ISourceActionExecutor
            && context.Instances.TryGetValue(r.IntegrationInstanceId, out var instance) && instance.IsEnabled;
        return new AlarmDto(
            a.Id,
            a.CustomerId,
            context.Customers.GetValueOrDefault(a.CustomerId, "(unknown)"),
            r.Id,
            r.DisplayName,
            r.SourcePlatform,
            manifest?.DisplayName ?? r.SourcePlatform,
            a.SourceAlarmId,
            a.Severity.ToString(),
            a.SourceSeverity,
            a.SeverityMappingEvidence,
            a.State.ToString(),
            a.Summary,
            a.RaisedUtc,
            a.ClearedUtc,
            a.ClearedReason,
            a.AcknowledgedAtSource,
            a.AcknowledgedBy,
            a.AcknowledgedUtc,
            effective.IsCurrent,
            canAck);
    }
}
