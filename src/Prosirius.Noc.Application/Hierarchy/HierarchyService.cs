using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Domain.Common;
using Prosirius.Noc.Domain.Hierarchy;
using Prosirius.Noc.Domain.Identity;
using Prosirius.Noc.Domain.Operations;

namespace Prosirius.Noc.Application.Hierarchy;

public sealed record CustomerDto(Guid Id, string Name, string Code, bool IsActive, string? Notes, string TimeZoneId, int SiteCount, DateTime UpdatedUtc);
public sealed record CustomerRequest(string Name, string Code, bool IsActive, string? Notes, string? TimeZoneId);
public sealed record SiteDto(Guid Id, Guid CustomerId, string Name, string? Address, string? Notes, int RoomCount, DateTime UpdatedUtc);
public sealed record SiteRequest(string Name, string? Address, string? Notes);
public sealed record RoomDto(Guid Id, Guid CustomerId, Guid SiteId, string Name, string? Floor, string? Notes, int DeviceCount, DateTime UpdatedUtc);
public sealed record RoomRequest(string Name, string? Floor, string? Notes);
public sealed record DeviceDto(Guid Id, Guid CustomerId, Guid SiteId, Guid RoomId, string Name, string? Manufacturer, string? Model, string? SerialNumber, string? Category, string? Notes, string Origin, DateTime UpdatedUtc);
public sealed record DeviceRequest(string Name, string? Manufacturer, string? Model, string? SerialNumber, string? Category, string? Notes);

/// <summary>
/// Customer → Site → Room → Device administration. Every lookup goes through the customer-scoped query filter,
/// so an id outside the caller's scope behaves exactly like an id that does not exist (404).
/// </summary>
public sealed class HierarchyService(INocDbContext db, ICurrentAccess access, IAuditWriter audit)
{
    private const int OptionalTextMax = 1000;

    // ---- Customers ----
    public Task<PagedResult<CustomerDto>> ListCustomersAsync(string? search, PageRequest page, CancellationToken ct)
    {
        var query = db.Customers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(c => c.Name.Contains(term) || c.Code.Contains(term));
        }

