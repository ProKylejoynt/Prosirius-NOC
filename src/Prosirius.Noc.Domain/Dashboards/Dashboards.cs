using System.Text.Json;
using System.Text.Json.Serialization;
using Prosirius.Noc.Domain.Common;

namespace Prosirius.Noc.Domain.Dashboards;

/// <summary>Dashboard widgets required by master specification section 10.1.</summary>
public enum WidgetKind
{
    HierarchyTotals = 1,
    DeviceStatusCounts = 2,
    CriticalAlarms = 3,
    OpenTicketReferences = 4,
    CustomerAvailability = 5,
    PlatformConnectivity = 6,
    RecentEvents = 7,
    AssignedIncidents = 8,
    CustomerSiteSearch = 9,
}

public enum WidgetSize
{
    Small = 1,
    Medium = 2,
    Large = 3,
}

public enum DashboardKind
{
    Standard = 1,
    Noc = 2,
}

public sealed record WidgetPlacement(WidgetKind Kind, WidgetSize Size, bool Visible);

/// <summary>A user's saved dashboard layout: ordered widget placements.</summary>
public sealed class DashboardLayout : Entity
{
    public const int MaxWidgets = 32;

    public Guid UserId { get; set; }
    public DashboardKind Kind { get; set; }
    public string WidgetsJson { get; set; } = "[]";

    private static readonly JsonSerializerOptions JsonOptions = new() { Converters = { new JsonStringEnumConverter() } };

    public IReadOnlyList<WidgetPlacement> Widgets
    {
        get => JsonSerializer.Deserialize<List<WidgetPlacement>>(WidgetsJson, JsonOptions) ?? [];
        set => WidgetsJson = JsonSerializer.Serialize(Normalise(value), JsonOptions);
    }

    public static IReadOnlyList<WidgetPlacement> DefaultWidgets(DashboardKind kind) => kind switch
    {
        DashboardKind.Noc =>
        [
            new(WidgetKind.DeviceStatusCounts, WidgetSize.Large, true),
            new(WidgetKind.CriticalAlarms, WidgetSize.Large, true),
            new(WidgetKind.PlatformConnectivity, WidgetSize.Medium, true),
            new(WidgetKind.CustomerAvailability, WidgetSize.Medium, true),
            new(WidgetKind.OpenTicketReferences, WidgetSize.Medium, true),
            new(WidgetKind.RecentEvents, WidgetSize.Medium, true),
        ],
        _ =>
        [
            new(WidgetKind.CustomerSiteSearch, WidgetSize.Large, true),
            new(WidgetKind.HierarchyTotals, WidgetSize.Medium, true),
            new(WidgetKind.DeviceStatusCounts, WidgetSize.Medium, true),
            new(WidgetKind.CriticalAlarms, WidgetSize.Medium, true),
            new(WidgetKind.PlatformConnectivity, WidgetSize.Medium, true),
            new(WidgetKind.CustomerAvailability, WidgetSize.Medium, true),
            new(WidgetKind.OpenTicketReferences, WidgetSize.Small, true),
            new(WidgetKind.AssignedIncidents, WidgetSize.Small, true),
            new(WidgetKind.RecentEvents, WidgetSize.Large, true),
        ],
    };

    /// <summary>Validates a submitted layout: known widgets and sizes, no duplicates, bounded length.</summary>
    public static IReadOnlyList<WidgetPlacement> Normalise(IReadOnlyList<WidgetPlacement> widgets)
    {
        if (widgets.Count > MaxWidgets)
        {
            throw new DomainValidationException("widgets", $"A layout may contain at most {MaxWidgets} widgets.");
        }

        var seen = new HashSet<WidgetKind>();
        foreach (var widget in widgets)
        {
            if (!Enum.IsDefined(widget.Kind) || !Enum.IsDefined(widget.Size))
            {
                throw new DomainValidationException("widgets", "Unknown widget kind or size.");
            }

            if (!seen.Add(widget.Kind))
            {
                throw new DomainValidationException("widgets", $"Widget '{widget.Kind}' appears more than once.");
            }
        }

        return widgets;
    }
}

/// <summary>Views available to the large-screen rotation (master specification section 10.2).</summary>
public enum NocView
{
    Overall = 1,
    CustomerMonitoring = 2,
    CriticalAlarms = 3,
    ActiveIncidents = 4,
    PlatformConnectivity = 5,
}

/// <summary>Large-screen rotation playlist.</summary>
public sealed class DisplayPlaylist : Entity
{
    public const int MinIntervalSeconds = 10;
    public const int MaxIntervalSeconds = 3_600;

    public string Name { get; set; } = string.Empty;
    public int IntervalSeconds { get; set; } = 30;
    public string ViewsCsv { get; set; } = string.Empty;
    public bool IsDefault { get; set; }

    public IReadOnlyList<NocView> Views
    {
        get => ViewsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<NocView>).ToList();
        set => ViewsCsv = string.Join(',', value);
    }

    public static void Validate(string name, int intervalSeconds, IReadOnlyList<NocView> views)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100)
        {
            errors["name"] = ["Name is required (100 characters or fewer)."];
        }

        if (intervalSeconds is < MinIntervalSeconds or > MaxIntervalSeconds)
        {
            errors["intervalSeconds"] = [$"Interval must be between {MinIntervalSeconds} and {MaxIntervalSeconds} seconds."];
        }

        if (views.Count == 0 || views.Any(v => !Enum.IsDefined(v)) || views.Distinct().Count() != views.Count)
        {
            errors["views"] = ["Choose one or more distinct views."];
        }

        if (errors.Count > 0)
        {
            throw new DomainValidationException(errors);
        }
    }

    public static IReadOnlyList<NocView> DefaultViews { get; } =
        [NocView.Overall, NocView.CustomerMonitoring, NocView.CriticalAlarms, NocView.ActiveIncidents, NocView.PlatformConnectivity];
}
