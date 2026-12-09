using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Domain.Common;
using Prosirius.Noc.Domain.Integrations;
using Prosirius.Noc.Domain.Monitoring;
using Prosirius.Noc.Domain.Operations;
using Prosirius.Noc.Domain.Settings;

namespace Prosirius.Noc.Application.Integrations;

public sealed record CapabilityDto(string Category, string Support, string? Evidence);
public sealed record IntegrationTypeDto(string Key, string DisplayName, string Kind, string ImplementationStatus, string EvidenceDocument, IReadOnlyList<CapabilityDto> Capabilities, bool SupportsSourceLinks, int VerifiedActionCount, int InstanceCount);
public sealed record IntegrationInstanceDto(Guid Id, string TypeKey, string Name, bool IsEnabled, bool HasCredential, int? PollingIntervalSeconds, string HealthState, DateTime? LastSuccessUtc, DateTime? LastAttemptUtc, int ConsecutiveFailureCount, string? LastErrorSummary, string StatusMessage);
public sealed record IntegrationInstanceRequest(string TypeKey, string Name, bool IsEnabled, int? PollingIntervalSeconds, Guid? CredentialSecretId);
public sealed record SecretMetadataDto(Guid Id, string Name, string Purpose, int Version, DateTime UpdatedUtc);
public sealed record SecretWriteRequest(string Name, string Purpose, string Value);

/// <summary>
/// Administration of connector-type catalog and integration instances. Instances of types without a verified
/// implementation are kept NotConfigured and cannot be enabled, so nothing is ever represented as live.
/// </summary>
public sealed class IntegrationService(INocDbContext db, IConnectorCatalog catalog, IAuditWriter audit)
{
    public async Task<IReadOnlyList<IntegrationTypeDto>> ListTypesAsync(CancellationToken ct)
    {
        var counts = await db.IntegrationInstances.AsNoTracking().GroupBy(i => i.TypeKey).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        return catalog.Manifests.Select(m => new IntegrationTypeDto(
            m.TypeKey,
            m.DisplayName,
            m.Kind.ToString(),
            m.ImplementationStatus.ToString(),
            m.EvidenceDocument,
            m.Capabilities.Select(c => new CapabilityDto(c.Category.ToString(), c.Support.ToString(), c.Evidence)).ToList(),
            m.SupportsSourceLinks,
            m.VerifiedActions.Count,
            counts.GetValueOrDefault(m.TypeKey))).ToList();
    }

    public async Task<IReadOnlyList<IntegrationInstanceDto>> ListInstancesAsync(CancellationToken ct)
    {
        var instances = await db.IntegrationInstances.AsNoTracking().OrderBy(i => i.TypeKey).ThenBy(i => i.Name).ToListAsync(ct);
        return instances.Select(ToDto).ToList();
    }

    public async Task<IntegrationInstanceDto> CreateInstanceAsync(IntegrationInstanceRequest request, CancellationToken ct)
    {
        var manifest = await ValidateInstanceAsync(request, ct);
        var instance = new IntegrationInstance
        {
            TypeKey = manifest.TypeKey,
            Name = request.Name.Trim(),
            IsEnabled = false,
            PollingIntervalSeconds = request.PollingIntervalSeconds,
            CredentialSecretId = request.CredentialSecretId,
            HealthState = IntegrationHealthState.NotConfigured,
        };
        db.IntegrationInstances.Add(instance);
        audit.Stage(new AuditEntry(AuditCategories.Integration, "instance.create", AuditOutcome.Success, "IntegrationInstance", instance.Id.ToString(), null, new { instance.TypeKey, instance.Name, instance.PollingIntervalSeconds, hasCredential = instance.CredentialSecretId.HasValue }));
        await db.SaveChangesAsync(ct);
        return ToDto(instance);
    }

    public async Task<IntegrationInstanceDto> UpdateInstanceAsync(Guid id, IntegrationInstanceRequest request, CancellationToken ct)
    {
        var instance = await db.IntegrationInstances.SingleOrDefaultAsync(i => i.Id == id, ct) ?? throw new NotFoundException();
        if (!string.Equals(instance.TypeKey, request.TypeKey, StringComparison.Ordinal))
        {
            throw new DomainValidationException("typeKey", "The connector type of an instance cannot be changed.");
        }

        await ValidateInstanceAsync(request, ct);
        var before = new { instance.Name, instance.IsEnabled, instance.PollingIntervalSeconds, hasCredential = instance.CredentialSecretId.HasValue };
        instance.Name = request.Name.Trim();
        instance.IsEnabled = request.IsEnabled;
        instance.PollingIntervalSeconds = request.PollingIntervalSeconds;
        instance.CredentialSecretId = request.CredentialSecretId;
        audit.Stage(new AuditEntry(AuditCategories.Integration, "instance.update", AuditOutcome.Success, "IntegrationInstance", id.ToString(), null, new { before, after = new { instance.Name, instance.IsEnabled, instance.PollingIntervalSeconds, hasCredential = instance.CredentialSecretId.HasValue } }));
        await db.SaveChangesAsync(ct);
        return ToDto(instance);
    }

