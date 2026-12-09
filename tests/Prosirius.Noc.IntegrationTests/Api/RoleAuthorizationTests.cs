using System.Net;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Prosirius.Noc.IntegrationTests.Infrastructure;

namespace Prosirius.Noc.IntegrationTests.Api;

/// <summary>Fixed-role restrictions, privileged-permission defaults, self-escalation protection and denial auditing.</summary>
[Collection(ApiCollection.Name)]
public sealed class RoleAuthorizationTests(NocApiFactory factory) : IAsyncLifetime
{
    private World _world = null!;

    public async ValueTask InitializeAsync() => _world = await World.CreateAsync(factory);

    public ValueTask DisposeAsync()
    {
        _world.Admin.Dispose();
        return ValueTask.CompletedTask;
    }

    public static TheoryData<string, string, string> Denied => new()
    {
        { "readonly", "POST", "/api/customers" },
        { "engineer", "POST", "/api/customers" },
        { "senior", "POST", "/api/customers" },
        { "manager", "POST", "/api/customers" },
        { "customer", "POST", "/api/customers" },
        { "readonly", "GET", "/api/access/users" },
        { "manager", "GET", "/api/access/users" },
        { "customer", "GET", "/api/audit" },
        { "engineer", "GET", "/api/audit" },
        { "engineer", "GET", "/api/customers/{A}/export" },
        { "readonly", "GET", "/api/customers/{A}/export" },
        { "customer", "GET", "/api/customers/{A}/export" },
        { "customer", "GET", "/api/integrations/types" },
        { "readonly", "PUT", "/api/branding" },
        { "manager", "PUT", "/api/settings" },
        { "engineer", "PUT", "/api/dashboard/playlist" },
        { "admin", "POST", "/api/integrations/instances" },
        { "admin", "GET", "/api/secrets" },
        { "manager", "PUT", "/api/access/permission-matrix/NocEngineer" },
        { "readonly", "GET", "/api/system/status" },
    };

