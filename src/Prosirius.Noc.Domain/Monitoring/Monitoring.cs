using Prosirius.Noc.Domain.Common;

namespace Prosirius.Noc.Domain.Monitoring;

/// <summary>
/// Identity of a monitoring record: source platform + connector instance + source tenant + stable source object id.
/// Names, serial numbers, models, MAC and IP addresses are deliberately not part of identity, so records
/// from different platforms are never merged, even when they describe the same physical device.
/// </summary>
public readonly record struct SourceIdentity
{
    public const int MaxComponentLength = 256;

    public SourceIdentity(string sourcePlatform, Guid integrationInstanceId, string sourceTenantId, string sourceObjectId)
    {
        SourcePlatform = Require(sourcePlatform, nameof(sourcePlatform));
        if (integrationInstanceId == Guid.Empty)
        {
            throw new DomainValidationException(nameof(integrationInstanceId), "An integration instance is required.");
        }

        IntegrationInstanceId = integrationInstanceId;
        SourceTenantId = Require(sourceTenantId, nameof(sourceTenantId));
        SourceObjectId = Require(sourceObjectId, nameof(sourceObjectId));
    }

    public string SourcePlatform { get; }
    public Guid IntegrationInstanceId { get; }
    public string SourceTenantId { get; }
    public string SourceObjectId { get; }

    private static string Require(string value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainValidationException(field, "A stable source identifier component is required.");
        }

        if (value.Length > MaxComponentLength)
        {
            throw new DomainValidationException(field, $"Must be {MaxComponentLength} characters or fewer.");
        }

        // Identity is exact: no trimming, case folding or normalisation that could collapse distinct source ids.
        return value;
    }
}

/// <summary>Live state reported by a source platform. Unknown is used whenever the value is not current.</summary>
public enum LiveState
{
    Unknown = 0,
    Online = 1,
    Offline = 2,
    Warning = 3,

    /// <summary>The source reports a critical fault on the object (distinct from Offline, which means unreachable).</summary>
    Critical = 4,
}

/// <summary>Normalised Prosirius severities. The original source severity is always retained beside it.</summary>
public enum NormalisedSeverity
{
    Information = 1,
    Warning = 2,
    Critical = 3,
}

/// <summary>Monitoring categories required by the master specification (section 10.1).</summary>
public enum MonitoringCategory
{
    DeviceAvailability = 1,
    DeviceHealth = 2,
    ActiveFaults = 3,
    HistoricalAvailability = 4,
    RoomAvStatus = 5,
    NetworkInfrastructure = 6,
    SiteConnectivity = 7,
    Firmware = 8,
    Configuration = 9,
    Diagnostics = 10,
    PerformanceTrends = 11,
}

/// <summary>
/// A device as seen by one source platform. Uniquely identified by <see cref="SourceIdentity"/>; optionally linked
/// to a hierarchy <c>Device</c>, which never causes two records to be merged.
/// </summary>
public sealed class MonitoringRecord : Entity, ICustomerOwned
{
    public Guid CustomerId { get; set; }
    public Guid? SiteId { get; set; }
    public Guid? RoomId { get; set; }
    public Guid? DeviceId { get; set; }

    public string SourcePlatform { get; set; } = string.Empty;
    public Guid IntegrationInstanceId { get; set; }
    public string SourceTenantId { get; set; } = string.Empty;
    public string SourceObjectId { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Kind of source object within its platform (for example asset or room). Not part of identity.</summary>
    public string SourceObjectKind { get; set; } = "device";

    /// <summary>Source object id of the containing object (for example the room of an asset), when documented.</summary>
    public string? ParentSourceObjectId { get; set; }

    /// <summary>Administrator-selected, documented source fields as a JSON object of strings. Nothing else is stored.</summary>
    public string AttributesJson { get; set; } = "{}";

    /// <summary>Set when an approved discovery review removed the object; retired records are not polled or counted.</summary>
    public DateTime? RetiredUtc { get; set; }

    /// <summary>Last live state reported by the source. Only treat as current via <see cref="LiveStateEvaluator"/>.</summary>
    public LiveState ReportedState { get; set; } = LiveState.Unknown;
    public string? SourceStateText { get; set; }
    public DateTime? LastSuccessfulSyncUtc { get; set; }

    /// <summary>Verified, validated source-portal link. Null until the connector's link format is verified.</summary>
    public string? SourceLink { get; set; }

    /// <summary>Device-level polling override in seconds.</summary>
    public int? PollingIntervalSeconds { get; set; }

    public SourceIdentity Identity => new(SourcePlatform, IntegrationInstanceId, SourceTenantId, SourceObjectId);

    public static MonitoringRecord Create(SourceIdentity identity, Guid customerId, string displayName) => new()
    {
        CustomerId = customerId,
        SourcePlatform = identity.SourcePlatform,
        IntegrationInstanceId = identity.IntegrationInstanceId,
        SourceTenantId = identity.SourceTenantId,
        SourceObjectId = identity.SourceObjectId,
        DisplayName = displayName,
    };
}

public enum AlarmState
{
    Active = 1,
    Cleared = 2,
}

/// <summary>
/// A source alarm. <see cref="DeduplicationKey"/> identifies one alarm lifecycle so that repeated notifications
/// for the same alarm update this row rather than creating a new one (and later never a second Zoho ticket).
/// </summary>
public sealed class Alarm : Entity, ICustomerOwned
{
    public Guid CustomerId { get; set; }
    public Guid MonitoringRecordId { get; set; }
    public string SourceAlarmId { get; set; } = string.Empty;
    public string DeduplicationKey { get; set; } = string.Empty;
    public NormalisedSeverity Severity { get; set; }
    public string SourceSeverity { get; set; } = string.Empty;

