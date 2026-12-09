using Prosirius.Noc.Application.Monitoring;
using Prosirius.Noc.Domain.Monitoring;

namespace Prosirius.Noc.UnitTests.Domain;

public sealed class PollingScheduleTests
{
    [Fact]
    public void Instance_interval_defaults_to_the_application_default() =>
        Assert.Equal(TimeSpan.FromSeconds(300), PollingIntervalResolver.ResolveForInstance(300, null, [], [], 300));

    [Fact]
    public void Platform_override_applies_when_no_customer_or_device_override() =>
        Assert.Equal(TimeSpan.FromSeconds(900), PollingIntervalResolver.ResolveForInstance(300, 900, [null], [], 300));

    [Fact]
    public void Customer_and_device_overrides_make_the_shared_poll_more_frequent() =>
        Assert.Equal(TimeSpan.FromSeconds(600), PollingIntervalResolver.ResolveForInstance(300, 1800, [1200, null], [600, 3600], 300));

    [Fact]
    public void Overrides_never_go_below_the_connector_minimum() =>
        Assert.Equal(TimeSpan.FromSeconds(300), PollingIntervalResolver.ResolveForInstance(300, 60, [60], [60], 300));

    [Theory]
    [InlineData(1, 300)]
    [InlineData(2, 600)]
    [InlineData(3, 1200)]
    [InlineData(4, 1800)]
    [InlineData(20, 1800)]
    public void Failed_polls_back_off_up_to_thirty_minutes(int failures, int expectedSeconds) =>
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), PollingService.Backoff(TimeSpan.FromSeconds(300), failures));

    [Fact]
    public void Backoff_never_shortens_a_long_interval() =>
        Assert.Equal(TimeSpan.FromHours(2), PollingService.Backoff(TimeSpan.FromHours(2), 5));
}
