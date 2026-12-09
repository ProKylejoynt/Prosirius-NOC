using Prosirius.Noc.Domain.Common;

namespace Prosirius.Noc.Domain.Hierarchy;

public sealed class Customer : Entity
{
    public const int NameMaxLength = 200;
    public const int CodeMaxLength = 32;

    public string Name { get; set; } = string.Empty;

    /// <summary>Short unique reference used by engineers (for example ACME).</summary>
    public string Code { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }

    /// <summary>IANA time zone used for customer-facing reporting.</summary>
    public string TimeZoneId { get; set; } = "Africa/Johannesburg";

    public List<Site> Sites { get; set; } = [];
}

public sealed class Site : Entity, ICustomerOwned
{
    public const int NameMaxLength = 200;

    public Guid CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string? Notes { get; set; }
    public List<Room> Rooms { get; set; } = [];
}

public sealed class Room : Entity, ICustomerOwned
{
    public const int NameMaxLength = 200;

    /// <summary>Denormalised owner for fail-closed customer filtering.</summary>
    public Guid CustomerId { get; set; }
    public Guid SiteId { get; set; }
    public Site? Site { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Floor { get; set; }
    public string? Notes { get; set; }
    public List<Device> Devices { get; set; } = [];
}

public enum DeviceOrigin
{
    Manual = 0,
    Discovered = 1,
}

/// <summary>
/// A device record in the customer hierarchy. A manually created device carries no live state;
/// live state only comes from MonitoringRecord rows produced by verified connectors.
/// </summary>
public sealed class Device : Entity, ICustomerOwned
{
    public const int NameMaxLength = 200;

    public Guid CustomerId { get; set; }
    public Guid SiteId { get; set; }
    public Guid RoomId { get; set; }
    public Room? Room { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Manufacturer { get; set; }
    public string? Model { get; set; }
    public string? SerialNumber { get; set; }
    public string? Category { get; set; }
    public string? Notes { get; set; }
    public DeviceOrigin Origin { get; set; } = DeviceOrigin.Manual;
}
