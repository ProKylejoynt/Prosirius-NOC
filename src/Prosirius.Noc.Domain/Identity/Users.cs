using Prosirius.Noc.Domain.Common;

namespace Prosirius.Noc.Domain.Identity;

/// <summary>An application user, provisioned on first successful Entra (or development-test) sign-in.</summary>
public sealed class AppUser : Entity
{
    /// <summary>Entra object id ("oid" claim). Stable identity; never the e-mail address or display name.</summary>
    public string ExternalObjectId { get; set; } = string.Empty;
    public string? TenantId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string? UserPrincipalName { get; set; }
    public bool IsDisabled { get; set; }

    /// <summary>
    /// Explicit cross-customer access. Never granted by default; only a user with UsersManage may set it,
    /// every change is audited, and it is ignored when the user's only role is Customer User.
    /// </summary>
    public bool AllCustomersAccess { get; set; }

    public DateTime? LastLoginUtc { get; set; }
    public List<UserRoleAssignment> RoleAssignments { get; set; } = [];
    public List<UserCustomerAssignment> CustomerAssignments { get; set; } = [];
}

/// <summary>Application-level fixed role assignment, combined with Entra group mappings.</summary>
public sealed class UserRoleAssignment : Entity
{
    public Guid UserId { get; set; }
    public FixedRole Role { get; set; }
}

/// <summary>Maps an Entra security group object id to one fixed role.</summary>
public sealed class EntraGroupMapping : Entity
{
    public string GroupObjectId { get; set; } = string.Empty;
    public FixedRole Role { get; set; }
    public string? Description { get; set; }

    /// <summary>True when the mapping came from the non-secret bootstrap configuration rather than the UI.</summary>
    public bool IsBootstrap { get; set; }
}

public sealed class UserCustomerAssignment : Entity
{
    public Guid UserId { get; set; }
    public Guid CustomerId { get; set; }
}

/// <summary>One row per (role, permission) grant in the fixed-role permission matrix.</summary>
public sealed class RolePermission : Entity
{
    public FixedRole Role { get; set; }
    public Permission Permission { get; set; }
}

/// <summary>
/// Optional username/password credential for an application user (ADR 0010). The linked <see cref="AppUser"/> has
/// <c>ExternalObjectId = "local:{Id}"</c>, which can never collide with an Entra object id (a GUID) or a development
/// identity ("dev-…"). Roles come only from application-level assignments; local users have no Entra groups.
/// </summary>
public sealed class LocalAccount : Entity
{
    public const int UserNameMinLength = 3;
    public const int UserNameMaxLength = 64;
    public const int PasswordMinLength = 12;
    public const int PasswordMaxLength = 128;
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    public const string ObjectIdPrefix = "local:";

    public Guid UserId { get; set; }

    /// <summary>Normalised (trimmed, lower-case) user name; unique.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>PBKDF2 hash in the self-describing format produced by PasswordHashing. Never the password.</summary>
    public string PasswordHash { get; set; } = string.Empty;

    public DateTime PasswordChangedUtc { get; set; }

    /// <summary>Set when an administrator assigned the password; the user must replace it before doing anything else.</summary>
    public bool MustChangePassword { get; set; }

    public int FailedAttempts { get; set; }
    public DateTime? LockoutEndUtc { get; set; }

    /// <summary>Changes whenever the password changes or is reset; sessions carrying an older stamp are rejected.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");

    public string ExternalObjectId => ObjectIdPrefix + Id.ToString("N");

    public static string NormaliseUserName(string? userName) => (userName ?? string.Empty).Trim().ToLowerInvariant();

    public static bool IsValidUserName(string normalised) =>
        normalised.Length is >= UserNameMinLength and <= UserNameMaxLength
        && normalised.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-' or '_' or '@');

    public bool IsLockedOut(DateTime nowUtc) => LockoutEndUtc is { } end && end > nowUtc;
}