    [Theory]
    [MemberData(nameof(Denied))]
    public async Task Role_without_permission_is_forbidden(string persona, string method, string url)
    {
        using var client = await factory.SignInAsync(persona);
        var target = url.Replace("{A}", _world.A.Id.ToString(), StringComparison.Ordinal);
        var response = method switch
        {
            "GET" => await client.GetAsync(target),
            "PUT" => await client.PutAsync(target, new { }),
            _ => await client.PostAsync(target, new { }),
        };
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Denials_are_audited()
    {
        using var readOnly = await factory.SignInAsync("readonly");
        await readOnly.PostAsync("/api/customers", new { name = "x", code = "x", isActive = true });
        var audit = await _world.Admin.GetJsonAsync<JsonElement>("/api/audit?category=authorization&pageSize=50");
        Assert.Contains(audit.GetProperty("items").EnumerateArray(), e =>
            e.GetProperty("outcome").GetString() == "Denied" && e.GetProperty("actor").GetString() == "TEST readonly" && e.GetProperty("targetId").GetString() == "POST /api/customers");
    }

    [Fact]
    public async Task Read_only_user_can_view_but_not_change()
    {
        using var readOnly = await factory.SignInAsync("readonly");
        Assert.Equal(HttpStatusCode.OK, (await readOnly.GetAsync($"/api/customers/{_world.A.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await readOnly.PutAsync($"/api/customers/{_world.A.Id}", new { name = "x", code = _world.A.Code, isActive = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await readOnly.DeleteAsync($"/api/devices/{_world.DeviceA.Id}")).StatusCode);
    }

    [Fact]
    public async Task Users_cannot_change_their_own_roles_or_scope()
    {
        var selfId = _world.UserIds["admin"];
        Assert.Equal(HttpStatusCode.BadRequest, (await _world.Admin.PutAsync($"/api/access/users/{selfId}/roles", new { roles = new[] { "SystemAdministrator" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _world.Admin.PutAsync($"/api/access/users/{selfId}/account", new { allCustomersAccess = true, isDisabled = false })).StatusCode);
    }

    [Fact]
    public async Task Only_fixed_roles_can_be_assigned()
    {
        var response = await _world.Admin.PutAsync($"/api/access/users/{_world.UserIds["engineer"]}/roles", new { roles = new[] { "SuperUser" } });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Application_role_assignment_combines_with_group_roles()
    {
        // engineer has NocEngineer through its Entra group; adding NocManager at application level grants export.
        var id = _world.UserIds["engineer"];
        await _world.Admin.PutJsonAsync<JsonElement>($"/api/access/users/{id}/roles", new { roles = new[] { "NocManager" } });
        try
        {
            using var engineer = await factory.SignInAsync("engineer");
            var me = await engineer.GetJsonAsync<JsonElement>("/api/auth/me");
            var roles = me.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).ToList();
            Assert.Contains("NocEngineer", roles);
            Assert.Contains("NocManager", roles);
            Assert.Equal(HttpStatusCode.OK, (await engineer.GetAsync($"/api/customers/{_world.A.Id}/export")).StatusCode);
        }
        finally
        {
            await _world.Admin.PutJsonAsync<JsonElement>($"/api/access/users/{id}/roles", new { roles = Array.Empty<string>() });
        }
    }

    [Fact]
    public async Task Disabled_user_loses_all_access()
    {
        var id = _world.UserIds["senior"];
        await _world.Admin.PutJsonAsync<JsonElement>($"/api/access/users/{id}/account", new { allCustomersAccess = false, isDisabled = true });
        try
        {
            using var senior = await factory.SignInAsync("senior");
            Assert.Equal(HttpStatusCode.Forbidden, (await senior.GetAsync("/api/customers")).StatusCode);
        }
        finally
        {
            await _world.Admin.PutJsonAsync<JsonElement>($"/api/access/users/{id}/account", new { allCustomersAccess = false, isDisabled = false });
        }
    }

    [Fact]
    public async Task Customer_user_role_can_never_be_granted_internal_permissions()
    {
        var response = await _world.Admin.PutAsync("/api/access/permission-matrix/CustomerUser", new { permissions = new[] { "DashboardView", "UsersManage" } });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task System_administrator_cannot_lock_out_the_permission_matrix()
    {
        var response = await _world.Admin.PutAsync("/api/access/permission-matrix/SystemAdministrator", new { permissions = new[] { "DashboardView" } });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Integrations_need_an_explicit_privileged_grant_and_unimplemented_types_can_never_be_enabled()
    {
        var matrix = await _world.Admin.GetJsonAsync<JsonElement>("/api/access/permission-matrix");
        var adminPerms = matrix.EnumerateArray().First(r => r.GetProperty("role").GetString() == "SystemAdministrator")
            .GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).ToList();
        Assert.DoesNotContain("IntegrationsManage", adminPerms);

        await _world.Admin.PutJsonAsync<JsonElement>("/api/access/permission-matrix/SystemAdministrator", new { permissions = adminPerms.Append("IntegrationsManage").ToArray() });
        try
        {
            using var admin = await factory.SignInAsync("admin");
            var name = "XiO " + Guid.NewGuid().ToString("N")[..6];
            var instance = await admin.PostJsonAsync<JsonElement>("/api/integrations/instances", new { typeKey = "crestron-xio-cloud", name, isEnabled = false });
            Assert.Equal("NotConfigured", instance.GetProperty("healthState").GetString());
            Assert.False(instance.GetProperty("isEnabled").GetBoolean());

            var enable = await admin.PutAsync($"/api/integrations/instances/{instance.GetProperty("id").GetString()}", new { typeKey = "crestron-xio-cloud", name, isEnabled = true });
            Assert.Equal(HttpStatusCode.BadRequest, enable.StatusCode);

            // Utelogy is implemented, but cannot be enabled without an API key secret.
            var utelogyName = "Utelogy " + Guid.NewGuid().ToString("N")[..6];
            var utelogy = await admin.PostJsonAsync<JsonElement>("/api/integrations/instances", new { typeKey = "utelogy", name = utelogyName, isEnabled = false });
            Assert.Equal("Disabled", utelogy.GetProperty("healthState").GetString());
            var enableUtelogy = await admin.PutAsync($"/api/integrations/instances/{utelogy.GetProperty("id").GetString()}", new { typeKey = "utelogy", name = utelogyName, isEnabled = true });
            Assert.Equal(HttpStatusCode.BadRequest, enableUtelogy.StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/integrations/instances/{utelogy.GetProperty("id").GetString()}")).StatusCode);

            var invented = await admin.PostAsync("/api/integrations/instances", new { typeKey = "my-custom-api", name = "x", isEnabled = false });
            Assert.Equal(HttpStatusCode.BadRequest, invented.StatusCode);

            var summary = await admin.GetJsonAsync<JsonElement>("/api/dashboard/summary");
            Assert.Equal("NotConfigured", summary.GetProperty("deviceStatus").GetProperty("availability").GetProperty("state").GetString());
            Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/integrations/instances/{instance.GetProperty("id").GetString()}")).StatusCode);
        }
        finally
        {
            await _world.Admin.PutJsonAsync<JsonElement>("/api/access/permission-matrix/SystemAdministrator", new { permissions = adminPerms.ToArray() });
        }
    }

    [Fact]
    public async Task Secrets_are_write_only_encrypted_at_rest_and_never_logged_in_audit()
    {
        var matrix = await _world.Admin.GetJsonAsync<JsonElement>("/api/access/permission-matrix");
        var adminPerms = matrix.EnumerateArray().First(r => r.GetProperty("role").GetString() == "SystemAdministrator")
            .GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).ToList();
        await _world.Admin.PutJsonAsync<JsonElement>("/api/access/permission-matrix/SystemAdministrator", new { permissions = adminPerms.Append("SecretsManage").ToArray() });
        try
        {
            using var admin = await factory.SignInAsync("admin");
            const string plaintext = "TEST-ONLY-not-a-real-secret-7f3a";
            var name = "test-secret-" + Guid.NewGuid().ToString("N")[..6];
            var created = await admin.PostAsync("/api/secrets", new { name, purpose = "integration test", value = plaintext });
            var createdBody = await created.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
            Assert.DoesNotContain(plaintext, createdBody, StringComparison.Ordinal);

            var list = await (await admin.GetAsync("/api/secrets")).Content.ReadAsStringAsync();
            Assert.Contains(name, list, StringComparison.Ordinal);
            Assert.DoesNotContain(plaintext, list, StringComparison.Ordinal);

            var audit = await (await admin.GetAsync("/api/audit?category=secrets&pageSize=200")).Content.ReadAsStringAsync();
            Assert.DoesNotContain(plaintext, audit, StringComparison.Ordinal);

            await using var connection = new SqliteConnection($"Data Source={factory.DatabasePath};Mode=ReadOnly");
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT ProtectedValue FROM Secrets WHERE Name = $name";
            command.Parameters.AddWithValue("$name", name);
            var stored = (string)(await command.ExecuteScalarAsync())!;
            Assert.DoesNotContain(plaintext, stored, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(stored));
        }
        finally
        {
            await _world.Admin.PutJsonAsync<JsonElement>("/api/access/permission-matrix/SystemAdministrator", new { permissions = adminPerms.ToArray() });
        }
    }
}
