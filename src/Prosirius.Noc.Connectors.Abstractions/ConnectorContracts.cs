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

/// <summary>A documented source field an administrator may choose to store and display.</summary>
public sealed record SourceFieldDeclaration(string Key, string DisplayName, string AppliesTo, string Evidence);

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
    int? MinimumPollingIntervalSeconds,
    IReadOnlyList<SeverityRule>? SeverityRules = null,
    IReadOnlyList<SourceFieldDeclaration>? VerifiedFields = null)
{
    public IReadOnlyList<SeverityRule> Severities => SeverityRules ?? [];

    public IReadOnlyList<SourceFieldDeclaration> Fields => VerifiedFields ?? [];

    public CapabilitySupport SupportFor(MonitoringCategory category) =>
        Capabilities.FirstOrDefault(c => c.Category == category)?.Support ?? CapabilitySupport.Unverified;

    public bool HasAction(string actionKey) => VerifiedActions.Any(a => string.Equals(a.ActionKey, actionKey, StringComparison.Ordinal));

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

/// <summary>
/// A source object found by discovery. <paramref name="ObjectKind"/> distinguishes object types within one platform
/// (for example asset or room); <paramref name="ParentSourceObjectId"/> links an object to its container.
/// Attributes contain only documented fields.
/// </summary>
public sealed record DiscoveredDevice(
    string SourceObjectId,
    string DisplayName,
    IReadOnlyDictionary<string, string?> Attributes,
    string ObjectKind = "device",
    string? ParentSourceObjectId = null);

/// <summary>Objects found by discovery, plus counts of items skipped because they were not recognised.</summary>
public sealed record DiscoveryResult(IReadOnlyList<DiscoveredDevice> Devices, IReadOnlyDictionary<string, int> Warnings);

/// <summary>An alarm as reported by the source. Severity is the original source value.</summary>
public sealed record ObservedAlarm(
    string SourceAlarmId,
    string SourceSeverity,
    string Summary,
    DateTime RaisedUtc,
    bool IsActive,
    DateTime? ClearedUtc = null,
    bool Acknowledged = false,
    string? AcknowledgedBy = null,
    DateTime? AcknowledgedUtc = null);

public sealed record DeviceObservation(string SourceObjectId, LiveState State, string? SourceStateText, DateTime ObservedUtc, IReadOnlyList<ObservedAlarm> Alarms);

/// <summary>An alarm the NOC currently holds open for a tenant, so the connector can resolve alarms that disappear.</summary>
public sealed record TrackedAlarm(string SourceAlarmId, DateTime RaisedUtc);

public sealed record PollRequest(IReadOnlyCollection<TrackedAlarm> OpenAlarms);

/// <summary>
/// The outcome of one poll of one source tenant. Observations cover every object the source returned. Alarm ids in
/// <see cref="NoLongerReportedAlarmIds"/> were open in the NOC but the source no longer returns them at all.
/// Warnings are counts of items that were skipped (never guessed), surfaced as Degraded health.
/// </summary>
public sealed record PollResult(
    IReadOnlyList<DeviceObservation> Observations,
    IReadOnlyCollection<string> NoLongerReportedAlarmIds,
    IReadOnlyDictionary<string, int> Warnings);

/// <summary>A historical alarm with the source object it belongs to (null when the source gives no target).</summary>
public sealed record HistoricalAlarm(string? SourceObjectId, ObservedAlarm Alarm);

public sealed record SourceActionResult(bool Succeeded, string Summary);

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

    /// <summary>Validates non-secret instance settings. Returns field errors; empty when valid.</summary>
    IReadOnlyDictionary<string, string[]> ValidateSettings(string settingsJson);

    Task<ConnectionTestResult> TestConnectionAsync(ConnectorContext context, CancellationToken cancellationToken);

    Task<IReadOnlyList<DiscoveredTenant>> DiscoverTenantsAsync(ConnectorContext context, CancellationToken cancellationToken);

    Task<DiscoveryResult> DiscoverDevicesAsync(ConnectorContext context, string sourceTenantId, CancellationToken cancellationToken);

    Task<PollResult> PollAsync(ConnectorContext context, string sourceTenantId, PollRequest request, CancellationToken cancellationToken);

    /// <summary>Builds a verified, validated source-portal link, or null when no verified format exists.</summary>
    Uri? BuildSourceLink(ConnectorContext context, SourceIdentity identity);
}

/// <summary>Implemented by connectors whose source documents alarm history.</summary>
public interface IAlarmHistorySource
{
    Task<IReadOnlyList<HistoricalAlarm>> ReadAlarmHistoryAsync(ConnectorContext context, string sourceTenantId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken);
}

/// <summary>Implemented by connectors with verified remote actions (declared in the manifest).</summary>
public interface ISourceActionExecutor
{
    Task<SourceActionResult> ExecuteAsync(ConnectorContext context, string actionKey, string sourceTargetId, CancellationToken cancellationToken);
}

/// <summary>Base for connector failures. Messages are safe to store and display: no secrets or payloads.</summary>
public class ConnectorException : Exception
{
    public ConnectorException()
        : base("The connector call failed.")
    {
    }

    public ConnectorException(string message)
        : base(message)
    {
    }

    public ConnectorException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>True when retrying later may succeed; false for credential or configuration problems.</summary>
    public bool IsTransient { get; init; }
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
