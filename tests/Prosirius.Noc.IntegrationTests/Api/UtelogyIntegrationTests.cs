using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Monitoring;
using Prosirius.Noc.IntegrationTests.Infrastructure;
using Prosirius.Noc.Testing;

namespace Prosirius.Noc.IntegrationTests.Api;

/// <summary>
/// End-to-end Utelogy flow through the real API against the in-memory TEST fake: secure credential, connection
/// test, account discovery, verified customer mapping, reviewed device discovery, polling, alarms, scoping,
/// the permission-gated acknowledge action, disconnection and recovery.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class UtelogyIntegrationTests(NocApiFactory factory) : IAsyncLifetime
{
    private static readonly string Room = UtelogyFake.Id('r', 1);
    private static readonly string Codec = UtelogyFake.Id('a', 1);
    private static readonly string Switcher = UtelogyFake.Id('a', 2);
    private static readonly string Display = UtelogyFake.Id('a', 3);
    private static readonly string CodecAlert = UtelogyFake.Id('e', 1);
    private static readonly string SwitcherAlert = UtelogyFake.Id('e', 2);

    private World _world = null!;
    private List<string> _originalAdminPermissions = [];

    public async ValueTask InitializeAsync()
    {
        _world = await World.CreateAsync(factory);
        var matrix = await _world.Admin.GetJsonAsync<JsonElement>("/api/access/permission-matrix");
        _originalAdminPermissions = matrix.EnumerateArray().First(r => r.GetProperty("role").GetString() == "SystemAdministrator")
            .GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).ToList();

        var fake = factory.Utelogy;
        lock (fake.Alerts)
        {
            fake.Assets.Clear();
            fake.Rooms.Clear();
            fake.Alerts.Clear();
            fake.Fault = null;
            fake.RoomsUnrecognised = false;
            var now = DateTime.UtcNow;
            fake.Rooms.Add(UtelogyFake.Room(Room, "TEST Boardroom"));
            fake.Assets.Add(UtelogyFake.Asset(Codec, "TEST Codec", Room));
            fake.Assets.Add(UtelogyFake.Asset(Switcher, "TEST Switcher", Room));
            fake.Assets.Add(UtelogyFake.Asset(Display, "TEST Display", Room));
            fake.Assets.Add(UtelogyFake.Asset(UtelogyFake.Id('a', 9), "TEST other account", null, UtelogyFake.OtherAccountKey));
            fake.Alerts.Add(UtelogyFake.Alert(CodecAlert, "Error", Codec, Room, now.AddMinutes(-30)));
            fake.Alerts.Add(UtelogyFake.Alert(SwitcherAlert, "Warning", Switcher, Room, now.AddMinutes(-20)));
        }
    }

    public async ValueTask DisposeAsync()
    {
        await SetAdminPermissionsAsync(_originalAdminPermissions);
        _world.Admin.Dispose();
    }

    [Fact]
    public async Task Utelogy_end_to_end_with_review_scoping_remote_action_and_recovery()
    {
        await SetAdminPermissionsAsync([.. _originalAdminPermissions, "IntegrationsManage", "SecretsManage"]);
        using var admin = await factory.SignInAsync("admin");
        var fake = factory.Utelogy;
        var instanceId = Guid.Empty;
        var name = "Utelogy " + Guid.NewGuid().ToString("N")[..6];
        try
        {
            // Credential stored write-only; settings validated against documented fields only.
            var secret = await admin.PostJsonAsync<JsonElement>("/api/secrets", new { name = "utelogy-test-" + name[^6..], purpose = "Utelogy API key (TEST)", value = UtelogyFake.ApiKey });
            var secretId = secret.GetProperty("id").GetGuid();
            var badSettings = await admin.PostAsync("/api/integrations/instances", new { typeKey = "utelogy", name, isEnabled = false, credentialSecretId = secretId, settings = new { baseUrl = "http://portal.utelogy.com" } });
            Assert.Equal(HttpStatusCode.BadRequest, badSettings.StatusCode);

            var settings = new { baseUrl = "https://portal.utelogy.com", selectedFields = new[] { "asset.ModelName", "room.ClmService.ExecState" } };
            var instance = await admin.PostJsonAsync<JsonElement>("/api/integrations/instances", new { typeKey = "utelogy", name, isEnabled = false, credentialSecretId = secretId, settings });
            instanceId = instance.GetProperty("id").GetGuid();
            Assert.Equal("Disabled", instance.GetProperty("healthState").GetString());

            var test = await admin.PostJsonAsync<JsonElement>($"/api/integrations/instances/{instanceId}/test", new { });
            Assert.True(test.GetProperty("succeeded").GetBoolean(), test.GetProperty("summary").GetString());

            var tenants = await admin.GetJsonAsync<JsonElement>($"/api/integrations/instances/{instanceId}/tenants");
            Assert.Contains(tenants.EnumerateArray(), t => t.GetProperty("sourceTenantId").GetString() == UtelogyFake.AccountKey);

            // One key per customer: map the account to customer A; unverified mappings do nothing.
            var mapping = await admin.PostJsonAsync<JsonElement>($"/api/integrations/instances/{instanceId}/mappings", new { customerId = _world.A.Id, sourceTenantReference = UtelogyFake.AccountKey });
            var mappingId = mapping.GetProperty("id").GetGuid();
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"/api/integrations/mappings/{mappingId}/discoveries", new { })).StatusCode);
            await admin.PostJsonAsync<JsonElement>($"/api/integrations/mappings/{mappingId}/verify", new { });

            // Reviewed discovery: proposals only; the other account's asset is never proposed.
            var run = await admin.PostJsonAsync<JsonElement>($"/api/integrations/mappings/{mappingId}/discoveries", new { });
            Assert.Equal("PendingReview", run.GetProperty("status").GetString());
            Assert.Equal(5, run.GetProperty("additions").GetInt32()); // room, 2 assets and the display, plus the account record
            Assert.Contains(run.GetProperty("changes").EnumerateArray(), c => c.GetProperty("sourceObjectId").GetString() == "account:" + UtelogyFake.AccountKey);
            Assert.Contains("items-for-other-account", run.GetProperty("notes").GetString(), StringComparison.Ordinal);
            Assert.Equal(0, (await Records(admin, _world.A.Id)).GetProperty("totalCount").GetInt32());

            var approve = run.GetProperty("changes").EnumerateArray().Where(c => c.GetProperty("sourceObjectId").GetString() != "asset:" + Display).Select(c => c.GetProperty("id").GetGuid()).ToArray();
            var applied = await admin.PostJsonAsync<JsonElement>($"/api/integrations/discoveries/{run.GetProperty("id").GetGuid()}/apply", new { approvedChangeIds = approve });
            Assert.Equal("Applied", applied.GetProperty("status").GetString());
            var records = await Records(admin, _world.A.Id);
            Assert.Equal(4, records.GetProperty("totalCount").GetInt32());
            var codec = records.GetProperty("items").EnumerateArray().Single(r => r.GetProperty("sourceObjectId").GetString() == "asset:" + Codec);
            var attributes = codec.GetProperty("attributes");
            Assert.Equal("TEST-Model-1", attributes.GetProperty("asset.ModelName").GetString());
            Assert.False(attributes.TryGetProperty("asset.Notes", out _)); // only selected fields are stored
            Assert.Equal("Unknown", codec.GetProperty("effectiveState").GetString()); // not yet polled

            // Enable and poll.
            await admin.PutJsonAsync<JsonElement>($"/api/integrations/instances/{instanceId}", new { typeKey = "utelogy", name, isEnabled = true, credentialSecretId = secretId, settings });
            var first = await PollAsync(instanceId);
            Assert.True(first.Succeeded, first.Error);
            Assert.Equal(1, first.PendingDiscovery); // the rejected display waits for review
            Assert.Equal(2, first.AlarmsOpened);

            var summary = await admin.GetJsonAsync<JsonElement>($"/api/dashboard/summary");
            var status = summary.GetProperty("deviceStatus");
            Assert.Equal("Available", status.GetProperty("availability").GetProperty("state").GetString());
            Assert.Equal(1, status.GetProperty("critical").GetInt32());
            Assert.Equal(1, status.GetProperty("warning").GetInt32());
            Assert.Equal(1, summary.GetProperty("alarms").GetProperty("critical").GetInt32());

            // Idempotent: a second poll creates no duplicate alarms.
            var second = await PollAsync(instanceId);
            Assert.Equal(0, second.AlarmsOpened);
            var alarms = await admin.GetJsonAsync<JsonElement>($"/api/monitoring/alarms?customerId={_world.A.Id}");
            Assert.Equal(2, alarms.GetProperty("totalCount").GetInt32());
            var codecAlarm = alarms.GetProperty("items").EnumerateArray().Single(a => a.GetProperty("sourceAlarmId").GetString() == CodecAlert);
            Assert.Equal("Critical", codecAlarm.GetProperty("severity").GetString());
            Assert.Equal("Error", codecAlarm.GetProperty("sourceSeverity").GetString());
            Assert.False(codecAlarm.GetProperty("canAcknowledge").GetBoolean()); // no RemoteActionsExecute yet

            // Server-side customer scoping on lists and direct lookups.
            using (var engineer2 = await factory.SignInAsync("engineer2"))
            {
                Assert.Equal(0, (await engineer2.GetJsonAsync<JsonElement>("/api/monitoring/records")).GetProperty("totalCount").GetInt32());
                Assert.Equal(0, (await engineer2.GetJsonAsync<JsonElement>("/api/monitoring/alarms")).GetProperty("totalCount").GetInt32());
                Assert.Equal(HttpStatusCode.NotFound, (await engineer2.GetAsync($"/api/monitoring/records/{codec.GetProperty("id").GetGuid()}")).StatusCode);
            }

            using (var engineer = await factory.SignInAsync("engineer"))
            {
                Assert.Equal(4, (await engineer.GetJsonAsync<JsonElement>("/api/monitoring/records")).GetProperty("totalCount").GetInt32());
                Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsync($"/api/monitoring/alarms/{codecAlarm.GetProperty("id").GetGuid()}/acknowledge", new { })).StatusCode);
            }

            // Remote action needs the privileged permission, is audited, and reaches the source.
            Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync($"/api/monitoring/alarms/{codecAlarm.GetProperty("id").GetGuid()}/acknowledge", new { })).StatusCode);
            await SetAdminPermissionsAsync([.. _originalAdminPermissions, "IntegrationsManage", "SecretsManage", "RemoteActionsExecute"]);
            using var operatorClient = await factory.SignInAsync("admin");
            var ack = await operatorClient.PostJsonAsync<JsonElement>($"/api/monitoring/alarms/{codecAlarm.GetProperty("id").GetGuid()}/acknowledge", new { });
            Assert.True(ack.GetProperty("succeeded").GetBoolean(), ack.GetProperty("summary").GetString());
            Assert.Contains(fake.Requests, r => r.Uri.AbsolutePath == $"/api/alert/{CodecAlert}/acknowledge");
            var audit = await operatorClient.GetJsonAsync<JsonElement>("/api/audit?category=remote-action");
            Assert.Contains(audit.GetProperty("items").EnumerateArray(), e => e.GetProperty("action").GetString() == "acknowledge-alert" && e.GetProperty("outcome").GetString() == "Success");

            // The acknowledged alert leaves Utelogy's active list but stays open; resolved from alert history.
            await PollAsync(instanceId);
            var afterAck = (await operatorClient.GetJsonAsync<JsonElement>($"/api/monitoring/alarms?customerId={_world.A.Id}")).GetProperty("items").EnumerateArray().Single(a => a.GetProperty("sourceAlarmId").GetString() == CodecAlert);
            Assert.Equal("Active", afterAck.GetProperty("state").GetString());
            Assert.True(afterAck.GetProperty("acknowledgedAtSource").GetBoolean());

            // Cleared at source → cleared here with a reason.
            lock (fake.Alerts)
            {
                fake.Alerts.Single(a => (string?)a["_id"] == SwitcherAlert)["State"] = "History";
            }

            var cleared = await PollAsync(instanceId);
            Assert.Equal(1, cleared.AlarmsCleared);

            // An alert on a server target (for example a failed tether connection) is shown on the account record, not skipped.
            var serverAlert = UtelogyFake.Id('e', 9);
            lock (fake.Alerts)
            {
                fake.Alerts.Add(UtelogyFake.Alert(serverAlert, "Error", null, null, DateTime.UtcNow.AddMinutes(-2)));
            }

            var withServerAlert = await PollAsync(instanceId);
            Assert.Equal(1, withServerAlert.AlarmsOpened);
            Assert.False(withServerAlert.Warnings.ContainsKey("alerts-without-known-asset-or-room"));
            var tether = (await operatorClient.GetJsonAsync<JsonElement>($"/api/monitoring/alarms?customerId={_world.A.Id}")).GetProperty("items").EnumerateArray().Single(a => a.GetProperty("sourceAlarmId").GetString() == serverAlert);
            Assert.Equal("Critical", tether.GetProperty("severity").GetString());
            Assert.Contains("alerts not tied to an asset or room", tether.GetProperty("recordName").GetString(), StringComparison.Ordinal);
            Assert.Contains("Utelogy target: Server", tether.GetProperty("summary").GetString(), StringComparison.Ordinal);

            // Source failure: instance Disconnected, records Unknown and not current, totals exclude them.
            fake.Fault = _ => UtelogyFake.Json(HttpStatusCode.ServiceUnavailable, "{}");
            var failed = await PollAsync(instanceId);
            Assert.False(failed.Succeeded);
            var disconnected = await Records(operatorClient, _world.A.Id);
            Assert.All(disconnected.GetProperty("items").EnumerateArray(), r =>
            {
                Assert.Equal("Unknown", r.GetProperty("effectiveState").GetString());
                Assert.False(r.GetProperty("isCurrent").GetBoolean());
            });
            var instances = await operatorClient.GetJsonAsync<JsonElement>("/api/integrations/instances");
            var current = instances.EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == instanceId);
            Assert.Equal("Disconnected", current.GetProperty("healthState").GetString());
            Assert.Contains("HTTP 503", current.GetProperty("lastErrorSummary").GetString(), StringComparison.Ordinal);
            var disconnectedSummary = await operatorClient.GetJsonAsync<JsonElement>("/api/dashboard/summary");
            Assert.Equal("Unavailable", disconnectedSummary.GetProperty("deviceStatus").GetProperty("availability").GetProperty("state").GetString());
            Assert.Equal(JsonValueKind.Null, disconnectedSummary.GetProperty("alarms").GetProperty("critical").ValueKind);
            var platform = disconnectedSummary.GetProperty("platforms").EnumerateArray().Single(p => p.GetProperty("typeKey").GetString() == "utelogy");
            Assert.Equal("Disconnected", platform.GetProperty("health").GetString()); // drives the dashboard banner

            // Recovery.
            fake.Fault = null;
            Assert.True((await PollAsync(instanceId)).Succeeded);
            var recovered = await Records(operatorClient, _world.A.Id);
            Assert.All(recovered.GetProperty("items").EnumerateArray(), r => Assert.True(r.GetProperty("isCurrent").GetBoolean()));

            // Fallback history recorded state changes; source alarm history read live from Utelogy.
            var detail = await operatorClient.GetJsonAsync<JsonElement>($"/api/monitoring/records/{codec.GetProperty("id").GetGuid()}");
            Assert.NotEmpty(detail.GetProperty("fallbackHistory").EnumerateArray());
            var history = await operatorClient.GetJsonAsync<JsonElement>($"/api/monitoring/records/{codec.GetProperty("id").GetGuid()}/source-alarm-history");
            Assert.Equal("Available", history.GetProperty("availability").GetString());
            Assert.Contains(history.GetProperty("items").EnumerateArray(), h => h.GetProperty("sourceAlarmId").GetString() == CodecAlert);

            // Removal at source is proposed, not applied silently.
            lock (fake.Alerts)
            {
                fake.Assets.RemoveAll(a => (string?)a["_id"] == Switcher);
            }

            var removalRun = await operatorClient.PostJsonAsync<JsonElement>($"/api/integrations/mappings/{mappingId}/discoveries", new { });
            var removal = removalRun.GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("kind").GetString() == "Remove");
            Assert.Equal("asset:" + Switcher, removal.GetProperty("sourceObjectId").GetString());
            Assert.Equal(4, (await Records(operatorClient, _world.A.Id)).GetProperty("totalCount").GetInt32());
            await operatorClient.PostJsonAsync<JsonElement>($"/api/integrations/discoveries/{removalRun.GetProperty("id").GetGuid()}/apply", new { approvedChangeIds = new[] { removal.GetProperty("id").GetGuid() } });
            Assert.Equal(3, (await Records(operatorClient, _world.A.Id)).GetProperty("totalCount").GetInt32());

            // The API key never appears in any response or audit record.
            var auditAll = await (await operatorClient.GetAsync("/api/audit?pageSize=200")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            var instancesRaw = await (await operatorClient.GetAsync("/api/integrations/instances")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.DoesNotContain("test-key-not-real", auditAll, StringComparison.Ordinal);
            Assert.DoesNotContain("test-key-not-real", instancesRaw, StringComparison.Ordinal);
        }
        finally
        {
            fake.Fault = null;
            if (instanceId != Guid.Empty)
            {
                // Leave the shared test database with no enabled connector for other tests.
                var raw = await admin.GetJsonAsync<JsonElement>("/api/integrations/instances");
                var row = raw.EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == instanceId);
                await admin.PutAsync($"/api/integrations/instances/{instanceId}", new { typeKey = "utelogy", name, isEnabled = false, credentialSecretId = row.GetProperty("credentialSecretId").GetGuid() });
            }
        }
    }

    [Fact]
    public async Task Polling_ignores_unverified_mappings_and_reports_health()
    {
        await SetAdminPermissionsAsync([.. _originalAdminPermissions, "IntegrationsManage", "SecretsManage"]);
        using var admin = await factory.SignInAsync("admin");
        var name = "Utelogy " + Guid.NewGuid().ToString("N")[..6];
        var secret = await admin.PostJsonAsync<JsonElement>("/api/secrets", new { name = "utelogy-test-" + name[^6..], purpose = "TEST", value = UtelogyFake.ApiKey });
        var secretId = secret.GetProperty("id").GetGuid();
        var instance = await admin.PostJsonAsync<JsonElement>("/api/integrations/instances", new { typeKey = "utelogy", name, isEnabled = false, credentialSecretId = secretId });
        var id = instance.GetProperty("id").GetGuid();
        await admin.PostJsonAsync<JsonElement>($"/api/integrations/instances/{id}/mappings", new { customerId = _world.B.Id, sourceTenantReference = UtelogyFake.AccountKey });
        await admin.PutJsonAsync<JsonElement>($"/api/integrations/instances/{id}", new { typeKey = "utelogy", name, isEnabled = true, credentialSecretId = secretId });
        try
        {
            var requestsBefore = factory.Utelogy.Requests.Count;
            var result = await PollAsync(id);
            Assert.True(result.Succeeded);
            Assert.Equal(requestsBefore, factory.Utelogy.Requests.Count); // nothing called for an unverified mapping
            var jobs = await admin.GetJsonAsync<JsonElement>($"/api/integrations/instances/{id}/jobs");
            Assert.Equal("Succeeded", jobs.EnumerateArray().First().GetProperty("outcome").GetString());
            var row = (await admin.GetJsonAsync<JsonElement>("/api/integrations/instances")).EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == id);
            Assert.Equal("Unknown", row.GetProperty("healthState").GetString());
            Assert.Contains("No verified customer mapping", row.GetProperty("lastErrorSummary").GetString(), StringComparison.Ordinal);

            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync($"/api/integrations/instances/{id}", new { typeKey = "utelogy", name, isEnabled = true, credentialSecretId = secretId, pollingIntervalSeconds = 120 })).StatusCode);
        }
        finally
        {
            await admin.PutAsync($"/api/integrations/instances/{id}", new { typeKey = "utelogy", name, isEnabled = false, credentialSecretId = secretId });
        }
    }

    private static Task<JsonElement> Records(ApiClient client, Guid customerId) => client.GetJsonAsync<JsonElement>($"/api/monitoring/records?customerId={customerId}");

    private async Task<PollSummary> PollAsync(Guid instanceId)
    {
        using var scope = factory.Services.CreateScope();
        using var system = scope.ServiceProvider.GetRequiredService<ICustomerScopeAccessor>().BeginSystemScope("integration test poll");
        return await scope.ServiceProvider.GetRequiredService<PollingService>().PollInstanceAsync(instanceId, TestContext.Current.CancellationToken);
    }

    private async Task SetAdminPermissionsAsync(IEnumerable<string> permissions) =>
        await _world.Admin.PutJsonAsync<JsonElement>("/api/access/permission-matrix/SystemAdministrator", new { permissions = permissions.Distinct().ToArray() });
}
