using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Domain.Integrations;
using Prosirius.Noc.Domain.Monitoring;

namespace Prosirius.Noc.Connectors.Utelogy;

/// <summary>
/// Everything the Utelogy connector declares, with evidence from docs/integrations/utelogy.md:
/// UG = U-Manage REST API Developers Guide (21 June 2023); SW = Swagger 2.0 "Utelogy.Rest.Gateway.Portal" v1.
/// </summary>
public static class UtelogyManifest
{
    public const string AcknowledgeAlertAction = "acknowledge-alert";
    public const string AssetKind = "asset";
    public const string RoomKind = "room";

    /// <summary>
    /// A NOC-side record, one per mapped U-Manage account, holding active alerts whose TargetInfo is not a discovered
    /// asset or room (for example a server or tether connection), so that no active alert is hidden. It is not a
    /// Utelogy object, has no source attributes, and is proposed by discovery like any other record.
    /// </summary>
    public const string AccountKind = "account";

    /// <summary>No published rate limit exists (SW only defines RateLimitExceeded), so polling is held at the 5-minute default or slower.</summary>
    public const int MinimumPollingSeconds = 300;

    public static readonly Uri DefaultBaseUrl = new("https://portal.utelogy.com/");

    private const string DecisionEvidence = "Prosirius decision 2026-12-09 (docs/integrations/utelogy.md)";

    public static IReadOnlyList<SeverityRule> SeverityRules { get; } =
    [
        new("Critical", NormalisedSeverity.Critical, "SW AlertDocument.Severity; " + DecisionEvidence),
        new("Error", NormalisedSeverity.Critical, "SW AlertDocument.Severity; " + DecisionEvidence),
        new("Warning", NormalisedSeverity.Warning, "SW AlertDocument.Severity; " + DecisionEvidence),
        new("Ok", NormalisedSeverity.Information, "SW AlertDocument.Severity; " + DecisionEvidence),
    ];

    /// <summary>Documented fields an administrator may select. Keys are "kind.Field" using SW property names.</summary>
    public static IReadOnlyList<SourceFieldDeclaration> Fields { get; } =
    [
        Asset("Reference", "Reference"),
        Asset("ModelName", "Model"),
        Asset("ManufacturerName", "Manufacturer"),
        Asset("ManufacturerCode", "Manufacturer code"),
        Asset("DeviceKindName", "Device kind"),
        Asset("DeviceKindCode", "Device kind code"),
        Asset("RoomName", "Room name"),
        Asset("RoomKind", "Room kind"),
        Asset("LocationName", "Location"),
        Asset("DeviceID", "Device ID"),
        Asset("ClmID", "CLM ID"),
        Asset("Notes", "Notes"),
        Asset("CreateTimestamp", "Created (UTC)"),
        Room("Name", "Room name"),
        Room("LocationName", "Location"),
        Room("ClmName", "CLM name"),
        Room("IsPool", "Is pool"),
        Room("IsManual", "Is manual"),
        Room("ClmService.HostName", "CLM host name"),
        Room("ClmService.ExecState", "CLM execution state"),
        Room("ClmService.IsReporting", "CLM reporting"),
        Room("ClmService.StatusTimestamp", "CLM status time (UTC)"),
    ];

    public static ConnectorManifest Manifest { get; } = new(
        IntegrationTypeKeys.Utelogy,
        "Utelogy Cloud",
        IntegrationKind.Monitoring,
        ConnectorImplementationStatus.LiveVerified,
        "docs/integrations/utelogy.md",
        [
            new(MonitoringCategory.ActiveFaults, CapabilitySupport.Supported, "UG p.8; SW Alert_ListActiveAlerts, AlertDocument"),
            new(MonitoringCategory.DeviceHealth, CapabilitySupport.Supported, "Derived from active alerts and room ClmService.IsReporting; " + DecisionEvidence),
            new(MonitoringCategory.RoomAvStatus, CapabilitySupport.Supported, "SW Room_ListRooms, RoomDocument.ClmService (payload envelope to be confirmed live, D3)"),
            new(MonitoringCategory.DeviceAvailability, CapabilitySupport.Unsupported, "No online/offline field in UG or SW"),
            new(MonitoringCategory.HistoricalAvailability, CapabilitySupport.Unsupported, "No availability history in UG or SW; local 90-day fallback history is kept"),
            new(MonitoringCategory.NetworkInfrastructure, CapabilitySupport.Unsupported, "Not in SW"),
            new(MonitoringCategory.SiteConnectivity, CapabilitySupport.Unsupported, "Not in SW"),
            new(MonitoringCategory.Firmware, CapabilitySupport.Unsupported, "Not in SW"),
            new(MonitoringCategory.Configuration, CapabilitySupport.Unsupported, "Not in SW"),
            new(MonitoringCategory.Diagnostics, CapabilitySupport.Unsupported, "Not in SW"),
            new(MonitoringCategory.PerformanceTrends, CapabilitySupport.Unverified, "SW MetricValue exists but metric keys are not documented"),
        ],
        [new SourceActionDeclaration(AcknowledgeAlertAction, "Acknowledge alert in Utelogy", "UG p.8; SW Alert_AcknowledgeAlert (GET /api/alert/{id}/acknowledge)")],
        SupportsSourceLinks: false,
        MinimumPollingIntervalSeconds: MinimumPollingSeconds,
        SeverityRules,
        Fields);

    private static SourceFieldDeclaration Asset(string field, string label) => new($"{AssetKind}.{field}", label, AssetKind, "SW AssetDocument." + field);

    private static SourceFieldDeclaration Room(string field, string label) => new($"{RoomKind}.{field}", label, RoomKind, "SW RoomDocument." + field);
}
