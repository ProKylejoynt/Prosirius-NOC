using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Application.Monitoring;
using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Domain.Common;
using Prosirius.Noc.Domain.Integrations;
using Prosirius.Noc.Domain.Monitoring;
using Prosirius.Noc.Domain.Operations;

namespace Prosirius.Noc.Application.Integrations;

public sealed record MappingDto(Guid Id, Guid IntegrationInstanceId, Guid CustomerId, string CustomerName, string SourceTenantReference, string? SourceTenantDisplayName, bool IsVerified, DateTime? VerifiedUtc, int? PollingIntervalSeconds, int MonitoringRecords);
public sealed record MappingRequest(Guid CustomerId, string SourceTenantReference, string? SourceTenantDisplayName, int? PollingIntervalSeconds);
public sealed record MappingUpdateRequest(int? PollingIntervalSeconds);
public sealed record DiscoveredTenantDto(string SourceTenantId, string DisplayName, Guid? MappingId);
public sealed record JobExecutionDto(Guid Id, DateTime StartedUtc, DateTime? FinishedUtc, string Outcome, string? Summary);

/// <summary>
/// Connection tests, customer (source account) discovery and customer mappings for an integration instance.
/// Mappings start unverified and are ignored by polling and discovery until an administrator verifies them.
/// </summary>
public sealed class IntegrationMappingService(INocDbContext db, ConnectorRuntime runtime, ICurrentAccess access, IAuditWriter audit, TimeProvider clock)
{
    public async Task<ConnectionTestResult> TestConnectionAsync(Guid instanceId, CancellationToken ct)
    {
        var instance = await db.IntegrationInstances.AsNoTracking().SingleOrDefaultAsync(i => i.Id == instanceId, ct) ?? throw new NotFoundException();
        var result = await runtime.Require(instance).TestConnectionAsync(runtime.ContextFor(instance), ct);
        await audit.WriteNowAsync(new AuditEntry(AuditCategories.Integration, "instance.test-connection", result.Succeeded ? AuditOutcome.Success : AuditOutcome.Failure, "IntegrationInstance", instanceId.ToString(), null, new { result.Summary }), ct);
        return result;
    }

    public async Task<IReadOnlyList<DiscoveredTenantDto>> DiscoverTenantsAsync(Guid instanceId, CancellationToken ct)
    {
        var instance = await db.IntegrationInstances.AsNoTracking().SingleOrDefaultAsync(i => i.Id == instanceId, ct) ?? throw new NotFoundException();
        IReadOnlyList<DiscoveredTenant> tenants;
        try
        {
            tenants = await runtime.Require(instance).DiscoverTenantsAsync(runtime.ContextFor(instance), ct);
        }
        catch (ConnectorException ex)
        {
            throw new ConflictException(ConnectorRuntime.DescribeFailure(ex));
        }

        var mapped = await db.CustomerIntegrationMappings.AsNoTracking().Where(m => m.IntegrationInstanceId == instanceId)
            .ToDictionaryAsync(m => m.SourceTenantReference, m => m.Id, StringComparer.Ordinal, ct);
        return tenants.Select(t => new DiscoveredTenantDto(t.SourceTenantId, t.DisplayName, mapped.TryGetValue(t.SourceTenantId, out var m) ? m : null)).ToList();
    }

    public async Task<IReadOnlyList<MappingDto>> ListAsync(Guid instanceId, CancellationToken ct)
    {
        var mappings = await db.CustomerIntegrationMappings.AsNoTracking().Where(m => m.IntegrationInstanceId == instanceId).OrderBy(m => m.SourceTenantReference).ToListAsync(ct);
        var customerIds = mappings.Select(m => m.CustomerId).Distinct().ToList();
        var names = await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var counts = await db.MonitoringRecords.AsNoTracking().Where(r => r.IntegrationInstanceId == instanceId && r.RetiredUtc == null)
            .GroupBy(r => r.SourceTenantId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, StringComparer.Ordinal, ct);
        return mappings.Select(m => ToDto(m, names.GetValueOrDefault(m.CustomerId, "(unknown)"), counts.GetValueOrDefault(m.SourceTenantReference))).ToList();
    }

    public async Task<MappingDto> CreateAsync(Guid instanceId, MappingRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var instance = await db.IntegrationInstances.AsNoTracking().SingleOrDefaultAsync(i => i.Id == instanceId, ct) ?? throw new NotFoundException();
        new Validate().Required("sourceTenantReference", request.SourceTenantReference, SourceIdentity.MaxComponentLength).ThrowIfInvalid();
        PollingIntervalResolver.Validate(request.PollingIntervalSeconds, "pollingIntervalSeconds", runtime.Manifest(instance.TypeKey)?.MinimumPollingIntervalSeconds);
        var customer = await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == request.CustomerId, ct)
            ?? throw new DomainValidationException("customerId", "Unknown customer.");
        var tenant = request.SourceTenantReference.Trim();
        if (await db.CustomerIntegrationMappings.IgnoreQueryFilters().AnyAsync(m => m.IntegrationInstanceId == instanceId && m.SourceTenantReference == tenant, ct))
        {
            throw new ConflictException("This source account is already mapped for the instance.");
        }

