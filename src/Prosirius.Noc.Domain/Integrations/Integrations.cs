using Prosirius.Noc.Domain.Common;

namespace Prosirius.Noc.Domain.Integrations;

/// <summary>Stable keys for connector types. A type exists here only once a developer has added it.</summary>
public static class IntegrationTypeKeys
{
    public const string Utelogy = "utelogy";
    public const string XioCloud = "crestron-xio-cloud";
    public const string Ymcs = "yealink-ymcs";
    public const string MaxhubPivotPlus = "maxhub-pivot-plus";
    public const string ZohoDesk = "zoho-desk";

    public static readonly IReadOnlyList<string> All = [Utelogy, XioCloud, Ymcs, MaxhubPivotPlus, ZohoDesk];
}

public enum IntegrationKind
{
    Monitoring = 1,
    Ticketing = 2,
}

/// <summary>How far implementation of a connector type has progressed. Drives truthful UI states.</summary>
public enum ConnectorImplementationStatus
{
    /// <summary>No connector code exists; vendor documentation has not been verified.</summary>
    AwaitingVerifiedDocumentation = 0,

    /// <summary>Connector code exists and passes fixture-based contract tests; live access not yet proven.</summary>
    ImplementedNotLiveVerified = 1,

    /// <summary>Connector has passed a sanctioned live smoke test.</summary>
    LiveVerified = 2,
}

/// <summary>Reference data describing a supported (or planned) connector type.</summary>
public sealed class IntegrationType : Entity
{
    public string Key { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public IntegrationKind Kind { get; set; }
    public ConnectorImplementationStatus ImplementationStatus { get; set; }

    /// <summary>Path of the evidence record under docs/integrations.</summary>
    public string EvidenceDocument { get; set; } = string.Empty;
}

public enum IntegrationHealthState
{
    /// <summary>Instance exists but has no verified connector or no complete configuration.</summary>
    NotConfigured = 0,
    Unknown = 1,
    Healthy = 2,
    Degraded = 3,

    /// <summary>Source platform cannot be reached or rejects the credentials. Device state becomes Unknown.</summary>
    Disconnected = 4,
    Disabled = 5,
}

/// <summary>An administrator-configured instance of a supported connector type (for example one MSP account).</summary>
public sealed class IntegrationInstance : Entity
{
    public const int NameMaxLength = 200;

    public string TypeKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>Disabled by default; cannot be enabled while the connector type is not implemented.</summary>
    public bool IsEnabled { get; set; }

    /// <summary>Reference to an entry in the separate encrypted secret store. Never the secret itself.</summary>
    public Guid? CredentialSecretId { get; set; }

    /// <summary>Non-secret connector settings as JSON, validated by the connector type.</summary>
    public string SettingsJson { get; set; } = "{}";

    /// <summary>Platform-level polling override in seconds; null falls back to the application default.</summary>
    public int? PollingIntervalSeconds { get; set; }

    public IntegrationHealthState HealthState { get; set; } = IntegrationHealthState.NotConfigured;
    public DateTime? LastSuccessUtc { get; set; }
    public DateTime? LastAttemptUtc { get; set; }
    public DateTime? NextRunUtc { get; set; }
    public int ConsecutiveFailureCount { get; set; }

    /// <summary>Redacted error summary; never contains credentials or raw payloads.</summary>
    public string? LastErrorSummary { get; set; }
}

/// <summary>Maps a NOC customer to a customer/tenant reference inside one connector instance.</summary>
public sealed class CustomerIntegrationMapping : Entity, ICustomerOwned
{
    public Guid CustomerId { get; set; }
    public Guid IntegrationInstanceId { get; set; }
    public string SourceTenantReference { get; set; } = string.Empty;
    public string? SourceTenantDisplayName { get; set; }

    /// <summary>Mappings are inactive until an administrator verifies them.</summary>
    public bool IsVerified { get; set; }
    public Guid? VerifiedByUserId { get; set; }
    public DateTime? VerifiedUtc { get; set; }

    /// <summary>Customer-level polling override in seconds.</summary>
    public int? PollingIntervalSeconds { get; set; }
}