    public async Task DeleteInstanceAsync(Guid id, CancellationToken ct)
    {
        var instance = await db.IntegrationInstances.SingleOrDefaultAsync(i => i.Id == id, ct) ?? throw new NotFoundException();
        if (await db.MonitoringRecords.IgnoreQueryFilters().AnyAsync(m => m.IntegrationInstanceId == id, ct) ||
            await db.CustomerIntegrationMappings.IgnoreQueryFilters().AnyAsync(m => m.IntegrationInstanceId == id, ct))
        {
            throw new ConflictException("The instance still has customer mappings or monitoring records.");
        }

        db.IntegrationInstances.Remove(instance);
        audit.Stage(new AuditEntry(AuditCategories.Integration, "instance.delete", AuditOutcome.Success, "IntegrationInstance", id.ToString(), null, new { instance.TypeKey, instance.Name }));
        await db.SaveChangesAsync(ct);
    }

    private async Task<ConnectorManifest> ValidateInstanceAsync(IntegrationInstanceRequest request, CancellationToken ct)
    {
        var manifest = catalog.Find(request.TypeKey ?? string.Empty) ?? throw new DomainValidationException("typeKey", "Unknown connector type. New connector types require developer implementation.");
        new Validate().Required("name", request.Name, IntegrationInstance.NameMaxLength).ThrowIfInvalid();
        PollingIntervalResolver.Validate(request.PollingIntervalSeconds, "pollingIntervalSeconds", manifest.MinimumPollingIntervalSeconds);
        if (request.IsEnabled && (catalog.GetImplementation(manifest.TypeKey) is null || manifest.ImplementationStatus == ConnectorImplementationStatus.AwaitingVerifiedDocumentation))
        {
            throw new DomainValidationException("isEnabled", $"{manifest.DisplayName} cannot be enabled: no connector has been implemented from verified documentation.");
        }

        if (request.CredentialSecretId is { } secretId && !await db.Secrets.AnyAsync(s => s.Id == secretId, ct))
        {
            throw new DomainValidationException("credentialSecretId", "Unknown secret reference.");
        }

        return manifest;
    }

    private IntegrationInstanceDto ToDto(IntegrationInstance i)
    {
        var implemented = catalog.GetImplementation(i.TypeKey) is not null;
        var message = !implemented
            ? "Not configured: no connector has been implemented from verified vendor documentation. No data is collected."
            : !i.IsEnabled ? "Disabled." : i.HealthState.ToString();
        return new IntegrationInstanceDto(i.Id, i.TypeKey, i.Name, i.IsEnabled, i.CredentialSecretId.HasValue, i.PollingIntervalSeconds,
            implemented ? i.HealthState.ToString() : nameof(IntegrationHealthState.NotConfigured),
            i.LastSuccessUtc, i.LastAttemptUtc, i.ConsecutiveFailureCount, i.LastErrorSummary, message);
    }
}

/// <summary>
/// Write-only management of encrypted secrets. Values are never returned; only metadata is listed.
/// </summary>
public sealed class SecretService(INocDbContext db, ISecretProtector protector, IAuditWriter audit)
{
    public const int MaxSecretLength = 8192;

    public async Task<IReadOnlyList<SecretMetadataDto>> ListAsync(CancellationToken ct) =>
        await db.Secrets.AsNoTracking().OrderBy(s => s.Name).Select(s => new SecretMetadataDto(s.Id, s.Name, s.Purpose, s.Version, s.UpdatedUtc)).ToListAsync(ct);

    public async Task<SecretMetadataDto> CreateAsync(SecretWriteRequest request, CancellationToken ct)
    {
        Check(request);
        if (await db.Secrets.AnyAsync(s => s.Name == request.Name.Trim(), ct))
        {
            throw new ConflictException("A secret with that name already exists; rotate it instead.");
        }

        var secret = new SecretEntry { Name = request.Name.Trim(), Purpose = request.Purpose.Trim(), ProtectedValue = protector.Protect(request.Value) };
        db.Secrets.Add(secret);
        audit.Stage(new AuditEntry(AuditCategories.Secrets, "secret.create", AuditOutcome.Success, "Secret", secret.Id.ToString(), null, new { secret.Name, secret.Purpose }));
        await db.SaveChangesAsync(ct);
        return new SecretMetadataDto(secret.Id, secret.Name, secret.Purpose, secret.Version, secret.UpdatedUtc);
    }

    public async Task<SecretMetadataDto> RotateAsync(Guid id, SecretWriteRequest request, CancellationToken ct)
    {
        Check(request);
        var secret = await db.Secrets.SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException();
        secret.ProtectedValue = protector.Protect(request.Value);
        secret.Purpose = request.Purpose.Trim();
        secret.Version++;
        audit.Stage(new AuditEntry(AuditCategories.Secrets, "secret.rotate", AuditOutcome.Success, "Secret", id.ToString(), null, new { secret.Name, secret.Version }));
        await db.SaveChangesAsync(ct);
        return new SecretMetadataDto(secret.Id, secret.Name, secret.Purpose, secret.Version, secret.UpdatedUtc);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var secret = await db.Secrets.SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException();
        if (await db.IntegrationInstances.AnyAsync(i => i.CredentialSecretId == id, ct))
        {
            throw new ConflictException("The secret is referenced by an integration instance.");
        }

        db.Secrets.Remove(secret);
        audit.Stage(new AuditEntry(AuditCategories.Secrets, "secret.delete", AuditOutcome.Success, "Secret", id.ToString(), null, new { secret.Name }));
        await db.SaveChangesAsync(ct);
    }

    private static void Check(SecretWriteRequest request) =>
        new Validate()
            .Required("name", request.Name, 100)
            .Required("purpose", request.Purpose, 200)
            .That(!string.IsNullOrEmpty(request.Value), "value", "Required.")
            .That((request.Value?.Length ?? 0) <= MaxSecretLength, "value", $"Must be {MaxSecretLength} characters or fewer.")
            .ThrowIfInvalid();
}
