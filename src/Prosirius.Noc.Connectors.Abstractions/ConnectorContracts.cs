using Prosirius.Noc.Domain.Integrations;
using Prosirius.Noc.Domain.Monitoring;

namespace Prosirius.Noc.Connectors.Abstractions;

/// <summary>Verification level of one declared capability.</summary>
public enum CapabilitySupport
{
    /// <summary>Not yet established from official documentation. Treated exactly like Unsupported at runtime.</summary>
    Unverified = 0,

    /// <summary>Official documentation shows the source does not expose this.</summary>
    Unsupported = 1,

    /// <summary>Supported per cited documentation and covered by contract tests.</summary>
    Supported = 2,
}

public sealed record CapabilityDeclaration(MonitoringCategory Category, CapabilitySupport Support, string? Evidence);

public sealed record SourceActionDeclaration(string ActionKey, string DisplayName, string Evidence);

/// <summary>
/// What a connector type actually supports, with documentation evidence. The UI and server only expose features
/// declared Supported here; everything else is shown as unavailable.
/// </summary>
public sealed record ConnectorManifest(
    string TypeKey,
    string DisplayName,
    IntegrationKind Kind,
    ConnectorImplementationStatus ImplementationStatus,
    string EvidenceDocument,
    IReadOnlyList<CapabilityDeclaration> Capabilities,
    IReadOnlyList<SourceActionDeclaration> VerifiedActions,
    bool SupportsSourceLinks,
    int? MinimumPollingIntervalSeconds)
{
    public CapabilitySupport SupportFor(MonitoringCategory category) =>
        Capabilities.FirstOrDefault(c => c.Category == category)?.Support ?? CapabilitySupport.Unverified;

    /// <summary>A manifest for a connector type with no verified documentation: every capability is Unverified.</summary>
    public static ConnectorManifest AwaitingDocumentation(string typeKey, string displayName, IntegrationKind kind) => new(
        typeKey,
        displayName,
        kind,
        ConnectorImplementationStatus.AwaitingVerifiedDocumentation,
        $"docs/integrations/{typeKey}.md",
        Enum.GetValues<MonitoringCategory>().Select(c => new CapabilityDeclaration(c, CapabilitySupport.Unverified, null)).ToList(),
        [],
        SupportsSourceLinks: false,
        MinimumPollingIntervalSeconds: null);
}

public sealed record ConnectionTestResult(bool Succeeded, string Summary);

public sealed record DiscoveredTenant(string SourceTenantId, string DisplayName);

public sealed record DiscoveredDevice(string SourceObjectId, string DisplayName, IReadOnlyDictionary<string, string?> Attributes);

public sealed record ObservedAlarm(string SourceAlarmId, string SourceSeverity, string Summary, DateTime RaisedUtc, bool IsActive);

public sealed record DeviceObservation(string SourceObjectId, LiveState State, string? SourceStateText, DateTime ObservedUtc, IReadOnlyList<ObservedAlarm> Alarms);

/// <summary>Context handed to a connector for one instance. Secrets are resolved server-side only.</summary>
public sealed record ConnectorContext(Guid IntegrationInstanceId, string SettingsJson, Func<CancellationToken, Task<string?>> ResolveCredentialAsync);

/// <summary>
/// The contract every monitoring connector implements. Implementations must use pagination, timeouts,
/// cancellation, bounded retry with backoff, rate-limit handling, idempotent upserts and redacted logging.
/// Methods for capabilities the manifest does not declare Supported must throw <see cref="CapabilityNotSupportedException"/>.
/// </summary>
public interface IMonitoringConnector
{
    ConnectorManifest Manifest { get; }

    Task<ConnectionTestResult> TestConnectionAsync(ConnectorContext context, CancellationToken cancellationToken);

    IAsyncEnumerable<DiscoveredTenant> DiscoverTenantsAsync(ConnectorContext context, CancellationToken cancellationToken);

    IAsyncEnumerable<DiscoveredDevice> DiscoverDevicesAsync(ConnectorContext context, string sourceTenantId, CancellationToken cancellationToken);

    IAsyncEnumerable<DeviceObservation> PollAsync(ConnectorContext context, string sourceTenantId, CancellationToken cancellationToken);

    /// <summary>Builds a verified, validated source-portal link, or null when no verified format exists.</summary>
    Uri? BuildSourceLink(ConnectorContext context, SourceIdentity identity);
}

public sealed class CapabilityNotSupportedException : Exception
{
    public CapabilityNotSupportedException()
        : base("The connector does not declare this capability as verified.")
    {
    }

    public CapabilityNotSupportedException(string message)
        : base(message)
    {
    }

    public CapabilityNotSupportedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Registry of connector types known to this build.</summary>
public interface IConnectorCatalog
{
    IReadOnlyList<ConnectorManifest> Manifests { get; }

    ConnectorManifest? Find(string typeKey);

    /// <summary>Returns an implementation only when one exists; null for types awaiting documentation.</summary>
    IMonitoringConnector? GetImplementation(string typeKey);
}
