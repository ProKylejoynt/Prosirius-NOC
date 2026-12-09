using Prosirius.Noc.Domain.Common;

namespace Prosirius.Noc.Domain.Operations;

public enum AuditOutcome
{
    Success = 1,
    Failure = 2,
    Denied = 3,
}

/// <summary>Audit categories required by master specification section 14.</summary>
public static class AuditCategories
{
    public const string Authentication = "authentication";
    public const string Authorization = "authorization";
    public const string Hierarchy = "hierarchy";
    public const string Access = "access";
    public const string Integration = "integration";
    public const string Secrets = "secrets";
    public const string Settings = "settings";
    public const string Dashboard = "dashboard";
    public const string Ticket = "ticket";
    public const string RemoteAction = "remote-action";
    public const string Report = "report";
    public const string Backup = "backup";
    public const string Update = "update";
    public const string Error = "error";
    public const string System = "system";
}

/// <summary>Append-only audit record. Details are redacted before storage.</summary>
public sealed class AuditEvent
{
    public long Id { get; set; }
    public DateTime TimestampUtc { get; set; }
    public Guid? ActorUserId { get; set; }
    public string ActorDisplayName { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public AuditOutcome Outcome { get; set; }
    public string? TargetType { get; set; }
    public string? TargetId { get; set; }
    public Guid? CustomerId { get; set; }
    public string? CorrelationId { get; set; }
    public string? RemoteAddress { get; set; }
    public string? DetailsJson { get; set; }
}

public enum JobOutcome
{
    Running = 0,
    Succeeded = 1,
    Failed = 2,
    Cancelled = 3,
}

/// <summary>Execution record for a background job (scheduler, polling, reports, backups).</summary>
public sealed class JobExecution : Entity
{
    public string JobName { get; set; } = string.Empty;
    public DateTime StartedUtc { get; set; }
    public DateTime? FinishedUtc { get; set; }
    public JobOutcome Outcome { get; set; }
    public string? ErrorSummary { get; set; }
}

/// <summary>Periodic host/application health sample (completed in Phase 8).</summary>
public sealed class SystemHealthSample : Entity
{
    public DateTime SampledUtc { get; set; }
    public double? CpuPercent { get; set; }
    public long WorkingSetBytes { get; set; }
    public long? SystemAvailableMemoryBytes { get; set; }
    public long? DiskFreeBytes { get; set; }
}

/// <summary>Placeholder for Phase 7 reporting.</summary>
public sealed class ReportDefinition : Entity, ICustomerOwned
{
    public Guid CustomerId { get; set; }
    public string Name { get; set; } = string.Empty;
}

/// <summary>Placeholder for Phase 8 backups.</summary>
public sealed class BackupDefinition : Entity
{
    public string Name { get; set; } = string.Empty;
    public string DestinationType { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
}

/// <summary>Placeholder for Phase 8 trusted update packages.</summary>
public sealed class UpdatePackageRecord : Entity
{
    public string FileName { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public string Status { get; set; } = "Rejected";
}
