using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Connectors.Utelogy;
using Prosirius.Noc.Domain.Monitoring;
using Prosirius.Noc.Testing;

namespace Prosirius.Noc.UnitTests.Connectors;

/// <summary>Contract tests for the Utelogy connector against SW-shaped synthetic fixtures (no network).</summary>
public sealed class UtelogyConnectorTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 9, 8, 0, 0, DateTimeKind.Utc);
    private static readonly string RoomId = UtelogyFake.Id('r', 1);
    private static readonly string QuietRoomId = UtelogyFake.Id('r', 2);
    private static readonly string Asset1 = UtelogyFake.Id('a', 1);
    private static readonly string Asset2 = UtelogyFake.Id('a', 2);
    private static readonly string Asset3 = UtelogyFake.Id('a', 3);
    private static readonly string Asset4 = UtelogyFake.Id('a', 4);

    private readonly UtelogyFake _fake = new();
    private readonly UtelogyConnector _connector;

    public UtelogyConnectorTests()
    {
        _connector = Create(_fake);
        _fake.Rooms.Add(UtelogyFake.Room(RoomId, "TEST Boardroom"));
        _fake.Rooms.Add(UtelogyFake.Room(QuietRoomId, "TEST Quiet room", isReporting: false));
        _fake.Assets.Add(UtelogyFake.Asset(Asset1, "TEST Codec", RoomId));
        _fake.Assets.Add(UtelogyFake.Asset(Asset2, "TEST Switcher", RoomId));
        _fake.Assets.Add(UtelogyFake.Asset(Asset3, "TEST Display", RoomId));
        _fake.Assets.Add(UtelogyFake.Asset(Asset4, "TEST Quiet codec", QuietRoomId));
    }

    public void Dispose() => _connector.Dispose();

    internal static UtelogyConnector Create(HttpMessageHandler handler, UtelogyConnectorOptions? options = null) =>
        new(handler, false, options ?? new UtelogyConnectorOptions { RetryBaseDelay = TimeSpan.FromMilliseconds(1), MaxRetryAfter = TimeSpan.FromMilliseconds(5) }, new FixedClock(Now), NullLogger<UtelogyConnector>.Instance);

    internal static ConnectorContext Context(string? key = UtelogyFake.ApiKey, string settings = "{\"baseUrl\":\"https://portal.utelogy.com\"}") =>
        new(Guid.NewGuid(), settings, _ => Task.FromResult(key));

    [Fact]
    public void Manifest_declares_only_documented_capabilities_and_the_acknowledge_action()
    {
        var m = _connector.Manifest;
        Assert.Equal(CapabilitySupport.Supported, m.SupportFor(MonitoringCategory.ActiveFaults));
        Assert.Equal(CapabilitySupport.Supported, m.SupportFor(MonitoringCategory.DeviceHealth));
        Assert.Equal(CapabilitySupport.Unsupported, m.SupportFor(MonitoringCategory.DeviceAvailability));
        Assert.Equal(CapabilitySupport.Unverified, m.SupportFor(MonitoringCategory.PerformanceTrends));
        Assert.False(m.SupportsSourceLinks);
        Assert.Equal(300, m.MinimumPollingIntervalSeconds);
        Assert.Single(m.VerifiedActions);
        Assert.All(m.Capabilities.Where(c => c.Support != CapabilitySupport.Unverified), c => Assert.False(string.IsNullOrWhiteSpace(c.Evidence)));
        Assert.All(m.Fields, f => Assert.StartsWith("SW ", f.Evidence, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Critical", NormalisedSeverity.Critical)]
    [InlineData("Error", NormalisedSeverity.Critical)]
    [InlineData("Warning", NormalisedSeverity.Warning)]
    [InlineData("Ok", NormalisedSeverity.Information)]
    public void Severity_mapping_follows_the_documented_decision(string source, NormalisedSeverity expected)
    {
        var result = new SeverityMapper(UtelogyManifest.SeverityRules).Map(source);
        Assert.True(result.IsMapped);
        Assert.Equal(expected, result.Severity);
    }

    [Fact]
    public void Undocumented_severity_is_never_guessed() =>
        Assert.False(new SeverityMapper(UtelogyManifest.SeverityRules).Map("Major").IsMapped);

    [Fact]
    public async Task Requests_send_the_key_only_in_a_Basic_authorization_header()
    {
        await _connector.TestConnectionAsync(Context(), TestContext.Current.CancellationToken);
        var request = Assert.Single(_fake.Requests);
        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(UtelogyFake.ApiKey)), request.Authorization);
        Assert.DoesNotContain("api_key", request.Uri.Query, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("test-key", request.Uri.ToString(), StringComparison.Ordinal);
        Assert.Equal("https://portal.utelogy.com/api/asset/list", request.Uri.ToString());
    }

    [Fact]
    public async Task Connection_test_reports_success_and_failure_without_the_key()
    {
        var ok = await _connector.TestConnectionAsync(Context(), TestContext.Current.CancellationToken);
        Assert.True(ok.Succeeded);
        Assert.Contains("4 asset(s)", ok.Summary, StringComparison.Ordinal);

        var bad = await _connector.TestConnectionAsync(Context("TEST-0000-01:wrong-key"), TestContext.Current.CancellationToken);
        Assert.False(bad.Succeeded);
        Assert.Contains("HTTP 401", bad.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("wrong-key", bad.Summary, StringComparison.Ordinal);

        var missing = await _connector.TestConnectionAsync(Context(key: null), TestContext.Current.CancellationToken);
        Assert.False(missing.Succeeded);
        Assert.Contains("No Utelogy API key", missing.Summary, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Basic VEVTVC0wMDAwLTAxOnRlc3Qta2V5LW5vdC1yZWFs")]
    [InlineData("basic VEVTVC0wMDAwLTAxOnRlc3Qta2V5LW5vdC1yZWFs")]
    public async Task A_stored_Authorization_header_value_is_refused_without_calling_Utelogy(string stored)
    {
        var result = await _connector.TestConnectionAsync(Context(stored), TestContext.Current.CancellationToken);
        Assert.False(result.Succeeded);
        Assert.Contains("paste the raw API key", result.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("VEVTVC0", result.Summary, StringComparison.Ordinal);
        Assert.Empty(_fake.Requests);
    }

    [Fact]
    public async Task Tenant_discovery_returns_account_keys_found_in_documents()
    {
        _fake.Assets.Add(UtelogyFake.Asset(UtelogyFake.Id('a', 99), "TEST other", null, UtelogyFake.OtherAccountKey));
        var tenants = await _connector.DiscoverTenantsAsync(Context(), TestContext.Current.CancellationToken);
        Assert.Equal([UtelogyFake.AccountKey, UtelogyFake.OtherAccountKey], tenants.Select(t => t.SourceTenantId));
    }

    [Fact]
    public async Task Device_discovery_returns_assets_and_rooms_of_the_mapped_account_only()
    {
        _fake.Assets.Add(UtelogyFake.Asset(UtelogyFake.Id('a', 99), "TEST other", null, UtelogyFake.OtherAccountKey));
        var result = await _connector.DiscoverDevicesAsync(Context(), UtelogyFake.AccountKey, TestContext.Current.CancellationToken);

        Assert.Equal(7, result.Devices.Count);
        Assert.Equal(1, result.Warnings[UtelogyConnector.WarningForeignAccount]);
        var codec = result.Devices.Single(d => d.SourceObjectId == "asset:" + Asset1);
        Assert.Equal("TEST Codec", codec.DisplayName);
        Assert.Equal("asset", codec.ObjectKind);
        Assert.Equal("room:" + RoomId, codec.ParentSourceObjectId);
        Assert.Equal("TEST-Model-1", codec.Attributes["asset.ModelName"]);
        var room = result.Devices.Single(d => d.SourceObjectId == "room:" + RoomId);
        Assert.Equal("room", room.ObjectKind);
        Assert.Equal("true", room.Attributes["room.ClmService.IsReporting"]);
    }

    [Fact]
    public async Task Poll_derives_status_from_active_alerts_and_room_reporting()
    {
        _fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('e', 1), "Error", Asset1, RoomId, Now.AddMinutes(-30)));
        _fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('e', 2), "Warning", Asset2, RoomId, Now.AddMinutes(-20)));
        _fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('e', 3), "Ok", Asset3, RoomId, Now.AddMinutes(-10)));
        _fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('e', 4), "Critical", Asset4, QuietRoomId, Now.AddMinutes(-10)));

        var result = await _connector.PollAsync(Context(), UtelogyFake.AccountKey, new PollRequest([]), TestContext.Current.CancellationToken);
        LiveState State(string id) => result.Observations.Single(o => o.SourceObjectId == id).State;

        Assert.Equal(LiveState.Critical, State("asset:" + Asset1));
        Assert.Equal(LiveState.Warning, State("asset:" + Asset2));
        Assert.Equal(LiveState.Online, State("asset:" + Asset3));
        Assert.Equal(LiveState.Unknown, State("asset:" + Asset4)); // its room service is not reporting
        Assert.Equal(LiveState.Unknown, State("room:" + QuietRoomId));
        Assert.Equal(LiveState.Online, State("room:" + RoomId));
        var codec = result.Observations.Single(o => o.SourceObjectId == "asset:" + Asset1);
        Assert.Contains("derived from Utelogy alerts", codec.SourceStateText, StringComparison.Ordinal);
        var alarm = Assert.Single(codec.Alarms);
        Assert.Equal("Error", alarm.SourceSeverity); // original severity preserved
        Assert.True(alarm.IsActive);
        Assert.Equal(Now.AddMinutes(-30), alarm.RaisedUtc);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Poll_skips_and_counts_unrecognised_foreign_and_unmapped_severity_items()
    {
        _fake.Assets.Add(new System.Text.Json.Nodes.JsonObject { ["AccountKey"] = UtelogyFake.AccountKey, ["Reference"] = "no id" });
        _fake.Assets.Add(UtelogyFake.Asset(UtelogyFake.Id('a', 99), "TEST other", null, UtelogyFake.OtherAccountKey));
        _fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('e', 1), "Warning", null, null, Now.AddMinutes(-5)));
        _fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('e', 2), "Major", Asset1, RoomId, Now.AddMinutes(-5)));

        var result = await _connector.PollAsync(Context(), UtelogyFake.AccountKey, new PollRequest([]), TestContext.Current.CancellationToken);

        Assert.Equal(1, result.Warnings[UtelogyConnector.WarningUnrecognisedItem]);
        Assert.Equal(1, result.Warnings[UtelogyConnector.WarningForeignAccount]);
        Assert.False(result.Warnings.ContainsKey("alerts-without-known-asset-or-room"));
        Assert.Equal(1, result.Warnings[UtelogyConnector.WarningUnmappedSeverity]);
        Assert.Equal(7, result.Observations.Count);
        Assert.Equal(LiveState.Online, result.Observations.Single(o => o.SourceObjectId == "asset:" + Asset1).State);
    }

    [Fact]
    public async Task An_alert_on_a_server_target_is_shown_on_the_account_record_with_Utelogys_target()
    {
        // For example a tether connection between the on-premises server and the cloud failing.
        _fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('e', 1), "Error", null, null, Now.AddMinutes(-5)));

        var result = await _connector.PollAsync(Context(), UtelogyFake.AccountKey, new PollRequest([]), TestContext.Current.CancellationToken);

        Assert.Empty(result.Warnings);
        var account = result.Observations.Single(o => o.SourceObjectId == "account:" + UtelogyFake.AccountKey);
        Assert.Equal(LiveState.Critical, account.State);
        var alarm = Assert.Single(account.Alarms);
        Assert.Equal("Error", alarm.SourceSeverity);
        Assert.EndsWith("(Utelogy target: Server · TEST target)", alarm.Summary, StringComparison.Ordinal);
        Assert.All(result.Observations.Where(o => o != account), o => Assert.Empty(o.Alarms));
    }

    [Fact]
    public async Task An_alert_on_an_asset_missing_from_the_asset_list_is_shown_on_its_room()
    {
        _fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('e', 1), "Warning", UtelogyFake.Id('a', 77), RoomId, Now.AddMinutes(-5)));

        var result = await _connector.PollAsync(Context(), UtelogyFake.AccountKey, new PollRequest([]), TestContext.Current.CancellationToken);

        Assert.Empty(result.Warnings);
        var room = result.Observations.Single(o => o.SourceObjectId == "room:" + RoomId);
        Assert.Equal(LiveState.Warning, room.State);
        Assert.EndsWith("(Utelogy target not in the asset list: Asset · TEST target)", Assert.Single(room.Alarms).Summary, StringComparison.Ordinal);
        Assert.Empty(result.Observations.Single(o => o.SourceObjectId == "account:" + UtelogyFake.AccountKey).Alarms);
    }

    [Fact]
    public async Task An_alert_whose_asset_and_room_are_both_unknown_is_shown_on_the_account_record()
    {
        _fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('e', 1), "Critical", UtelogyFake.Id('a', 77), UtelogyFake.Id('b', 77), Now.AddMinutes(-5)));

        var result = await _connector.PollAsync(Context(), UtelogyFake.AccountKey, new PollRequest([]), TestContext.Current.CancellationToken);

        var account = result.Observations.Single(o => o.SourceObjectId == "account:" + UtelogyFake.AccountKey);
        Assert.Equal(LiveState.Critical, account.State);
        Assert.EndsWith("(Utelogy target: Asset · TEST target)", Assert.Single(account.Alarms).Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_alert_on_a_known_asset_keeps_its_text_and_the_account_record_stays_online()
    {
        _fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('e', 1), "Warning", Asset1, RoomId, Now.AddMinutes(-5)));

        var result = await _connector.PollAsync(Context(), UtelogyFake.AccountKey, new PollRequest([]), TestContext.Current.CancellationToken);

        Assert.Equal("TEST alert " + UtelogyFake.Id('e', 1)[^4..] + " — TEST message", Assert.Single(result.Observations.Single(o => o.SourceObjectId == "asset:" + Asset1).Alarms).Summary);
        var account = result.Observations.Single(o => o.SourceObjectId == "account:" + UtelogyFake.AccountKey);
        Assert.Equal(LiveState.Online, account.State);
        Assert.Empty(account.Alarms);
    }

    [Fact]
    public async Task Discovery_proposes_one_account_record_for_the_mapped_account()
    {
        var discovered = await _connector.DiscoverDevicesAsync(Context(), UtelogyFake.AccountKey, TestContext.Current.CancellationToken);

        var account = Assert.Single(discovered.Devices, d => d.ObjectKind == UtelogyManifest.AccountKind);
        Assert.Equal("account:" + UtelogyFake.AccountKey, account.SourceObjectId);
        Assert.Contains("alerts not tied to an asset or room", account.DisplayName, StringComparison.Ordinal);
        Assert.Empty(account.Attributes);
        Assert.Null(account.ParentSourceObjectId);
    }

    [Fact]
    public async Task Alerts_that_leave_the_active_list_are_resolved_from_alert_history()
    {
        var acked = UtelogyFake.Id('e', 1);
        var cleared = UtelogyFake.Id('e', 2);
        var vanished = UtelogyFake.Id('e', 3);
        _fake.Alerts.Add(UtelogyFake.Alert(acked, "Critical", Asset1, RoomId, Now.AddHours(-3), acknowledged: true));
        _fake.Alerts.Add(UtelogyFake.Alert(cleared, "Warning", Asset2, RoomId, Now.AddHours(-2), state: "History"));
        var tracked = new[] { new TrackedAlarm(acked, Now.AddHours(-3)), new TrackedAlarm(cleared, Now.AddHours(-2)), new TrackedAlarm(vanished, Now.AddHours(-1)) };

        var result = await _connector.PollAsync(Context(), UtelogyFake.AccountKey, new PollRequest(tracked), TestContext.Current.CancellationToken);

        var codec = result.Observations.Single(o => o.SourceObjectId == "asset:" + Asset1);
        var stillOpen = Assert.Single(codec.Alarms);
        Assert.True(stillOpen.IsActive);
        Assert.True(stillOpen.Acknowledged);
        Assert.Equal(LiveState.Critical, codec.State); // acknowledged but open alerts still count
        var switcher = result.Observations.Single(o => o.SourceObjectId == "asset:" + Asset2);
        Assert.False(Assert.Single(switcher.Alarms).IsActive);
        Assert.Equal([vanished], result.NoLongerReportedAlarmIds);

        var history = _fake.Requests.Single(r => r.Uri.AbsolutePath == "/api/alert/list");
        Assert.Contains("occurredFrom=2026-12-09T04%3A55%3A00.000Z", history.Uri.Query, StringComparison.Ordinal);
        Assert.Contains("occurredTo=2026-12-09T08%3A00%3A00.000Z", history.Uri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Duplicate_items_are_reported_once()
    {
        _fake.Assets.Add(UtelogyFake.Asset(Asset1, "TEST Codec", RoomId));
        _fake.Rooms.Add(UtelogyFake.Room(RoomId, "TEST Boardroom"));
        _fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('e', 1), "Warning", Asset1, RoomId, Now.AddMinutes(-5)));
        _fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('e', 1), "Warning", Asset1, RoomId, Now.AddMinutes(-5)));

        var discovered = await _connector.DiscoverDevicesAsync(Context(), UtelogyFake.AccountKey, TestContext.Current.CancellationToken);
        Assert.Equal(7, discovered.Devices.Count);
        Assert.Equal(discovered.Devices.Count, discovered.Devices.Select(d => d.SourceObjectId).Distinct().Count());

        var result = await _connector.PollAsync(Context(), UtelogyFake.AccountKey, new PollRequest([]), TestContext.Current.CancellationToken);
        Assert.Equal(7, result.Observations.Count);
        Assert.Single(result.Observations.Single(o => o.SourceObjectId == "asset:" + Asset1).Alarms);
        Assert.Equal(3, result.Warnings[UtelogyConnector.WarningDuplicateItem]);
    }

    [Fact]
    public async Task An_empty_account_is_a_successful_empty_poll()
    {
        _fake.Assets.Clear();
        _fake.Rooms.Clear();
        var result = await _connector.PollAsync(Context(), UtelogyFake.AccountKey, new PollRequest([]), TestContext.Current.CancellationToken);
        // Only the account record, which is Online while there are no alerts.
        var account = Assert.Single(result.Observations);
        Assert.Equal("account:" + UtelogyFake.AccountKey, account.SourceObjectId);
        Assert.Equal(LiveState.Online, account.State);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task A_single_object_list_response_is_accepted()
    {
        _fake.Assets.RemoveRange(1, 3);
        _fake.AssetsAsSingleObject = true;
        var result = await _connector.DiscoverDevicesAsync(Context(), UtelogyFake.AccountKey, TestContext.Current.CancellationToken);
        Assert.Single(result.Devices, d => d.ObjectKind == "asset");
    }

    [Fact]
    public async Task An_unrecognised_room_payload_is_a_warning_and_assets_are_still_observed()
    {
        _fake.RoomsUnrecognised = true;
        var result = await _connector.PollAsync(Context(), UtelogyFake.AccountKey, new PollRequest([]), TestContext.Current.CancellationToken);
        Assert.Equal(1, result.Warnings[UtelogyConnector.WarningRoomsUnavailable]);
        Assert.Equal(5, result.Observations.Count);
        Assert.All(result.Observations.Where(o => o.SourceObjectId.StartsWith("asset:", StringComparison.Ordinal)), o => Assert.Contains("room reporting status not available", o.SourceStateText, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Authentication_failures_are_not_retried()
    {
        var ex = await Assert.ThrowsAsync<UtelogyException>(() => _connector.PollAsync(Context("TEST-0000-01:wrong"), UtelogyFake.AccountKey, new PollRequest([]), TestContext.Current.CancellationToken));
        Assert.Equal(UtelogyFailureKind.Authentication, ex.Kind);
        Assert.False(ex.IsTransient);
        Assert.Single(_fake.Requests);
        Assert.DoesNotContain("wrong", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Packet_authentication_error_is_reported_as_authentication()
    {
        _fake.Fault = _ => UtelogyFake.Packet("AuthenticationError");
        var ex = await Assert.ThrowsAsync<UtelogyException>(() => _connector.DiscoverTenantsAsync(Context(), TestContext.Current.CancellationToken));
        Assert.Equal(UtelogyFailureKind.Authentication, ex.Kind);
    }

    [Fact]
    public async Task Rate_limits_are_retried_with_backoff_then_succeed()
    {
        _fake.QueueOneShot(_ =>
        {
            var r = UtelogyFake.Json(HttpStatusCode.TooManyRequests, "{}");
            r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
            return r;
        });
        _fake.QueueOneShot(_ => UtelogyFake.Packet("RateLimitExceeded"));
        var result = await _connector.TestConnectionAsync(Context(), TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded);
        Assert.Equal(3, _fake.Requests.Count);
    }

    [Fact]
    public async Task Persistent_rate_limiting_fails_after_bounded_attempts()
    {
        _fake.Fault = _ => UtelogyFake.Json(HttpStatusCode.TooManyRequests, "{}");
        var ex = await Assert.ThrowsAsync<UtelogyException>(() => _connector.DiscoverTenantsAsync(Context(), TestContext.Current.CancellationToken));
        Assert.Equal(UtelogyFailureKind.RateLimited, ex.Kind);
        Assert.Equal(3, _fake.Requests.Count);
    }

    [Fact]
    public async Task Server_errors_are_retried()
    {
        _fake.QueueOneShot(_ => UtelogyFake.Json(HttpStatusCode.ServiceUnavailable, "{}"));
        var result = await _connector.TestConnectionAsync(Context(), TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded);
        Assert.Equal(2, _fake.Requests.Count);
    }

    [Fact]
    public async Task Timeouts_are_bounded_and_reported()
    {
        _fake.Delay = TimeSpan.FromSeconds(5);
        using var connector = Create(_fake, new UtelogyConnectorOptions { RequestTimeout = TimeSpan.FromMilliseconds(50), MaxAttempts = 2, RetryBaseDelay = TimeSpan.FromMilliseconds(1) });
        var ex = await Assert.ThrowsAsync<UtelogyException>(() => connector.DiscoverTenantsAsync(Context(), TestContext.Current.CancellationToken));
        Assert.Equal(UtelogyFailureKind.Timeout, ex.Kind);
        Assert.Equal(2, _fake.Requests.Count);
    }

    [Fact]
    public async Task Cancellation_is_honoured()
    {
        _fake.Delay = TimeSpan.FromSeconds(5);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _connector.DiscoverTenantsAsync(Context(), cts.Token));
    }

    [Fact]
    public async Task Malformed_json_is_a_non_transient_failure()
    {
        _fake.Fault = _ => UtelogyFake.Json(HttpStatusCode.OK, "<html>not json</html>");
        var ex = await Assert.ThrowsAsync<UtelogyException>(() => _connector.DiscoverTenantsAsync(Context(), TestContext.Current.CancellationToken));
        Assert.Equal(UtelogyFailureKind.MalformedPayload, ex.Kind);
        Assert.Single(_fake.Requests);
    }

    [Fact]
    public async Task An_unrecognised_list_shape_is_malformed_not_guessed()
    {
        _fake.Fault = r => r.RequestUri!.AbsolutePath == "/api/asset/list" ? UtelogyFake.Json(HttpStatusCode.OK, "{\"Items\":[]}") : null;
        var ex = await Assert.ThrowsAsync<UtelogyException>(() => _connector.DiscoverTenantsAsync(Context(), TestContext.Current.CancellationToken));
        Assert.Equal(UtelogyFailureKind.MalformedPayload, ex.Kind);
    }

    [Fact]
    public async Task Oversized_responses_are_rejected()
    {
        using var connector = Create(_fake, new UtelogyConnectorOptions { MaxResponseBytes = 200, RetryBaseDelay = TimeSpan.FromMilliseconds(1) });
        var ex = await Assert.ThrowsAsync<UtelogyException>(() => connector.DiscoverTenantsAsync(Context(), TestContext.Current.CancellationToken));
        Assert.Equal(UtelogyFailureKind.MalformedPayload, ex.Kind);
    }

    [Fact]
    public async Task Acknowledge_calls_the_documented_endpoint_once()
    {
        var alertId = UtelogyFake.Id('e', 1);
        _fake.Alerts.Add(UtelogyFake.Alert(alertId, "Critical", Asset1, RoomId, Now));
        var ok = await _connector.ExecuteAsync(Context(), UtelogyManifest.AcknowledgeAlertAction, alertId, TestContext.Current.CancellationToken);
        Assert.True(ok.Succeeded);
        Assert.Equal($"/api/alert/{alertId}/acknowledge", Assert.Single(_fake.Requests).Uri.AbsolutePath);
    }

    [Fact]
    public async Task Acknowledge_is_never_retried_and_rejects_unsafe_ids()
    {
        _fake.Fault = _ => UtelogyFake.Json(HttpStatusCode.ServiceUnavailable, "{}");
        var failed = await _connector.ExecuteAsync(Context(), UtelogyManifest.AcknowledgeAlertAction, UtelogyFake.Id('e', 1), TestContext.Current.CancellationToken);
        Assert.False(failed.Succeeded);
        Assert.Single(_fake.Requests);

        var unsafeId = await _connector.ExecuteAsync(Context(), UtelogyManifest.AcknowledgeAlertAction, "../asset/list", TestContext.Current.CancellationToken);
        Assert.False(unsafeId.Succeeded);
        Assert.Single(_fake.Requests);

        await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => _connector.ExecuteAsync(Context(), "reboot", "x", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Alarm_history_returns_alerts_with_their_target()
    {
        _fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('e', 1), "Warning", Asset1, RoomId, Now.AddDays(-2), state: "History"));
        _fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('e', 2), "Critical", Asset2, RoomId, Now.AddDays(-20)));
        var history = await _connector.ReadAlarmHistoryAsync(Context(), UtelogyFake.AccountKey, Now.AddDays(-7), Now, TestContext.Current.CancellationToken);
        var item = Assert.Single(history);
        Assert.Equal("asset:" + Asset1, item.SourceObjectId);
        Assert.False(item.Alarm.IsActive);
        Assert.NotNull(item.Alarm.ClearedUtc);
    }

    [Fact]
    public void No_source_link_is_built_without_a_documented_format() =>
        Assert.Null(_connector.BuildSourceLink(Context(), new SourceIdentity("utelogy", Guid.NewGuid(), UtelogyFake.AccountKey, "asset:" + Asset1)));

    private sealed class FixedClock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now);
    }
}

