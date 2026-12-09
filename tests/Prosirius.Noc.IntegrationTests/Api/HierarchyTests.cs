using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Prosirius.Noc.IntegrationTests.Infrastructure;

namespace Prosirius.Noc.IntegrationTests.Api;

[Collection(ApiCollection.Name)]
public sealed class HierarchyTests(NocApiFactory factory)
{
    [Fact]
    public async Task Administrator_can_manage_the_full_hierarchy_manually()
    {
        using var admin = await factory.SignInAsync("admin");
        var code = "H-" + Guid.NewGuid().ToString("N")[..6];
        var customer = await admin.PostJsonAsync<CustomerDto>("/api/customers", new { name = "Hierarchy Ltd", code, isActive = true, notes = "manual" });
        Assert.Equal(code.ToUpperInvariant(), customer.Code);

        var site = await admin.PostJsonAsync<SiteDto>($"/api/customers/{customer.Id}/sites", new { name = "Cape Town", address = "1 Main Rd" });
        var room = await admin.PostJsonAsync<RoomDto>($"/api/sites/{site.Id}/rooms", new { name = "Room 1", floor = "2" });
        var device = await admin.PostJsonAsync<DeviceDto>($"/api/rooms/{room.Id}/devices", new { name = "Display", manufacturer = "Any", serialNumber = "X1" });
        Assert.Equal("Manual", device.Origin);
        Assert.Equal(customer.Id, device.CustomerId);
        Assert.Equal(site.Id, device.SiteId);

        var updated = await admin.PutJsonAsync<DeviceDto>($"/api/devices/{device.Id}", new { name = "Display Left", serialNumber = "X1" });
        Assert.Equal("Display Left", updated.Name);

        var devices = await admin.GetJsonAsync<Paged<DeviceDto>>($"/api/rooms/{room.Id}/devices");
        Assert.Single(devices.Items);
        Assert.Equal(1, (await admin.GetJsonAsync<RoomDto>($"/api/rooms/{room.Id}")).DeviceCount);

        // Parents cannot be deleted while they have children.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/customers/{customer.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/rooms/{room.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/devices/{device.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/rooms/{room.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/sites/{site.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/customers/{customer.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/customers/{customer.Id}")).StatusCode);
    }

    [Fact]
    public async Task Duplicate_customer_codes_are_rejected()
    {
        using var admin = await factory.SignInAsync("admin");
        var code = "D-" + Guid.NewGuid().ToString("N")[..6];
        await admin.PostJsonAsync<CustomerDto>("/api/customers", new { name = "One", code, isActive = true });
        var duplicate = await admin.PostAsync("/api/customers", new { name = "Two", code = code.ToLowerInvariant(), isActive = true });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task Invalid_input_returns_validation_problem_details()
    {
        using var admin = await factory.SignInAsync("admin");
        var response = await admin.PostAsync("/api/customers", new { name = "", code = "bad code!", isActive = true, timeZoneId = "Mars/Olympus" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        var errors = problem.GetProperty("errors");
        Assert.True(errors.TryGetProperty("name", out _));
        Assert.True(errors.TryGetProperty("code", out _));
        Assert.True(errors.TryGetProperty("timeZoneId", out _));
        Assert.True(problem.TryGetProperty("correlationId", out _));
    }

    [Fact]
    public async Task Devices_with_identical_name_and_serial_are_never_merged()
    {
        using var admin = await factory.SignInAsync("admin");
        var customer = await admin.PostJsonAsync<CustomerDto>("/api/customers", new { name = "Merge Check", code = "M-" + Guid.NewGuid().ToString("N")[..6], isActive = true });
        var site = await admin.PostJsonAsync<SiteDto>($"/api/customers/{customer.Id}/sites", new { name = "S" });
        var room = await admin.PostJsonAsync<RoomDto>($"/api/sites/{site.Id}/rooms", new { name = "R" });
        var first = await admin.PostJsonAsync<DeviceDto>($"/api/rooms/{room.Id}/devices", new { name = "Codec", serialNumber = "SAME" });
        var second = await admin.PostJsonAsync<DeviceDto>($"/api/rooms/{room.Id}/devices", new { name = "Codec", serialNumber = "SAME" });
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(2, (await admin.GetJsonAsync<Paged<DeviceDto>>($"/api/rooms/{room.Id}/devices")).TotalCount);
    }

    [Fact]
    public async Task Hierarchy_changes_are_audited_with_actor_and_correlation_id()
    {
        using var admin = await factory.SignInAsync("admin");
        var code = "AU-" + Guid.NewGuid().ToString("N")[..6];
        var customer = await admin.PostJsonAsync<CustomerDto>("/api/customers", new { name = "Audit Me", code, isActive = true });
        var audit = await admin.GetJsonAsync<JsonElement>("/api/audit?category=hierarchy&pageSize=200");
        var entry = audit.GetProperty("items").EnumerateArray().First(e => e.GetProperty("targetId").GetString() == customer.Id.ToString());
        Assert.Equal("customer.create", entry.GetProperty("action").GetString());
        Assert.Equal("TEST admin", entry.GetProperty("actor").GetString());
        Assert.Equal("Success", entry.GetProperty("outcome").GetString());
        Assert.False(string.IsNullOrEmpty(entry.GetProperty("correlationId").GetString()));
    }
}


