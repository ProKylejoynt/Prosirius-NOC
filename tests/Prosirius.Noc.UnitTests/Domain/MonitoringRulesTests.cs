using Prosirius.Noc.Domain.Common;
using Prosirius.Noc.Domain.Integrations;
using Prosirius.Noc.Domain.Monitoring;

namespace Prosirius.Noc.UnitTests.Domain;

public sealed class SourceIdentityTests
{
    private static readonly Guid UtelogyInstance = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid XioInstance = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void Same_physical_device_on_two_platforms_produces_two_distinct_identities()
    {
        var utelogy = new SourceIdentity(IntegrationTypeKeys.Utelogy, UtelogyInstance, "tenant-1", "device-42");
        var xio = new SourceIdentity(IntegrationTypeKeys.XioCloud, XioInstance, "tenant-1", "device-42");

        Assert.NotEqual(utelogy, xio);
    }

    [Fact]
    public void Records_with_identical_name_and_serial_are_still_separate_records()
    {
        var a = MonitoringRecord.Create(new SourceIdentity(IntegrationTypeKeys.Utelogy, UtelogyInstance, "t", "a"), Guid.NewGuid(), "Boardroom Codec");
        var b = MonitoringRecord.Create(new SourceIdentity(IntegrationTypeKeys.XioCloud, XioInstance, "t", "b"), a.CustomerId, "Boardroom Codec");

        Assert.NotEqual(a.Identity, b.Identity);
        Assert.NotEqual(a.Id, b.Id);
    }

    [Fact]
    public void Identity_is_exact_and_does_not_normalise_case_or_whitespace()
    {
        var lower = new SourceIdentity(IntegrationTypeKeys.Utelogy, UtelogyInstance, "t", "abc");
        var upper = new SourceIdentity(IntegrationTypeKeys.Utelogy, UtelogyInstance, "t", "ABC");
        var padded = new SourceIdentity(IntegrationTypeKeys.Utelogy, UtelogyInstance, "t", "abc ");

        Assert.NotEqual(lower, upper);
        Assert.NotEqual(lower, padded);
    }

    [Theory]
    [InlineData("", "t", "o")]
    [InlineData("p", " ", "o")]
    [InlineData("p", "t", "")]
    public void Missing_identity_components_are_rejected(string platform, string tenant, string obj)
    {
        Assert.Throws<DomainValidationException>(() => new SourceIdentity(platform, UtelogyInstance, tenant, obj));
    }

    [Fact]
    public void Empty_instance_is_rejected() =>
        Assert.Throws<DomainValidationException>(() => new SourceIdentity("p", Guid.Empty, "t", "o"));

    [Fact]
    public void Alarm_deduplication_key_is_stable_and_distinguishes_alarms()
    {
        var id = new SourceIdentity(IntegrationTypeKeys.Utelogy, UtelogyInstance, "t", "dev");
        Assert.Equal(Alarm.BuildDeduplicationKey(id, "alarm-1"), Alarm.BuildDeduplicationKey(id, "alarm-1"));
        Assert.NotEqual(Alarm.BuildDeduplicationKey(id, "alarm-1"), Alarm.BuildDeduplicationKey(id, "alarm-2"));
    }

    [Fact]
    public void Alarm_deduplication_key_cannot_be_forged_with_separator_characters()
    {
        var a = new SourceIdentity("p", UtelogyInstance, "t|x", "o");
        var b = new SourceIdentity("p", UtelogyInstance, "t", "x|o");
        Assert.NotEqual(Alarm.BuildDeduplicationKey(a, "1"), Alarm.BuildDeduplicationKey(b, "1"));
    }
}

