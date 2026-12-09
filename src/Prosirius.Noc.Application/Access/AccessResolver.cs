using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Domain.Identity;

namespace Prosirius.Noc.Application.Access;

/// <summary>
/// Combines Entra group mappings with application-level fixed-role and customer assignments to produce the
/// caller's effective roles, permissions and customer scope. Only identity tables (never customer-owned
/// tables) are read here, so resolution cannot recurse into the customer scope filter.
/// </summary>
public sealed class AccessResolver(INocDbContext db)
{
    public async Task<AccessContext> ResolveAsync(ExternalIdentity identity, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .Include(u => u.RoleAssignments)
            .Include(u => u.CustomerAssignments)
            .SingleOrDefaultAsync(u => u.ExternalObjectId == identity.ObjectId, cancellationToken);

        if (user is null || user.IsDisabled)
        {
            // Authenticated but unknown or disabled: no roles, no permissions, no customers.
            return new AccessContext(user?.Id, identity.DisplayName, true, new HashSet<FixedRole>(), new HashSet<Permission>(), CustomerScope.None);
        }

        var groupIds = identity.GroupObjectIds.Select(g => g.ToLowerInvariant()).ToArray();
        var groupRoles = await db.EntraGroupMappings.AsNoTracking()
            .Where(m => groupIds.Contains(m.GroupObjectId))
            .Select(m => m.Role)
            .ToListAsync(cancellationToken);

        var roles = groupRoles.Concat(user.RoleAssignments.Select(r => r.Role)).ToHashSet();
        var grants = await db.RolePermissions.AsNoTracking()
            .Where(rp => roles.Contains(rp.Role))
            .Select(rp => new { rp.Role, rp.Permission })
            .ToListAsync(cancellationToken);

        var permissions = grants
            .Where(g => RoleCatalog.IsAssignable(g.Role, g.Permission))
            .Select(g => g.Permission)
            .ToHashSet();

        return new AccessContext(user.Id, user.DisplayName, true, roles, permissions, ResolveScope(user, roles));
    }

    public static CustomerScope ResolveScope(AppUser user, IReadOnlySet<FixedRole> roles)
    {
        if (roles.Count == 0)
        {
            return CustomerScope.None;
        }

        var onlyCustomerUser = roles.All(r => r == FixedRole.CustomerUser);
        if (user.AllCustomersAccess && !onlyCustomerUser)
        {
            return CustomerScope.AllCustomers("explicit all-customers grant");
        }

        return CustomerScope.Restricted(user.CustomerAssignments.Select(a => a.CustomerId));
    }
}

/// <summary>Creates or refreshes the application user after a successful sign-in.</summary>
public sealed class UserProvisioningService(INocDbContext db, TimeProvider clock)
{
    public const int DisplayNameMaxLength = 200;

    public async Task<AppUser> UpsertOnSignInAsync(ExternalIdentity identity, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(identity.ObjectId) || identity.ObjectId.Length > 128)
        {
            throw new InvalidOperationException("The identity provider did not supply a usable object id.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var user = await db.Users.SingleOrDefaultAsync(u => u.ExternalObjectId == identity.ObjectId, cancellationToken);
        if (user is null)
        {
            user = new AppUser { ExternalObjectId = identity.ObjectId };
            db.Users.Add(user);
        }

        user.TenantId = identity.TenantId;
        user.DisplayName = Clip(identity.DisplayName, DisplayNameMaxLength);
        user.UserPrincipalName = identity.UserPrincipalName is null ? null : Clip(identity.UserPrincipalName, 256);
        user.LastLoginUtc = now;
        await db.SaveChangesAsync(cancellationToken);
        return user;
    }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];
}
