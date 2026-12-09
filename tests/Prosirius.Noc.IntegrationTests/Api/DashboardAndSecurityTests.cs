using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Prosirius.Noc.IntegrationTests.Infrastructure;

namespace Prosirius.Noc.IntegrationTests.Api;

[Collection(ApiCollection.Name)]
public sealed class DashboardTests(NocApiFactory factory)
{
    [Fact]
    public async Task Summary_is_truthful_when_no_connector_is_configured()
    {
        using var engineer = await factory.SignInAsync("engineer");
        var summary = await engineer.GetJsonAsync<JsonElement>("/api/dashboard/summary");

        var status = summary.GetProperty("deviceStatus");
        Assert.Equal("NotConfigured", status.GetProperty("availability").GetProperty("state").GetString());
        foreach (var field in new[] { "online", "offline", "warning", "unknown" })
        {
            Assert.Equal(JsonValueKind.Null, status.GetProperty(field).ValueKind);
        }

        Assert.Equal(JsonValueKind.Null, summary.GetProperty("alarms").GetProperty("critical").ValueKind);
        foreach (var section in new[] { "openTicketReferences", "customerAvailability", "recentEvents", "assignedIncidents" })
        {
            Assert.Equal("NotConfigured", summary.GetProperty(section).GetProperty("state").GetString());
        }

        var platforms = summary.GetProperty("platforms").EnumerateArray().ToList();
        Assert.Equal(5, platforms.Count);

        // Utelogy is implemented from verified documentation but not live-verified; with no enabled instance it is Disabled.
        var utelogy = platforms.Single(p => p.GetProperty("typeKey").GetString() == "utelogy");
        Assert.Equal("ImplementedNotLiveVerified", utelogy.GetProperty("implementationStatus").GetString());
        Assert.Equal("Disabled", utelogy.GetProperty("health").GetString());
        Assert.All(platforms.Where(p => p.GetProperty("typeKey").GetString() != "utelogy"), p =>
        {
            Assert.Equal("NotConfigured", p.GetProperty("health").GetString());
            Assert.Equal("AwaitingVerifiedDocumentation", p.GetProperty("implementationStatus").GetString());
        });
    }

    [Fact]
    public async Task Widget_layout_is_persisted_per_user_and_can_be_reset()
    {
        using var engineer = await factory.SignInAsync("engineer");
        var initial = await engineer.GetJsonAsync<JsonElement>("/api/dashboard/layouts/Standard");
        Assert.True(initial.GetProperty("isDefault").GetBoolean());

        var widgets = new[]
        {
            new { kind = "CriticalAlarms", size = "Large", visible = true },
            new { kind = "HierarchyTotals", size = "Small", visible = false },
        };
        await engineer.PutJsonAsync<JsonElement>("/api/dashboard/layouts/Standard", new { widgets });

        using var again = await factory.SignInAsync("engineer");
        var saved = await again.GetJsonAsync<JsonElement>("/api/dashboard/layouts/Standard");
        Assert.False(saved.GetProperty("isDefault").GetBoolean());
        var kinds = saved.GetProperty("widgets").EnumerateArray().Select(w => w.GetProperty("kind").GetString()).ToList();
        Assert.Equal(["CriticalAlarms", "HierarchyTotals"], kinds);

        // Another user's layout is unaffected.
        using var senior = await factory.SignInAsync("senior");
        Assert.True((await senior.GetJsonAsync<JsonElement>("/api/dashboard/layouts/Standard")).GetProperty("isDefault").GetBoolean());

        var reset = await again.Http.DeleteFromJsonAsync<JsonElement>("/api/dashboard/layouts/Standard");
        Assert.True(reset.GetProperty("isDefault").GetBoolean());
    }

    [Fact]
    public async Task Invalid_layouts_are_rejected()
    {
        using var engineer = await factory.SignInAsync("engineer");
        var duplicate = new[] { new { kind = "CriticalAlarms", size = "Large", visible = true }, new { kind = "CriticalAlarms", size = "Small", visible = true } };
        Assert.Equal(HttpStatusCode.BadRequest, (await engineer.PutAsync("/api/dashboard/layouts/Standard", new { widgets = duplicate })).StatusCode);
    }