    /// <summary>Reference to the documented mapping rule that produced <see cref="Severity"/>.</summary>
    public string SeverityMappingEvidence { get; set; } = string.Empty;
    public AlarmState State { get; set; } = AlarmState.Active;
    public string Summary { get; set; } = string.Empty;
    public DateTime RaisedUtc { get; set; }
    public DateTime LastNotifiedUtc { get; set; }
    public DateTime? ClearedUtc { get; set; }
    public int NotificationCount { get; set; } = 1;

    /// <summary>Why the alarm was cleared (for example cleared at source, or no longer reported by the source).</summary>
    public string? ClearedReason { get; set; }

    public bool AcknowledgedAtSource { get; set; }
    public string? AcknowledgedBy { get; set; }
    public DateTime? AcknowledgedUtc { get; set; }

    /// <summary>Deterministic key: platform, instance, tenant, source object and source alarm id.</summary>
    public static string BuildDeduplicationKey(SourceIdentity record, string sourceAlarmId)
    {
        if (string.IsNullOrWhiteSpace(sourceAlarmId))
        {
            throw new DomainValidationException(nameof(sourceAlarmId), "A source alarm identifier is required.");
        }

        return string.Join(
            '|',
            Escape(record.SourcePlatform),
            record.IntegrationInstanceId.ToString("N"),
            Escape(record.SourceTenantId),
            Escape(record.SourceObjectId),
            Escape(sourceAlarmId));
    }

    private static string Escape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("|", "\\|", StringComparison.Ordinal);
}

/// <summary>
/// Local fallback history: one row per change of a record's reported state. Kept for 90 days only, and only for
/// sources that cannot supply availability history themselves.
/// </summary>
public sealed class StateChange : Entity, ICustomerOwned
{
    public const int RetentionDays = 90;

    public Guid CustomerId { get; set; }
    public Guid MonitoringRecordId { get; set; }
    public LiveState FromState { get; set; }
    public LiveState ToState { get; set; }
    public string? SourceStateText { get; set; }
    public DateTime ChangedUtc { get; set; }
}

public enum DiscoveryRunStatus
{
    PendingReview = 0,
    Applied = 1,
    Superseded = 2,
    Failed = 3,
}

public enum DiscoveryChangeKind
{
    Add = 1,
    Update = 2,
    Remove = 3,
}

public enum DiscoveryDecision
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
}

/// <summary>
/// One discovery of a mapped source tenant. Its changes are proposals: nothing is added, changed or retired
/// until an administrator approves the change, and records are never merged with other platforms.
/// </summary>
public sealed class DiscoveryRun : Entity, ICustomerOwned
{
    public Guid CustomerId { get; set; }
    public Guid IntegrationInstanceId { get; set; }
    public Guid CustomerIntegrationMappingId { get; set; }
    public string SourceTenantId { get; set; } = string.Empty;
    public DiscoveryRunStatus Status { get; set; }
    public DateTime StartedUtc { get; set; }
    public Guid? StartedByUserId { get; set; }
    public DateTime? AppliedUtc { get; set; }
    public Guid? AppliedByUserId { get; set; }
    public string? ErrorSummary { get; set; }
}

public sealed class DiscoveryChange : Entity, ICustomerOwned
{
    public Guid CustomerId { get; set; }
    public Guid DiscoveryRunId { get; set; }
    public DiscoveryChangeKind Kind { get; set; }
    public string SourceObjectId { get; set; } = string.Empty;
    public string SourceObjectKind { get; set; } = string.Empty;
    public string? ParentSourceObjectId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string? PreviousDisplayName { get; set; }
    public string ProposedAttributesJson { get; set; } = "{}";
    public string? PreviousAttributesJson { get; set; }
    public Guid? MonitoringRecordId { get; set; }
    public DiscoveryDecision Decision { get; set; }
}
