namespace Prosirius.Noc.Domain.Common;

/// <summary>Base type for persisted entities. Identifiers are server-generated GUIDs.</summary>
public abstract class Entity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>
/// Marks an entity that belongs to exactly one customer. Every query over such an entity is
/// filtered by the caller's customer scope and the filter fails closed.
/// </summary>
public interface ICustomerOwned
{
    Guid CustomerId { get; }
}

/// <summary>Thrown when a request violates a domain rule. Mapped to HTTP 400 validation problems.</summary>
public sealed class DomainValidationException : Exception
{
    public DomainValidationException(string field, string message)
        : base(message)
    {
        Errors = new Dictionary<string, string[]> { [field] = [message] };
    }

    public DomainValidationException(IDictionary<string, string[]> errors)
        : base("One or more validation errors occurred.")
    {
        Errors = new Dictionary<string, string[]>(errors);
    }

    public DomainValidationException()
        : this(new Dictionary<string, string[]>())
    {
    }

    public DomainValidationException(string message)
        : this("request", message)
    {
    }

    public DomainValidationException(string message, Exception innerException)
        : base(message, innerException)
    {
        Errors = new Dictionary<string, string[]> { ["request"] = [message] };
    }

    public IReadOnlyDictionary<string, string[]> Errors { get; }
}

/// <summary>Thrown when an object does not exist or is outside the caller's customer scope (mapped to 404).</summary>
public sealed class NotFoundException : Exception
{
    public NotFoundException()
        : base("The requested resource was not found.")
    {
    }

    public NotFoundException(string message)
        : base(message)
    {
    }

    public NotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Thrown when a request conflicts with current state (duplicate key, children present). Mapped to 409.</summary>
public sealed class ConflictException : Exception
{
    public ConflictException()
        : base("The request conflicts with the current state.")
    {
    }

    public ConflictException(string message)
        : base(message)
    {
    }

    public ConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
