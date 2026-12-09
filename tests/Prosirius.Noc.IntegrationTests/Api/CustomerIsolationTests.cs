using System.Net;
using System.Text.Json;
using Prosirius.Noc.IntegrationTests.Infrastructure;

namespace Prosirius.Noc.IntegrationTests.Api;

/// <summary>Server-side customer isolation: list filtering, direct-object lookups, commands, search, exports and audit.</summary>
[Collection(ApiCollection.Name)]
public sealed class CustomerIsolationTests(NocApiFactory factory) : IAsyncLifetime
{
    private World _world = null!;

    public async ValueTask InitializeAsync() => _world = await World.CreateAsync(factory);

    public ValueTask DisposeAsync()
    {
        _world.Admin.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Engineer_only_lists_assigned_customers()
    {
        using var engineer = await factory.SignInAsync("engineer");
        var customers = await engineer.GetJsonAsync<Paged<CustomerDto>>("/api/customers?pageSize=200");
        Assert.Contains(customers.Items, c => c.Id == _world.A.Id);
        Assert.DoesNotContain(customers.Items, c => c.Id == _world.B.Id);
    }

    [Theory]
    [InlineData("customer")]
    [InlineData("site")]
    [InlineData("room")]
    [InlineData("device")]
    [InlineData("sites-of-customer")]
    [InlineData("rooms-of-site")]
    [InlineData("devices-of-room")]
    public async Task Direct_object_lookup_outside_scope_returns_not_found(string kind)
    {
        using var engineer = await factory.SignInAsync("engineer");
        var url = kind switch
        {
            "customer" => $"/api/customers/{_world.B.Id}",
            "site" => $"/api/sites/{_world.SiteB.Id}",
            "room" => $"/api/rooms/{_world.RoomB.Id}",
            "device" => $"/api/devices/{_world.DeviceB.Id}",
            "sites-of-customer" => $"/api/customers/{_world.B.Id}/sites",
            "rooms-of-site" => $"/api/sites/{_world.SiteB.Id}/rooms",
            _ => $"/api/rooms/{_world.RoomB.Id}/devices",
        };
        Assert.Equal(HttpStatusCode.NotFound, (await engineer.GetAsync(url)).StatusCode);

        // The same lookups succeed for the in-scope customer.
        var inScope = url.Replace(_world.B.Id.ToString(), _world.A.Id.ToString(), StringComparison.Ordinal)
            .Replace(_world.SiteB.Id.ToString(), _world.SiteA.Id.ToString(), StringComparison.Ordinal)
            .Replace(_world.RoomB.Id.ToString(), _world.RoomA.Id.ToString(), StringComparison.Ordinal)
            .Replace(_world.DeviceB.Id.ToString(), _world.DeviceA.Id.ToString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await engineer.GetAsync(inScope)).StatusCode);
    }

    [Fact]
    public async Task Manager_cannot_modify_another_customers_objects()
    {
        using var manager = await factory.SignInAsync("manager");
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PostAsync($"/api/customers/{_world.B.Id}/sites", new { name = "Injected" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PostAsync($"/api/sites/{_world.SiteB.Id}/rooms", new { name = "Injected" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PostAsync($"/api/rooms/{_world.RoomB.Id}/devices", new { name = "Injected" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PutAsync($"/api/customers/{_world.B.Id}", new { name = "Hijack", code = _world.B.Code, isActive = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PutAsync($"/api/devices/{_world.DeviceB.Id}", new { name = "Hijack" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.DeleteAsync($"/api/devices/{_world.DeviceB.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.DeleteAsync($"/api/sites/{_world.SiteB.Id}")).StatusCode);

        // Customer B is untouched.
        var device = await _world.Admin.GetJsonAsync<DeviceDto>($"/api/devices/{_world.DeviceB.Id}");
        Assert.Equal("Codec", device.Name);
    }

    [Fact]
    public async Task Export_outside_scope_is_not_found_and_inside_scope_contains_only_that_customer()
    {
        using var manager = await factory.SignInAsync("manager");
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"/api/customers/{_world.B.Id}/export")).StatusCode);

        var response = await manager.GetAsync($"/api/customers/{_world.A.Id}/export");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        var csv = await response.Content.ReadAsStringAsync();
        Assert.Contains(_world.A.Name, csv, StringComparison.Ordinal);
        Assert.DoesNotContain(_world.B.Name, csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Search_never_returns_other_customers()
    {
        using var engineer2 = await factory.SignInAsync("engineer2");
        var hits = await engineer2.GetJsonAsync<JsonElement>($"/api/search?q={Uri.EscapeDataString(_world.A.Name)}");
        Assert.Equal(0, hits.GetArrayLength());
        var own = await engineer2.GetJsonAsync<JsonElement>($"/api/search?q={Uri.EscapeDataString(_world.B.Name)}");
        Assert.True(own.GetArrayLength() >= 1);
    }

    [Fact]
    public async Task Dashboard_totals_are_scoped()
    {
        using var engineer2 = await factory.SignInAsync("engineer2");
        var summary = await engineer2.GetJsonAsync<JsonElement>("/api/dashboard/summary");
        var totals = summary.GetProperty("totals");
        Assert.Equal(1, totals.GetProperty("customers").GetInt32());
        Assert.Equal(1, totals.GetProperty("devices").GetInt32());
    }

    [Fact]
    public async Task Administrator_without_assignments_sees_no_customers()
    {
        using var admin2 = await factory.SignInAsync("admin2");
        var customers = await admin2.GetJsonAsync<Paged<CustomerDto>>("/api/customers");
        Assert.Empty(customers.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await admin2.GetAsync($"/api/customers/{_world.A.Id}")).StatusCode);
    }

    [Fact]
    public async Task Customer_user_is_confined_to_its_customer_and_cannot_receive_all_customers_access()
    {
        using var customer = await factory.SignInAsync("customer");
        var visible = await customer.GetJsonAsync<Paged<CustomerDto>>("/api/customers?pageSize=200");
        Assert.All(visible.Items, c => Assert.Equal(_world.A.Id, c.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await customer.GetAsync($"/api/devices/{_world.DeviceB.Id}")).StatusCode);

        // Only an administrator who already has all-customers access may grant it, and never to a customer user.
        var attempt = await _world.Admin.PutAsync($"/api/access/users/{_world.UserIds["customer"]}/account", new { allCustomersAccess = true, isDisabled = false });
        Assert.Equal(HttpStatusCode.BadRequest, attempt.StatusCode);
    }

    [Fact]
    public async Task Administrators_cannot_grant_customers_outside_their_own_scope()
    {
        using var admin2 = await factory.SignInAsync("admin2");
        var response = await admin2.PutAsync($"/api/access/users/{_world.UserIds["engineer"]}/customers", new { customerIds = new[] { _world.B.Id } });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Customer_bound_audit_events_are_scoped()
    {
        using var manager = await factory.SignInAsync("manager");
        var audit = await manager.GetJsonAsync<JsonElement>("/api/audit?pageSize=200");
        var customerIds = audit.GetProperty("items").EnumerateArray()
            .Select(e => e.GetProperty("customerId"))
            .Where(c => c.ValueKind == JsonValueKind.String)
            .Select(c => Guid.Parse(c.GetString()!))
            .ToList();
        Assert.DoesNotContain(_world.B.Id, customerIds);
    }
}