    [Fact]
    public async Task Default_playlist_rotates_through_all_noc_views_and_is_admin_configurable()
    {
        using var admin = await factory.SignInAsync("admin");
        var playlist = await admin.GetJsonAsync<JsonElement>("/api/dashboard/playlist");
        Assert.Equal(5, playlist.GetProperty("views").GetArrayLength());

        var saved = await admin.PutJsonAsync<JsonElement>("/api/dashboard/playlist", new { name = "Wall", intervalSeconds = 45, views = new[] { "Overall", "CriticalAlarms" } });
        Assert.Equal(45, saved.GetProperty("intervalSeconds").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync("/api/dashboard/playlist", new { name = "Bad", intervalSeconds = 1, views = new[] { "Overall" } })).StatusCode);
        await admin.PutJsonAsync<JsonElement>("/api/dashboard/playlist", new { name = "Default NOC rotation", intervalSeconds = 30, views = new[] { "Overall", "CustomerMonitoring", "CriticalAlarms", "ActiveIncidents", "PlatformConnectivity" } });
    }

    [Fact]
    public async Task Branding_defaults_to_prosirius_and_updates_are_audited()
    {
        using var anonymous = factory.CreateAnonymousClient();
        var branding = await anonymous.GetFromJsonAsync<JsonElement>("/api/branding");
        Assert.Equal("Prosirius", branding.GetProperty("organisationName").GetString());

        using var admin = await factory.SignInAsync("admin");
        await admin.PutJsonAsync<JsonElement>("/api/branding", new { productName = "Prosirius NOC", organisationName = "Prosirius", primaryColour = "#0B4F8A", accentColour = "#F28C28" });
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync("/api/branding", new { productName = "<b>x</b>", organisationName = "Prosirius", primaryColour = "#0B4F8A", accentColour = "#F28C28" })).StatusCode);
        var audit = await admin.GetJsonAsync<JsonElement>("/api/audit?category=settings&pageSize=20");
        Assert.Contains(audit.GetProperty("items").EnumerateArray(), e => e.GetProperty("action").GetString() == "branding.update");
    }

    [Fact]
    public async Task Default_polling_interval_is_five_minutes_and_validated()
    {
        using var admin = await factory.SignInAsync("admin");
        var settings = await admin.GetJsonAsync<JsonElement>("/api/settings");
        Assert.Equal(300, settings.GetProperty("defaultPollingIntervalSeconds").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync("/api/settings", new { defaultPollingIntervalSeconds = 5 })).StatusCode);
    }
}

[Collection(ApiCollection.Name)]
public sealed class HttpSecurityTests(NocApiFactory factory)
{
    [Fact]
    public async Task Anonymous_requests_are_unauthorised_not_redirected()
    {
        using var client = factory.CreateAnonymousClient();
        foreach (var url in new[] { "/api/customers", "/api/dashboard/summary", "/api/audit", "/api/auth/me" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(url)).StatusCode);
        }
    }

    [Fact]
    public async Task Unsafe_requests_without_antiforgery_token_are_rejected()
    {
        using var admin = await factory.SignInAsync("admin");
        admin.Http.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        var response = await admin.PostAsync("/api/customers", new { name = "CSRF", code = "CSRF1", isActive = true });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("anti-forgery", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Dev_login_requires_antiforgery_and_known_identity()
    {
        using var client = factory.CreateAnonymousClient();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/dev-login", new { key = "admin" })).StatusCode);

        var token = (await client.GetFromJsonAsync<JsonElement>("/api/auth/antiforgery")).GetProperty("token").GetString();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/dev-login") { Content = JsonContent.Create(new { key = "intruder" }) };
        request.Headers.Add("X-XSRF-TOKEN", token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(request)).StatusCode);

        using var admin = await factory.SignInAsync("admin");
        var audit = await admin.GetJsonAsync<JsonElement>("/api/audit?category=authentication&pageSize=100");
        var outcomes = audit.GetProperty("items").EnumerateArray().Select(e => (e.GetProperty("action").GetString(), e.GetProperty("outcome").GetString())).ToList();
        Assert.Contains(("sign-in", "Failure"), outcomes);
        Assert.Contains(("sign-in", "Success"), outcomes);
    }

    [Fact]
    public async Task Responses_carry_security_headers_and_correlation_id()
    {
        using var client = factory.CreateAnonymousClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/status");
        request.Headers.Add("X-Correlation-ID", "test-correlation-0001");
        var response = await client.SendAsync(request);
        Assert.Equal("test-correlation-0001", response.Headers.GetValues("X-Correlation-ID").Single());
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Unsafe_correlation_ids_are_replaced()
    {
        using var client = factory.CreateAnonymousClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/status");
        request.Headers.Add("X-Correlation-ID", "<script>alert(1)</script>");
        var response = await client.SendAsync(request);
        Assert.DoesNotContain("<", response.Headers.GetValues("X-Correlation-ID").Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cross_origin_requests_receive_no_cors_grant()
    {
        using var client = factory.CreateAnonymousClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/customers");
        request.Headers.Add("Origin", "https://evil.example");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        var response = await client.SendAsync(request);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Unknown_api_routes_return_404_not_the_spa()
    {
        using var admin = await factory.SignInAsync("admin");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/does-not-exist")).StatusCode);
    }

    [Fact]
    public async Task Health_endpoints_are_available_without_details()
    {
        using var client = factory.CreateAnonymousClient();
        var live = await client.GetAsync("/health/live");
        var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("Healthy", await ready.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Auth_status_reports_development_test_mode_explicitly()
    {
        using var client = factory.CreateAnonymousClient();
        var status = await client.GetFromJsonAsync<JsonElement>("/api/auth/status");
        Assert.Equal("DevelopmentTest", status.GetProperty("mode").GetString());
        Assert.Contains("DEVELOPMENT", status.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task System_status_reports_backup_as_not_configured_rather_than_healthy()
    {
        using var admin = await factory.SignInAsync("admin");
        var status = await admin.GetJsonAsync<JsonElement>("/api/system/status");
        Assert.True(status.GetProperty("databaseReachable").GetBoolean());
        Assert.StartsWith("Not configured", status.GetProperty("backupStatus").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Oversized_request_bodies_are_rejected()
    {
        using var admin = await factory.SignInAsync("admin");
        var huge = new string('x', 2_000_000);
        var response = await admin.PostAsync("/api/customers", new { name = huge, code = "BIG", isActive = true });
        Assert.True(response.StatusCode is HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.BadRequest);
    }
}
