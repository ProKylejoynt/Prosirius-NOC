using System.Text.Json;

namespace Prosirius.Noc.IntegrationTests.Infrastructure;

public sealed record CustomerDto(Guid Id, string Name, string Code, bool IsActive, string? Notes, string TimeZoneId, int SiteCount);
public sealed record SiteDto(Guid Id, Guid CustomerId, string Name, string? Address, int RoomCount);
public sealed record RoomDto(Guid Id, Guid CustomerId, Guid SiteId, string Name, int DeviceCount);
public sealed record DeviceDto(Guid Id, Guid CustomerId, Guid SiteId, Guid RoomId, string Name, string? SerialNumber, string Origin);
public sealed record Paged<T>(List<T> Items, int Page, int PageSize, int TotalCount);
public sealed record UserSummary(Guid Id, string DisplayName, List<string> Roles, int CustomerCount, bool AllCustomersAccess);

/// <summary>
/// Two customers (A and B) each with one site, room and device, plus persona assignments:
/// manager/senior/engineer/readonly/customer → A only; engineer2 → B only; admin → A and B (as creator); admin2 → none.
/// </summary>
public sealed class World
{
    public required ApiClient Admin { get; init; }
    public required Dictionary<string, Guid> UserIds { get; init; }
    public required CustomerDto A { get; init; }
    public required CustomerDto B { get; init; }
    public required SiteDto SiteA { get; init; }
    public required SiteDto SiteB { get; init; }
    public required RoomDto RoomA { get; init; }
    public required RoomDto RoomB { get; init; }
    public required DeviceDto DeviceA { get; init; }
    public required DeviceDto DeviceB { get; init; }

    public static async Task<World> CreateAsync(NocApiFactory factory)
    {
        var admin = await factory.SignInAsync("admin");
        foreach (var persona in NocApiFactory.Personas.Where(p => p != "admin"))
        {
            using var c = await factory.SignInAsync(persona);
        }

        var tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var a = await admin.PostJsonAsync<CustomerDto>("/api/customers", new { name = $"Alpha {tag}", code = $"A-{tag}", isActive = true });
        var b = await admin.PostJsonAsync<CustomerDto>("/api/customers", new { name = $"Bravo {tag}", code = $"B-{tag}", isActive = true });
        var siteA = await admin.PostJsonAsync<SiteDto>($"/api/customers/{a.Id}/sites", new { name = "Head Office" });
        var siteB = await admin.PostJsonAsync<SiteDto>($"/api/customers/{b.Id}/sites", new { name = "Head Office" });
        var roomA = await admin.PostJsonAsync<RoomDto>($"/api/sites/{siteA.Id}/rooms", new { name = "Boardroom" });
        var roomB = await admin.PostJsonAsync<RoomDto>($"/api/sites/{siteB.Id}/rooms", new { name = "Boardroom" });
        var deviceA = await admin.PostJsonAsync<DeviceDto>($"/api/rooms/{roomA.Id}/devices", new { name = "Codec", serialNumber = "SN-SAME" });
        var deviceB = await admin.PostJsonAsync<DeviceDto>($"/api/rooms/{roomB.Id}/devices", new { name = "Codec", serialNumber = "SN-SAME" });

        var users = await admin.GetJsonAsync<Paged<UserSummary>>("/api/access/users?pageSize=200");
        var ids = users.Items.Where(u => u.DisplayName.StartsWith("TEST ", StringComparison.Ordinal)).ToDictionary(u => u.DisplayName["TEST ".Length..], u => u.Id);
        foreach (var persona in new[] { "manager", "senior", "engineer", "readonly", "customer" })
        {
            await admin.PutJsonAsync<JsonElement>($"/api/access/users/{ids[persona]}/customers", new { customerIds = new[] { a.Id } });
        }

        await admin.PutJsonAsync<JsonElement>($"/api/access/users/{ids["engineer2"]}/customers", new { customerIds = new[] { b.Id } });
        await admin.PutJsonAsync<JsonElement>($"/api/access/users/{ids["admin2"]}/customers", new { customerIds = Array.Empty<Guid>() });

        return new World { Admin = admin, UserIds = ids, A = a, B = b, SiteA = siteA, SiteB = siteB, RoomA = roomA, RoomB = roomB, DeviceA = deviceA, DeviceB = deviceB };
    }
}