        var mapping = new CustomerIntegrationMapping
        {
            CustomerId = customer.Id,
            IntegrationInstanceId = instanceId,
            SourceTenantReference = tenant,
            SourceTenantDisplayName = string.IsNullOrWhiteSpace(request.SourceTenantDisplayName) ? null : ConnectorRuntime.Truncate(request.SourceTenantDisplayName.Trim(), 200),
            PollingIntervalSeconds = request.PollingIntervalSeconds,
        };
        db.CustomerIntegrationMappings.Add(mapping);
        audit.Stage(new AuditEntry(AuditCategories.Integration, "mapping.create", AuditOutcome.Success, "CustomerIntegrationMapping", mapping.Id.ToString(), customer.Id, new { instanceId, tenant, mapping.PollingIntervalSeconds }));
        await db.SaveChangesAsync(ct);
        return ToDto(mapping, customer.Name, 0);
    }

    public async Task<MappingDto> VerifyAsync(Guid mappingId, CancellationToken ct)
    {
        var mapping = await db.CustomerIntegrationMappings.SingleOrDefaultAsync(m => m.Id == mappingId, ct) ?? throw new NotFoundException();
        mapping.IsVerified = true;
        mapping.VerifiedByUserId = access.Current.UserId;
        mapping.VerifiedUtc = clock.GetUtcNow().UtcDateTime;
        audit.Stage(new AuditEntry(AuditCategories.Integration, "mapping.verify", AuditOutcome.Success, "CustomerIntegrationMapping", mapping.Id.ToString(), mapping.CustomerId, new { mapping.IntegrationInstanceId, mapping.SourceTenantReference }));
        await db.SaveChangesAsync(ct);
        return await SingleAsync(mapping, ct);
    }

    public async Task<MappingDto> UpdateAsync(Guid mappingId, MappingUpdateRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var mapping = await db.CustomerIntegrationMappings.SingleOrDefaultAsync(m => m.Id == mappingId, ct) ?? throw new NotFoundException();
        var instance = await db.IntegrationInstances.AsNoTracking().SingleAsync(i => i.Id == mapping.IntegrationInstanceId, ct);
        PollingIntervalResolver.Validate(request.PollingIntervalSeconds, "pollingIntervalSeconds", runtime.Manifest(instance.TypeKey)?.MinimumPollingIntervalSeconds);
        var before = mapping.PollingIntervalSeconds;
        mapping.PollingIntervalSeconds = request.PollingIntervalSeconds;
        audit.Stage(new AuditEntry(AuditCategories.Integration, "mapping.update", AuditOutcome.Success, "CustomerIntegrationMapping", mapping.Id.ToString(), mapping.CustomerId, new { before, after = mapping.PollingIntervalSeconds }));
        await db.SaveChangesAsync(ct);
        return await SingleAsync(mapping, ct);
    }

    public async Task DeleteAsync(Guid mappingId, CancellationToken ct)
    {
        var mapping = await db.CustomerIntegrationMappings.SingleOrDefaultAsync(m => m.Id == mappingId, ct) ?? throw new NotFoundException();
        if (await db.MonitoringRecords.IgnoreQueryFilters().AnyAsync(r => r.IntegrationInstanceId == mapping.IntegrationInstanceId && r.SourceTenantId == mapping.SourceTenantReference, ct))
        {
            throw new ConflictException("Monitoring records exist for this mapping. Retire them through a discovery review first.");
        }

        db.CustomerIntegrationMappings.Remove(mapping);
        audit.Stage(new AuditEntry(AuditCategories.Integration, "mapping.delete", AuditOutcome.Success, "CustomerIntegrationMapping", mapping.Id.ToString(), mapping.CustomerId, new { mapping.IntegrationInstanceId, mapping.SourceTenantReference }));
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<JobExecutionDto>> ListJobsAsync(Guid instanceId, CancellationToken ct)
    {
        var name = PollingService.JobName(instanceId);
        return await db.JobExecutions.AsNoTracking().Where(j => j.JobName == name).OrderByDescending(j => j.StartedUtc).Take(25)
            .Select(j => new JobExecutionDto(j.Id, j.StartedUtc, j.FinishedUtc, j.Outcome.ToString(), j.ErrorSummary)).ToListAsync(ct);
    }

    private async Task<MappingDto> SingleAsync(CustomerIntegrationMapping mapping, CancellationToken ct)
    {
        var name = await db.Customers.AsNoTracking().Where(c => c.Id == mapping.CustomerId).Select(c => c.Name).SingleOrDefaultAsync(ct) ?? "(unknown)";
        var count = await db.MonitoringRecords.AsNoTracking().CountAsync(r => r.IntegrationInstanceId == mapping.IntegrationInstanceId && r.SourceTenantId == mapping.SourceTenantReference && r.RetiredUtc == null, ct);
        return ToDto(mapping, name, count);
    }

    private static MappingDto ToDto(CustomerIntegrationMapping m, string customerName, int records) =>
        new(m.Id, m.IntegrationInstanceId, m.CustomerId, customerName, m.SourceTenantReference, m.SourceTenantDisplayName, m.IsVerified, m.VerifiedUtc, m.PollingIntervalSeconds, records);
}
