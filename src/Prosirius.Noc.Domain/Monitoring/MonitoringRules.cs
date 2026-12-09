using Prosirius.Noc.Domain.Common;
using Prosirius.Noc.Domain.Integrations;

namespace Prosirius.Noc.Domain.Monitoring;

/// <summary>Result of evaluating whether a reported state may be shown as current.</summary>
public readonly record struct EffectiveLiveState(LiveState State, bool IsCurrent, DateTime? LastSuccessfulSyncUtc, string? Reason)
{
    public static EffectiveLiveState Current(LiveState state, DateTime lastSync) => new(state, true, lastSync, null);

    public static EffectiveLiveState Stale(DateTime? lastSync, string reason) => new(LiveState.Unknown, false, lastSync, reason);
}

/// <summary>
/// Decides whether a monitoring record's reported state is current. Cached source status is never shown as current:
/// when the connector is not healthy or the last successful sync is older than the staleness window, the
/// effective state is Unknown and the record is excluded from current operational totals.
/// </summary>
public static class LiveStateEvaluator
{
    /// <summary>A record is stale once it misses this many polling intervals.</summary>
    public const int StaleAfterMissedIntervals = 2;

    public static EffectiveLiveState Evaluate(
        LiveState reportedState,
        DateTime? lastSuccessfulSyncUtc,
        IntegrationHealthState connectorHealth,
        TimeSpan pollingInterval,
        DateTime nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(pollingInterval, TimeSpan.Zero);

        if (connectorHealth is IntegrationHealthState.Disconnected)
        {
            return EffectiveLiveState.Stale(lastSuccessfulSyncUtc, "Integration disconnected");
        }

        if (connectorHealth is IntegrationHealthState.NotConfigured or IntegrationHealthState.Disabled or IntegrationHealthState.Unknown)
        {
            return EffectiveLiveState.Stale(lastSuccessfulSyncUtc, "Integration not available");
        }

        if (lastSuccessfulSyncUtc is null)
        {
            return EffectiveLiveState.Stale(null, "Never synchronised");
        }

        var age = nowUtc - lastSuccessfulSyncUtc.Value;
        if (age > pollingInterval * StaleAfterMissedIntervals)
        {
            return EffectiveLiveState.Stale(lastSuccessfulSyncUtc, "Last successful sync is too old");
        }

        return EffectiveLiveState.Current(reportedState, lastSuccessfulSyncUtc.Value);
    }
}

/// <summary>
/// Resolves the effective polling interval. Precedence: device, then customer mapping, then platform instance,
/// then the application default. The result is clamped to the connector's documented minimum.
/// </summary>
public static class PollingIntervalResolver
{
    public const int DefaultSeconds = 300;
    public const int AbsoluteMinimumSeconds = 60;
    public const int AbsoluteMaximumSeconds = 86_400;

    public static TimeSpan Resolve(int applicationDefaultSeconds, int? platformSeconds, int? customerSeconds, int? deviceSeconds, int? connectorMinimumSeconds)
    {
        var chosen = deviceSeconds ?? customerSeconds ?? platformSeconds ?? applicationDefaultSeconds;
        var floor = Math.Max(AbsoluteMinimumSeconds, connectorMinimumSeconds ?? AbsoluteMinimumSeconds);
        return TimeSpan.FromSeconds(Math.Clamp(chosen, floor, AbsoluteMaximumSeconds));
    }

    /// <summary>
    /// Interval for a connector instance whose source returns a whole account per call (so one poll serves every
    /// object): the shortest effective interval among its customer mappings and device overrides, never below the
    /// connector minimum. Device and customer overrides therefore make the poll more frequent, never less.
    /// </summary>
    public static TimeSpan ResolveForInstance(int applicationDefaultSeconds, int? platformSeconds, IEnumerable<int?> customerSeconds, IEnumerable<int> deviceSeconds, int? connectorMinimumSeconds)
    {
        ArgumentNullException.ThrowIfNull(customerSeconds);
        ArgumentNullException.ThrowIfNull(deviceSeconds);
        var candidates = customerSeconds.DefaultIfEmpty(null)
            .Select(c => Resolve(applicationDefaultSeconds, platformSeconds, c, null, connectorMinimumSeconds))
            .Concat(deviceSeconds.Select(d => Resolve(applicationDefaultSeconds, platformSeconds, null, d, connectorMinimumSeconds)));
        return candidates.Min();
    }

    public static void Validate(int? seconds, string field, int? connectorMinimumSeconds = null)
    {
        if (seconds is null)
        {
            return;
        }

        var floor = Math.Max(AbsoluteMinimumSeconds, connectorMinimumSeconds ?? AbsoluteMinimumSeconds);
        if (seconds < floor || seconds > AbsoluteMaximumSeconds)
        {
            throw new DomainValidationException(field, $"Polling interval must be between {floor} and {AbsoluteMaximumSeconds} seconds.");
        }
    }
}

/// <summary>One documented source-to-Prosirius severity rule.</summary>
public sealed record SeverityRule(string SourceSeverity, NormalisedSeverity Severity, string Evidence);

/// <summary>Outcome of mapping a source severity. Unmapped values are surfaced, never guessed.</summary>
public readonly record struct SeverityMappingResult(bool IsMapped, NormalisedSeverity? Severity, string SourceSeverity, string? Evidence);

/// <summary>
/// Maps source severities using a connector's documented rules. Matching is exact after trimming and is
/// case-insensitive. A severity without a documented rule is reported as unmapped so an administrator can
/// review it; it is never silently assigned a Prosirius severity.
/// </summary>
public sealed class SeverityMapper
{
    private readonly Dictionary<string, SeverityRule> _rules;

    public SeverityMapper(IEnumerable<SeverityRule> rules)
    {
        _rules = new Dictionary<string, SeverityRule>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Evidence))
            {
                throw new DomainValidationException(nameof(rule.Evidence), "Every severity rule needs documentation evidence.");
            }

            if (!_rules.TryAdd(rule.SourceSeverity.Trim(), rule))
            {
                throw new DomainValidationException(nameof(rule.SourceSeverity), $"Duplicate severity rule for '{rule.SourceSeverity}'.");
            }
        }
    }

    public SeverityMappingResult Map(string sourceSeverity)
    {
        var key = sourceSeverity?.Trim() ?? string.Empty;
        return _rules.TryGetValue(key, out var rule)
            ? new SeverityMappingResult(true, rule.Severity, sourceSeverity ?? string.Empty, rule.Evidence)
            : new SeverityMappingResult(false, null, sourceSeverity ?? string.Empty, null);
    }
}