        return query.OrderBy(c => c.Name)
            .Select(c => new CustomerDto(c.Id, c.Name, c.Code, c.IsActive, c.Notes, c.TimeZoneId, c.Sites.Count, c.UpdatedUtc))
            .ToPagedAsync(page, ct);
    }

    public async Task<CustomerDto> GetCustomerAsync(Guid id, CancellationToken ct) =>
        await db.Customers.AsNoTracking().Where(c => c.Id == id)
            .Select(c => new CustomerDto(c.Id, c.Name, c.Code, c.IsActive, c.Notes, c.TimeZoneId, c.Sites.Count, c.UpdatedUtc))
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException();

    public async Task<CustomerDto> CreateCustomerAsync(CustomerRequest request, CancellationToken ct)
    {
        var (name, code, tz) = ValidateCustomer(request);

        // Uniqueness is global; the check deliberately ignores scope so two customers can never share a code.
        if (await db.Customers.IgnoreQueryFilters().AnyAsync(c => c.Code == code, ct))
        {
            throw new ConflictException($"Customer code '{code}' is already in use.");
        }

        var customer = new Customer { Name = name, Code = code, IsActive = request.IsActive, Notes = Validate.Optional(request.Notes), TimeZoneId = tz };
        db.Customers.Add(customer);

        // The creator is assigned to the new customer so they can manage it; this grants no other customer.
        var actor = access.Current;
        if (actor.UserId is { } userId && !actor.Scope.IsUnrestricted)
        {
            db.UserCustomerAssignments.Add(new UserCustomerAssignment { UserId = userId, CustomerId = customer.Id });
        }

        audit.Stage(new AuditEntry(AuditCategories.Hierarchy, "customer.create", AuditOutcome.Success, "Customer", customer.Id.ToString(), customer.Id, new { customer.Name, customer.Code }));
        await db.SaveChangesAsync(ct);

        // Built from the saved entity: the caller's scope for this request was resolved before the new assignment existed.
        return new CustomerDto(customer.Id, customer.Name, customer.Code, customer.IsActive, customer.Notes, customer.TimeZoneId, 0, customer.UpdatedUtc);
    }

    public async Task<CustomerDto> UpdateCustomerAsync(Guid id, CustomerRequest request, CancellationToken ct)
    {
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException();
        var (name, code, tz) = ValidateCustomer(request);
        if (await db.Customers.IgnoreQueryFilters().AnyAsync(c => c.Code == code && c.Id != id, ct))
        {
            throw new ConflictException($"Customer code '{code}' is already in use.");
        }

        var before = new { customer.Name, customer.Code, customer.IsActive, customer.TimeZoneId };
        customer.Name = name;
        customer.Code = code;
        customer.IsActive = request.IsActive;
        customer.Notes = Validate.Optional(request.Notes);
        customer.TimeZoneId = tz;
        audit.Stage(new AuditEntry(AuditCategories.Hierarchy, "customer.update", AuditOutcome.Success, "Customer", id.ToString(), id, new { before, after = new { name, code, request.IsActive, tz } }));
        await db.SaveChangesAsync(ct);
        return await GetCustomerAsync(id, ct);
    }

    public async Task DeleteCustomerAsync(Guid id, CancellationToken ct)
    {
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException();
        if (await db.Sites.AnyAsync(s => s.CustomerId == id, ct))
        {
            throw new ConflictException("Delete or move the customer's sites first.");
        }

        if (await db.CustomerIntegrationMappings.AnyAsync(m => m.CustomerId == id, ct) || await db.MonitoringRecords.AnyAsync(m => m.CustomerId == id, ct))
        {
            throw new ConflictException("The customer still has integration mappings or monitoring records.");
        }

        var assignments = await db.UserCustomerAssignments.Where(a => a.CustomerId == id).ToListAsync(ct);
        db.UserCustomerAssignments.RemoveRange(assignments);
        db.Customers.Remove(customer);
        audit.Stage(new AuditEntry(AuditCategories.Hierarchy, "customer.delete", AuditOutcome.Success, "Customer", id.ToString(), id, new { customer.Name, customer.Code }));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Exports one customer's hierarchy as CSV. Scope-checked like every other lookup and audited.
    /// Values are neutralised against spreadsheet formula injection.
    /// </summary>
    public async Task<(string FileName, string Csv)> ExportCustomerHierarchyAsync(Guid customerId, CancellationToken ct)
    {
        var customer = await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == customerId, ct) ?? throw new NotFoundException();
        var rows = await (from d in db.Devices.AsNoTracking()
                          join r in db.Rooms.AsNoTracking() on d.RoomId equals r.Id
                          join s in db.Sites.AsNoTracking() on d.SiteId equals s.Id
                          where d.CustomerId == customerId
                          orderby s.Name, r.Name, d.Name
                          select new { Site = s.Name, Room = r.Name, d.Name, d.Manufacturer, d.Model, d.SerialNumber, d.Category, Origin = d.Origin.ToString() })
                         .ToListAsync(ct);

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Customer,Site,Room,Device,Manufacturer,Model,SerialNumber,Category,Origin");
        foreach (var row in rows)
        {
            sb.AppendLine(string.Join(',', new[] { customer.Name, row.Site, row.Room, row.Name, row.Manufacturer, row.Model, row.SerialNumber, row.Category, row.Origin }.Select(CsvCell)));
        }

        await audit.WriteNowAsync(new AuditEntry(AuditCategories.Hierarchy, "customer.export", AuditOutcome.Success, "Customer", customerId.ToString(), customerId, new { rows = rows.Count }), ct);
        return ($"{customer.Code}-hierarchy.csv", sb.ToString());
    }

    public static string CsvCell(string? value)
    {
        var v = value ?? string.Empty;
        if (v.Length > 0 && v[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            v = "'" + v;
        }

        return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : v;
    }

    // ---- Sites ----
    public async Task<PagedResult<SiteDto>> ListSitesAsync(Guid customerId, PageRequest page, CancellationToken ct)
    {
        await EnsureCustomerVisibleAsync(customerId, ct);
        return await db.Sites.AsNoTracking().Where(s => s.CustomerId == customerId).OrderBy(s => s.Name)
            .Select(s => new SiteDto(s.Id, s.CustomerId, s.Name, s.Address, s.Notes, s.Rooms.Count, s.UpdatedUtc))
            .ToPagedAsync(page, ct);
    }

    public async Task<SiteDto> GetSiteAsync(Guid id, CancellationToken ct) =>
        await db.Sites.AsNoTracking().Where(s => s.Id == id)
            .Select(s => new SiteDto(s.Id, s.CustomerId, s.Name, s.Address, s.Notes, s.Rooms.Count, s.UpdatedUtc))
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException();

    public async Task<SiteDto> CreateSiteAsync(Guid customerId, SiteRequest request, CancellationToken ct)
    {
        await EnsureCustomerVisibleAsync(customerId, ct);
        ValidateNamed(request.Name, Site.NameMaxLength, request.Address, request.Notes);
        var name = request.Name.Trim();
        if (await db.Sites.AnyAsync(s => s.CustomerId == customerId && s.Name == name, ct))
        {
            throw new ConflictException($"Site '{name}' already exists for this customer.");
        }

        var site = new Site { CustomerId = customerId, Name = name, Address = Validate.Optional(request.Address), Notes = Validate.Optional(request.Notes) };
        db.Sites.Add(site);
        audit.Stage(new AuditEntry(AuditCategories.Hierarchy, "site.create", AuditOutcome.Success, "Site", site.Id.ToString(), customerId, new { site.Name }));
        await db.SaveChangesAsync(ct);
        return await GetSiteAsync(site.Id, ct);
    }

    public async Task<SiteDto> UpdateSiteAsync(Guid id, SiteRequest request, CancellationToken ct)
    {
        var site = await db.Sites.SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException();
        ValidateNamed(request.Name, Site.NameMaxLength, request.Address, request.Notes);
        var name = request.Name.Trim();
        if (await db.Sites.AnyAsync(s => s.CustomerId == site.CustomerId && s.Name == name && s.Id != id, ct))
        {
            throw new ConflictException($"Site '{name}' already exists for this customer.");
        }

        site.Name = name;
        site.Address = Validate.Optional(request.Address);
        site.Notes = Validate.Optional(request.Notes);
        audit.Stage(new AuditEntry(AuditCategories.Hierarchy, "site.update", AuditOutcome.Success, "Site", id.ToString(), site.CustomerId, new { site.Name }));
        await db.SaveChangesAsync(ct);
        return await GetSiteAsync(id, ct);
    }

    public async Task DeleteSiteAsync(Guid id, CancellationToken ct)
    {
        var site = await db.Sites.SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException();
        if (await db.Rooms.AnyAsync(r => r.SiteId == id, ct))
        {
            throw new ConflictException("Delete the site's rooms first.");
        }

        db.Sites.Remove(site);
        audit.Stage(new AuditEntry(AuditCategories.Hierarchy, "site.delete", AuditOutcome.Success, "Site", id.ToString(), site.CustomerId, new { site.Name }));
        await db.SaveChangesAsync(ct);
    }

    // ---- Rooms ----
    public async Task<PagedResult<RoomDto>> ListRoomsAsync(Guid siteId, PageRequest page, CancellationToken ct)
    {
        _ = await db.Sites.AsNoTracking().SingleOrDefaultAsync(s => s.Id == siteId, ct) ?? throw new NotFoundException();
        return await db.Rooms.AsNoTracking().Where(r => r.SiteId == siteId).OrderBy(r => r.Name)
            .Select(r => new RoomDto(r.Id, r.CustomerId, r.SiteId, r.Name, r.Floor, r.Notes, r.Devices.Count, r.UpdatedUtc))
            .ToPagedAsync(page, ct);
    }

    public async Task<RoomDto> GetRoomAsync(Guid id, CancellationToken ct) =>
        await db.Rooms.AsNoTracking().Where(r => r.Id == id)
            .Select(r => new RoomDto(r.Id, r.CustomerId, r.SiteId, r.Name, r.Floor, r.Notes, r.Devices.Count, r.UpdatedUtc))
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException();

    public async Task<RoomDto> CreateRoomAsync(Guid siteId, RoomRequest request, CancellationToken ct)
    {
        var site = await db.Sites.AsNoTracking().SingleOrDefaultAsync(s => s.Id == siteId, ct) ?? throw new NotFoundException();
        ValidateNamed(request.Name, Room.NameMaxLength, request.Floor, request.Notes);
        var name = request.Name.Trim();
        if (await db.Rooms.AnyAsync(r => r.SiteId == siteId && r.Name == name, ct))
        {
            throw new ConflictException($"Room '{name}' already exists at this site.");
        }

        var room = new Room { CustomerId = site.CustomerId, SiteId = siteId, Name = name, Floor = Validate.Optional(request.Floor), Notes = Validate.Optional(request.Notes) };
        db.Rooms.Add(room);
        audit.Stage(new AuditEntry(AuditCategories.Hierarchy, "room.create", AuditOutcome.Success, "Room", room.Id.ToString(), site.CustomerId, new { room.Name, siteId }));
        await db.SaveChangesAsync(ct);
        return await GetRoomAsync(room.Id, ct);
    }

    public async Task<RoomDto> UpdateRoomAsync(Guid id, RoomRequest request, CancellationToken ct)
    {
        var room = await db.Rooms.SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException();
        ValidateNamed(request.Name, Room.NameMaxLength, request.Floor, request.Notes);
        var name = request.Name.Trim();
        if (await db.Rooms.AnyAsync(r => r.SiteId == room.SiteId && r.Name == name && r.Id != id, ct))
        {
            throw new ConflictException($"Room '{name}' already exists at this site.");
        }

        room.Name = name;
        room.Floor = Validate.Optional(request.Floor);
        room.Notes = Validate.Optional(request.Notes);
        audit.Stage(new AuditEntry(AuditCategories.Hierarchy, "room.update", AuditOutcome.Success, "Room", id.ToString(), room.CustomerId, new { room.Name }));
        await db.SaveChangesAsync(ct);
        return await GetRoomAsync(id, ct);
    }

    public async Task DeleteRoomAsync(Guid id, CancellationToken ct)
    {
        var room = await db.Rooms.SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException();
        if (await db.Devices.AnyAsync(d => d.RoomId == id, ct))
        {
            throw new ConflictException("Delete the room's devices first.");
        }

        db.Rooms.Remove(room);
        audit.Stage(new AuditEntry(AuditCategories.Hierarchy, "room.delete", AuditOutcome.Success, "Room", id.ToString(), room.CustomerId, new { room.Name }));
        await db.SaveChangesAsync(ct);
    }

    // ---- Devices ----
    public async Task<PagedResult<DeviceDto>> ListDevicesAsync(Guid roomId, PageRequest page, CancellationToken ct)
    {
        _ = await db.Rooms.AsNoTracking().SingleOrDefaultAsync(r => r.Id == roomId, ct) ?? throw new NotFoundException();
        return await db.Devices.AsNoTracking().Where(d => d.RoomId == roomId).OrderBy(d => d.Name)
            .Select(d => new DeviceDto(d.Id, d.CustomerId, d.SiteId, d.RoomId, d.Name, d.Manufacturer, d.Model, d.SerialNumber, d.Category, d.Notes, d.Origin.ToString(), d.UpdatedUtc))
            .ToPagedAsync(page, ct);
    }

    public async Task<DeviceDto> GetDeviceAsync(Guid id, CancellationToken ct) =>
        await db.Devices.AsNoTracking().Where(d => d.Id == id)
            .Select(d => new DeviceDto(d.Id, d.CustomerId, d.SiteId, d.RoomId, d.Name, d.Manufacturer, d.Model, d.SerialNumber, d.Category, d.Notes, d.Origin.ToString(), d.UpdatedUtc))
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException();

    public async Task<DeviceDto> CreateDeviceAsync(Guid roomId, DeviceRequest request, CancellationToken ct)
    {
        var room = await db.Rooms.AsNoTracking().SingleOrDefaultAsync(r => r.Id == roomId, ct) ?? throw new NotFoundException();
        ValidateDevice(request);

        // Devices are never de-duplicated by name, serial or model; each manual record is distinct.
        var device = new Device
        {
            CustomerId = room.CustomerId,
            SiteId = room.SiteId,
            RoomId = roomId,
            Name = request.Name.Trim(),
            Manufacturer = Validate.Optional(request.Manufacturer),
            Model = Validate.Optional(request.Model),
            SerialNumber = Validate.Optional(request.SerialNumber),
            Category = Validate.Optional(request.Category),
            Notes = Validate.Optional(request.Notes),
            Origin = DeviceOrigin.Manual,
        };
        db.Devices.Add(device);
        audit.Stage(new AuditEntry(AuditCategories.Hierarchy, "device.create", AuditOutcome.Success, "Device", device.Id.ToString(), room.CustomerId, new { device.Name, roomId }));
        await db.SaveChangesAsync(ct);
        return await GetDeviceAsync(device.Id, ct);
    }

    public async Task<DeviceDto> UpdateDeviceAsync(Guid id, DeviceRequest request, CancellationToken ct)
    {
        var device = await db.Devices.SingleOrDefaultAsync(d => d.Id == id, ct) ?? throw new NotFoundException();
        ValidateDevice(request);
        device.Name = request.Name.Trim();
        device.Manufacturer = Validate.Optional(request.Manufacturer);
        device.Model = Validate.Optional(request.Model);
        device.SerialNumber = Validate.Optional(request.SerialNumber);
        device.Category = Validate.Optional(request.Category);
        device.Notes = Validate.Optional(request.Notes);
        audit.Stage(new AuditEntry(AuditCategories.Hierarchy, "device.update", AuditOutcome.Success, "Device", id.ToString(), device.CustomerId, new { device.Name }));
        await db.SaveChangesAsync(ct);
        return await GetDeviceAsync(id, ct);
    }

    public async Task DeleteDeviceAsync(Guid id, CancellationToken ct)
    {
        var device = await db.Devices.SingleOrDefaultAsync(d => d.Id == id, ct) ?? throw new NotFoundException();
        if (await db.MonitoringRecords.AnyAsync(m => m.DeviceId == id, ct))
        {
            throw new ConflictException("The device is linked to monitoring records.");
        }

        db.Devices.Remove(device);
        audit.Stage(new AuditEntry(AuditCategories.Hierarchy, "device.delete", AuditOutcome.Success, "Device", id.ToString(), device.CustomerId, new { device.Name }));
        await db.SaveChangesAsync(ct);
    }

    private async Task EnsureCustomerVisibleAsync(Guid customerId, CancellationToken ct)
    {
        if (!await db.Customers.AnyAsync(c => c.Id == customerId, ct))
        {
            throw new NotFoundException();
        }
    }

    private static (string Name, string Code, string TimeZone) ValidateCustomer(CustomerRequest request)
    {
        var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        var tz = string.IsNullOrWhiteSpace(request.TimeZoneId) ? "Africa/Johannesburg" : request.TimeZoneId.Trim();
        new Validate()
            .Required("name", request.Name, Customer.NameMaxLength)
            .Required("code", code, Customer.CodeMaxLength)
            .That(code.Length == 0 || code.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'), "code", "Use letters, digits, '-' or '_' only.")
            .MaxLength("notes", request.Notes, OptionalTextMax)
            .That(TimeZoneInfo.TryFindSystemTimeZoneById(tz, out _), "timeZoneId", "Unknown time zone.")
            .ThrowIfInvalid();
        return (request.Name.Trim(), code, tz);
    }

    private static void ValidateNamed(string? name, int max, string? optionalA, string? notes) =>
        new Validate()
            .Required("name", name, max)
            .MaxLength("address", optionalA, 500)
            .MaxLength("notes", notes, OptionalTextMax)
            .ThrowIfInvalid();

    private static void ValidateDevice(DeviceRequest request) =>
        new Validate()
            .Required("name", request.Name, Device.NameMaxLength)
            .MaxLength("manufacturer", request.Manufacturer, 100)
            .MaxLength("model", request.Model, 100)
            .MaxLength("serialNumber", request.SerialNumber, 100)
            .MaxLength("category", request.Category, 100)
            .MaxLength("notes", request.Notes, OptionalTextMax)
            .ThrowIfInvalid();
}

/// <summary>Customer and site search for the dashboard search widget.</summary>
public sealed class SearchService(INocDbContext db)
{
    public sealed record SearchHit(string Kind, Guid Id, Guid CustomerId, string Name, string? Detail);

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string? query, CancellationToken ct)
    {
        var term = query?.Trim() ?? string.Empty;
        if (term.Length < 2 || term.Length > 100)
        {
            return [];
        }

        var customers = await db.Customers.AsNoTracking()
            .Where(c => c.Name.Contains(term) || c.Code.Contains(term))
            .OrderBy(c => c.Name).Take(10)
            .Select(c => new SearchHit("customer", c.Id, c.Id, c.Name, c.Code))
            .ToListAsync(ct);
        var sites = await db.Sites.AsNoTracking()
            .Where(s => s.Name.Contains(term))
            .OrderBy(s => s.Name).Take(10)
            .Select(s => new SearchHit("site", s.Id, s.CustomerId, s.Name, s.Customer!.Name))
            .ToListAsync(ct);
        return [.. customers, .. sites];
    }
}

/// <summary>Helper for endpoints that must reject callers lacking a permission inside a service call.</summary>
public static class PermissionGuard
{
    public static void Require(AccessContext access, Permission permission)
    {
        if (!access.Has(permission))
        {
            throw new UnauthorizedAccessException($"Permission '{permission}' is required.");
        }
    }
}
