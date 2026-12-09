namespace Prosirius.Noc.Reporting.Abstractions;

/// <summary>Report sections required by master specification section 13.1.</summary>
public enum ReportSection
{
    ExecutiveSummary = 1,
    OverallAvailability = 2,
    AvailabilityBySiteRoomDevice = 3,
    IncidentHistory = 4,
    ResponseAndResolutionTimes = 5,
    RecurringProblems = 6,
    DeviceHealthTrends = 7,
    FirmwareCompliance = 8,
    RecommendationsAndObservations = 9,
}

public enum ReportFormat
{
    Pdf = 1,
    Excel = 2,
}

public enum MetricOrigin
{
    SourceHistory = 1,
    LocalFallback = 2,
    Unavailable = 3,
}

/// <summary>Provenance stored with every report metric. Unavailable metrics carry no value.</summary>
public sealed record MetricProvenance(string Source, DateTime RetrievedUtc, DateTime PeriodStartUtc, DateTime PeriodEndUtc, MetricOrigin Origin, string? Note);

public sealed record ReportMetric(string Name, decimal? Value, string? Unit, MetricProvenance Provenance);

public sealed record ReportRequest(Guid CustomerId, DateTime PeriodStartUtc, DateTime PeriodEndUtc, string TimeZoneId, IReadOnlyList<ReportSection> Sections);

/// <summary>Supplies data for report sections; implemented per source in Phase 7.</summary>
public interface IReportDataProvider
{
    Task<IReadOnlyList<ReportMetric>> GetMetricsAsync(ReportRequest request, ReportSection section, CancellationToken cancellationToken);
}

/// <summary>Renders a report document; PDF and Excel renderers are implemented in Phase 7.</summary>
public interface IReportRenderer
{
    ReportFormat Format { get; }

    Task RenderAsync(ReportRequest request, IReadOnlyDictionary<ReportSection, IReadOnlyList<ReportMetric>> data, Stream output, CancellationToken cancellationToken);
}