public sealed class LiveStateEvaluatorTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan FiveMinutes = TimeSpan.FromMinutes(5);

    [Fact]
    public void Recent_sync_on_healthy_connector_is_current()
    {
        var result = LiveStateEvaluator.Evaluate(LiveState.Offline, Now.AddMinutes(-3), IntegrationHealthState.Healthy, FiveMinutes, Now);
        Assert.True(result.IsCurrent);
        Assert.Equal(LiveState.Offline, result.State);
    }

    [Fact]
    public void Disconnected_connector_never_shows_cached_state_as_current()
    {
        var result = LiveStateEvaluator.Evaluate(LiveState.Online, Now.AddSeconds(-10), IntegrationHealthState.Disconnected, FiveMinutes, Now);
        Assert.False(result.IsCurrent);
        Assert.Equal(LiveState.Unknown, result.State);
        Assert.Equal(Now.AddSeconds(-10), result.LastSuccessfulSyncUtc);
        Assert.Equal("Integration disconnected", result.Reason);
    }

    [Fact]
    public void Sync_older_than_two_intervals_is_stale()
    {
        var result = LiveStateEvaluator.Evaluate(LiveState.Online, Now.AddMinutes(-11), IntegrationHealthState.Healthy, FiveMinutes, Now);
        Assert.False(result.IsCurrent);
        Assert.Equal(LiveState.Unknown, result.State);
    }

    [Fact]
    public void Sync_exactly_at_window_edge_is_still_current()
    {
        var result = LiveStateEvaluator.Evaluate(LiveState.Warning, Now.AddMinutes(-10), IntegrationHealthState.Degraded, FiveMinutes, Now);
        Assert.True(result.IsCurrent);
    }

    [Theory]
    [InlineData(IntegrationHealthState.NotConfigured)]
    [InlineData(IntegrationHealthState.Disabled)]
    [InlineData(IntegrationHealthState.Unknown)]
    public void Unavailable_connectors_produce_unknown(IntegrationHealthState health)
    {
        Assert.False(LiveStateEvaluator.Evaluate(LiveState.Online, Now, health, FiveMinutes, Now).IsCurrent);
    }

    [Fact]
    public void Never_synchronised_record_is_unknown() =>
        Assert.False(LiveStateEvaluator.Evaluate(LiveState.Online, null, IntegrationHealthState.Healthy, FiveMinutes, Now).IsCurrent);
}

public sealed class PollingIntervalResolverTests
{
    [Fact]
    public void Default_is_five_minutes() =>
        Assert.Equal(TimeSpan.FromMinutes(5), PollingIntervalResolver.Resolve(PollingIntervalResolver.DefaultSeconds, null, null, null, null));

    [Fact]
    public void Device_overrides_customer_overrides_platform()
    {
        Assert.Equal(TimeSpan.FromSeconds(120), PollingIntervalResolver.Resolve(300, 600, 900, 120, null));
        Assert.Equal(TimeSpan.FromSeconds(900), PollingIntervalResolver.Resolve(300, 600, 900, null, null));
        Assert.Equal(TimeSpan.FromSeconds(600), PollingIntervalResolver.Resolve(300, 600, null, null, null));
    }

    [Fact]
    public void Connector_minimum_is_enforced() =>
        Assert.Equal(TimeSpan.FromSeconds(180), PollingIntervalResolver.Resolve(300, null, null, 60, 180));

    [Theory]
    [InlineData(59)]
    [InlineData(86_401)]
    public void Out_of_range_overrides_are_rejected(int seconds) =>
        Assert.Throws<DomainValidationException>(() => PollingIntervalResolver.Validate(seconds, "x"));

    [Fact]
    public void Override_below_documented_connector_minimum_is_rejected() =>
        Assert.Throws<DomainValidationException>(() => PollingIntervalResolver.Validate(120, "x", connectorMinimumSeconds: 300));
}

public sealed class SeverityMapperTests
{
    private readonly SeverityMapper _mapper = new(
    [
        new SeverityRule("Critical", NormalisedSeverity.Critical, "fixture-doc §1"),
        new SeverityRule("Minor", NormalisedSeverity.Warning, "fixture-doc §2"),
    ]);

    [Fact]
    public void Documented_severity_maps_and_keeps_source_value()
    {
        var result = _mapper.Map("critical");
        Assert.True(result.IsMapped);
        Assert.Equal(NormalisedSeverity.Critical, result.Severity);
        Assert.Equal("critical", result.SourceSeverity);
        Assert.Equal("fixture-doc §1", result.Evidence);
    }

    [Fact]
    public void Undocumented_severity_is_reported_unmapped_not_guessed()
    {
        var result = _mapper.Map("Sev-9");
        Assert.False(result.IsMapped);
        Assert.Null(result.Severity);
        Assert.Equal("Sev-9", result.SourceSeverity);
    }

    [Fact]
    public void Rules_without_evidence_are_rejected() =>
        Assert.Throws<DomainValidationException>(() => new SeverityMapper([new SeverityRule("x", NormalisedSeverity.Information, " ")]));

    [Fact]
    public void Duplicate_rules_are_rejected() =>
        Assert.Throws<DomainValidationException>(() => new SeverityMapper([new SeverityRule("x", NormalisedSeverity.Information, "a"), new SeverityRule("X", NormalisedSeverity.Warning, "b")]));
}