public sealed class UtelogySettingsTests
{
    [Theory]
    [InlineData("https://portal.utelogy.com", true)]
    [InlineData("https://demo.utelogy.com/", true)]
    [InlineData("http://portal.utelogy.com", false)]
    [InlineData("https://portal.utelogy.com/swagger", false)]
    [InlineData("https://portal.utelogy.com/?a=b", false)]
    [InlineData("https://user:pass@portal.utelogy.com", false)]
    [InlineData("not a url", false)]
    [InlineData("http://localhost:5000", false)]
    public void Base_url_rules(string url, bool valid) =>
        Assert.Equal(valid, UtelogySettings.TryValidateBaseUrl(url, allowLoopbackHttp: false, out _, out _));

    [Fact]
    public void Loopback_http_needs_explicit_opt_in() =>
        Assert.True(UtelogySettings.TryValidateBaseUrl("http://127.0.0.1:5000", allowLoopbackHttp: true, out _, out _));

    [Fact]
    public void Defaults_to_the_documented_portal_and_no_fields()
    {
        var settings = UtelogySettings.Parse("{}", false, out var errors);
        Assert.Empty(errors);
        Assert.Equal(new Uri("https://portal.utelogy.com/"), settings.BaseUrl);
        Assert.Empty(settings.SelectedFields);
    }

    [Theory]
    [InlineData("{\"selectedFields\":[\"asset.Firmware\"]}", "selectedFields")]
    [InlineData("{\"apiKey\":\"x\"}", "apiKey")]
    [InlineData("{\"baseUrl\":5}", "baseUrl")]
    [InlineData("[]", "settings")]
    public void Rejects_undocumented_fields_and_unknown_settings(string json, string field)
    {
        UtelogySettings.Parse(json, false, out var errors);
        Assert.Contains(field, errors.Keys);
    }
}
