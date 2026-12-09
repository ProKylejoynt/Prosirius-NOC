using Prosirius.Noc.Domain.Identity;

namespace Prosirius.Noc.Application.Access;

/// <summary>
/// The set of customers a caller may see. Fails closed: the default is no customers.
/// Unrestricted scope is only produced by an explicit, audited all-customers grant or by a named system job scope.
/// </summary>
public sealed record CustomerScope
{
    private CustomerScope(bool isUnrestricted, Guid[] customerIds, string description)
    {
        IsUnrestricted = isUnrestricted;
        CustomerIds = customerIds;
        Description = description;
    }

    public bool IsUnrestricted { get; }

    /// <summary>Customer ids visible to the caller. Ignored when <see cref="IsUnrestricted"/> is true.</summary>
    public Guid[] CustomerIds { get; }

    public string Description { get; }

    public static CustomerScope None { get; } = new(false, [], "none");

    public static CustomerScope AllCustomers(string reason) => new(true, [], reason);

    public static CustomerScope Restricted(IEnumerable<Guid> customerIds) => new(false, customerIds.Distinct().ToArray(), "assigned");

    public bool Allows(Guid customerId) => IsUnrestricted || Array.IndexOf(CustomerIds, customerId) >= 0;
}

/// <summary>Resolved identity, fixed roles, effective permissions and customer scope of the current caller.</summary>
public sealed class AccessContext
{
    public static readonly AccessContext Anonymous = new(null, "anonymous", false, new HashSet<FixedRole>(), new HashSet<Permission>(), CustomerScope.None);

    public AccessContext(Guid? userId, string displayName, bool isAuthenticated, IReadOnlySet<FixedRole> roles, IReadOnlySet<Permission> permissions, CustomerScope scope)
    {
        UserId = userId;
        DisplayName = displayName;
        IsAuthenticated = isAuthenticated;
        Roles = roles;
        Permissions = permissions;
        Scope = scope;
    }

    public Guid? UserId { get; }
    public string DisplayName { get; }
    public bool IsAuthenticated { get; }
    public IReadOnlySet<FixedRole> Roles { get; }
    public IReadOnlySet<Permission> Permissions { get; }
    public CustomerScope Scope { get; }

    public bool Has(Permission permission) => Permissions.Contains(permission);
}

/// <summary>Per-request (or per-job) access state. Populated by the web layer after authentication.</summary>
public interface ICurrentAccess
{
    AccessContext Current { get; }
}

/// <summary>Supplies the customer scope used by the database query filters.</summary>
public interface ICustomerScopeAccessor
{
    CustomerScope Current { get; }

    /// <summary>Elevates to an unrestricted system scope for a named background operation; audited by the caller.</summary>
    IDisposable BeginSystemScope(string reason);
}

/// <summary>Non-sensitive information about the current request, for audit records.</summary>
public interface IRequestInfo
{
    string? CorrelationId { get; }
    string? RemoteAddress { get; }
}

/// <summary>External identity presented by an authentication handler (Entra or development-test).</summary>
public sealed record ExternalIdentity(string ObjectId, string? TenantId, string DisplayName, string? UserPrincipalName, IReadOnlyCollection<string> GroupObjectIds);
