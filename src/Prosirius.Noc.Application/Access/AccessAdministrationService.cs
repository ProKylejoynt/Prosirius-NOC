using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Domain.Common;
using Prosirius.Noc.Domain.Identity;
using Prosirius.Noc.Domain.Operations;

namespace Prosirius.Noc.Application.Access;

public sealed record UserSummaryDto(Guid Id, string DisplayName, string? UserPrincipalName, bool IsDisabled, bool AllCustomersAccess, DateTime? LastLoginUtc, IReadOnlyList<string> Roles, int CustomerCount);
public sealed record AssignedCustomerDto(Guid CustomerId, string? Name, bool VisibleToYou);
public sealed record UserDetailDto(Guid Id, string DisplayName, string? UserPrincipalName, bool IsDisabled, bool AllCustomersAccess, DateTime? LastLoginUtc, IReadOnlyList<string> Roles, IReadOnlyList<AssignedCustomerDto> Customers);
public sealed record GroupMappingDto(Guid Id, string GroupObjectId, string Role, string? Description, bool IsBootstrap);
public sealed record GroupMappingRequest(string GroupObjectId, string Role, string? Description);
public sealed record RolePermissionsDto(string Role, string DisplayName, IReadOnlyList<string> Permissions, IReadOnlyList<string> AssignablePermissions);
public sealed record MeDto(Guid? UserId, string DisplayName, IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions, bool AllCustomers, int AssignedCustomerCount, string? AuthenticationMethod = null, bool MustChangePassword = false);

/// <summary>
/// Administration of fixed-role assignments, Entra group mappings, customer assignments and the permission matrix.
/// Users cannot change their own roles, scope or account state (prevents self-escalation and lock-out).
/// </summary>
public sealed class AccessAdministrationService(INocDbContext db, ICurrentAccess access, IAuditWriter audit)
{
    public static MeDto Describe(AccessContext context) => new(
        context.UserId,
        context.DisplayName,
        context.Roles.Select(r => r.ToString()).OrderBy(r => r).ToList(),
        context.Permissions.Select(p => p.ToString()).OrderBy(p => p).ToList(),
        context.Scope.IsUnrestricted,
        context.Scope.CustomerIds.Length);

    public async Task<PagedResult<UserSummaryDto>> ListUsersAsync(PageRequest page, CancellationToken ct)
    {
        var result = await db.Users.AsNoTracking().OrderBy(u => u.DisplayName)
            .Select(u => new
            {
                u.Id,
                u.DisplayName,
                u.UserPrincipalName,
                u.IsDisabled,
                u.AllCustomersAccess,
                u.LastLoginUtc,
                Roles = u.RoleAssignments.Select(r => r.Role).ToList(),
                Customers = u.CustomerAssignments.Count,
            })
            .ToPagedAsync(page, ct);
        return new PagedResult<UserSummaryDto>(
            result.Items.Select(u => new UserSummaryDto(u.Id, u.DisplayName, u.UserPrincipalName, u.IsDisabled, u.AllCustomersAccess, u.LastLoginUtc, u.Roles.Select(r => r.ToString()).ToList(), u.Customers)).ToList(),
            result.Page, result.PageSize, result.TotalCount);
    }

    public async Task<UserDetailDto> GetUserAsync(Guid id, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().Include(u => u.RoleAssignments).Include(u => u.CustomerAssignments)
            .SingleOrDefaultAsync(u => u.Id == id, ct) ?? throw new NotFoundException();
        var assignedIds = user.CustomerAssignments.Select(a => a.CustomerId).ToArray();

        // Names come through the scoped customer set, so customers outside the administrator's scope are not disclosed.
        var visible = await db.Customers.AsNoTracking().Where(c => assignedIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        return new UserDetailDto(
            user.Id, user.DisplayName, user.UserPrincipalName, user.IsDisabled, user.AllCustomersAccess, user.LastLoginUtc,
            user.RoleAssignments.Select(r => r.Role.ToString()).OrderBy(r => r).ToList(),
            assignedIds.Select(cid => new AssignedCustomerDto(cid, visible.GetValueOrDefault(cid), visible.ContainsKey(cid))).ToList());
    }

    public async Task<UserDetailDto> SetRolesAsync(Guid userId, IReadOnlyList<string> roleNames, CancellationToken ct)
    {
        EnsureNotSelf(userId);
        var roles = ParseRoles(roleNames);
        var user = await db.Users.Include(u => u.RoleAssignments).SingleOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException();
        var before = user.RoleAssignments.Select(r => r.Role.ToString()).OrderBy(r => r).ToList();
        db.UserRoleAssignments.RemoveRange(user.RoleAssignments.Where(r => !roles.Contains(r.Role)));
        foreach (var role in roles.Where(r => user.RoleAssignments.All(a => a.Role != r)))
        {
            db.UserRoleAssignments.Add(new UserRoleAssignment { UserId = userId, Role = role });
        }

        audit.Stage(new AuditEntry(AuditCategories.Access, "user.roles.set", AuditOutcome.Success, "User", userId.ToString(), null, new { before, after = roles.Select(r => r.ToString()).OrderBy(r => r) }));
        await db.SaveChangesAsync(ct);
        return await GetUserAsync(userId, ct);
    }

    public async Task<UserDetailDto> SetCustomersAsync(Guid userId, IReadOnlyList<Guid> customerIds, CancellationToken ct)
    {
        EnsureNotSelf(userId);
        var requested = customerIds.Distinct().ToArray();
        var visible = await db.Customers.AsNoTracking().Where(c => requested.Contains(c.Id)).Select(c => c.Id).ToListAsync(ct);
        if (visible.Count != requested.Length)
        {
            // An administrator can only grant customers they can see themselves.
            throw new DomainValidationException("customerIds", "One or more customers do not exist or are outside your scope.");
        }

        var user = await db.Users.Include(u => u.CustomerAssignments).SingleOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException();
        var actorScope = access.Current.Scope;

        // Only touch assignments the administrator can see; assignments outside their scope are preserved.
        var manageable = user.CustomerAssignments.Where(a => actorScope.Allows(a.CustomerId)).ToList();
        var before = manageable.Select(a => a.CustomerId).ToList();
        db.UserCustomerAssignments.RemoveRange(manageable.Where(a => !requested.Contains(a.CustomerId)));
        foreach (var cid in requested.Where(cid => user.CustomerAssignments.All(a => a.CustomerId != cid)))
        {
            db.UserCustomerAssignments.Add(new UserCustomerAssignment { UserId = userId, CustomerId = cid });
        }

        audit.Stage(new AuditEntry(AuditCategories.Access, "user.customers.set", AuditOutcome.Success, "User", userId.ToString(), null, new { before, after = requested }));
        await db.SaveChangesAsync(ct);
        return await GetUserAsync(userId, ct);
    }

    public async Task<UserDetailDto> SetAccountAsync(Guid userId, bool allCustomersAccess, bool isDisabled, CancellationToken ct)
    {
        EnsureNotSelf(userId);
        if (allCustomersAccess && !access.Current.Scope.IsUnrestricted)
        {
            throw new DomainValidationException("allCustomersAccess", "Only an administrator who already has all-customers access can grant it.");
        }

        var user = await db.Users.Include(u => u.RoleAssignments).SingleOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException();
        if (allCustomersAccess && user.RoleAssignments.Count > 0 && user.RoleAssignments.All(r => r.Role == FixedRole.CustomerUser))
        {
            throw new DomainValidationException("allCustomersAccess", "Customer users can never receive all-customers access.");
        }

        var before = new { user.AllCustomersAccess, user.IsDisabled };
        user.AllCustomersAccess = allCustomersAccess;
        user.IsDisabled = isDisabled;
        audit.Stage(new AuditEntry(AuditCategories.Access, "user.account.set", AuditOutcome.Success, "User", userId.ToString(), null, new { before, after = new { allCustomersAccess, isDisabled } }));
        await db.SaveChangesAsync(ct);
        return await GetUserAsync(userId, ct);
    }

    public async Task<IReadOnlyList<GroupMappingDto>> ListGroupMappingsAsync(CancellationToken ct) =>
        await db.EntraGroupMappings.AsNoTracking().OrderBy(m => m.Role).ThenBy(m => m.GroupObjectId)
            .Select(m => new GroupMappingDto(m.Id, m.GroupObjectId, m.Role.ToString(), m.Description, m.IsBootstrap))
            .ToListAsync(ct);

    public async Task<GroupMappingDto> CreateGroupMappingAsync(GroupMappingRequest request, CancellationToken ct)
    {
        var groupId = (request.GroupObjectId ?? string.Empty).Trim().ToLowerInvariant();
        new Validate()
            .That(Guid.TryParse(groupId, out _), "groupObjectId", "Enter the Entra group object id (a GUID).")
            .That(Enum.TryParse<FixedRole>(request.Role, out _), "role", "Unknown role.")
            .MaxLength("description", request.Description, 200)
            .ThrowIfInvalid();
        var role = Enum.Parse<FixedRole>(request.Role);
        if (await db.EntraGroupMappings.AnyAsync(m => m.GroupObjectId == groupId && m.Role == role, ct))
        {
            throw new ConflictException("That group is already mapped to that role.");
        }

        var mapping = new EntraGroupMapping { GroupObjectId = groupId, Role = role, Description = Validate.Optional(request.Description) };
        db.EntraGroupMappings.Add(mapping);
        audit.Stage(new AuditEntry(AuditCategories.Access, "group-mapping.create", AuditOutcome.Success, "EntraGroupMapping", mapping.Id.ToString(), null, new { groupId, role = role.ToString() }));
        await db.SaveChangesAsync(ct);
        return new GroupMappingDto(mapping.Id, mapping.GroupObjectId, mapping.Role.ToString(), mapping.Description, false);
    }

    public async Task DeleteGroupMappingAsync(Guid id, CancellationToken ct)
    {
        var mapping = await db.EntraGroupMappings.SingleOrDefaultAsync(m => m.Id == id, ct) ?? throw new NotFoundException();
        if (mapping.IsBootstrap)
        {
            throw new ConflictException("Bootstrap mappings come from configuration; remove them there.");
        }

        db.EntraGroupMappings.Remove(mapping);
        audit.Stage(new AuditEntry(AuditCategories.Access, "group-mapping.delete", AuditOutcome.Success, "EntraGroupMapping", id.ToString(), null, new { mapping.GroupObjectId, role = mapping.Role.ToString() }));
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<RolePermissionsDto>> GetMatrixAsync(CancellationToken ct)
    {
        var grants = await db.RolePermissions.AsNoTracking().ToListAsync(ct);
        return RoleCatalog.All.Select(role => new RolePermissionsDto(
            role.ToString(),
            RoleCatalog.DisplayName(role),
            grants.Where(g => g.Role == role && RoleCatalog.IsAssignable(role, g.Permission)).Select(g => g.Permission.ToString()).OrderBy(p => p).ToList(),
            Enum.GetValues<Permission>().Where(p => RoleCatalog.IsAssignable(role, p)).Select(p => p.ToString()).ToList())).ToList();
    }

    public async Task<IReadOnlyList<RolePermissionsDto>> SetRolePermissionsAsync(string roleName, IReadOnlyList<string> permissionNames, CancellationToken ct)
    {
        if (!Enum.TryParse<FixedRole>(roleName, out var role))
        {
            throw new NotFoundException();
        }

        var permissions = new HashSet<Permission>();
        foreach (var name in permissionNames)
        {
            if (!Enum.TryParse<Permission>(name, out var p) || !Enum.IsDefined(p))
            {
                throw new DomainValidationException("permissions", $"Unknown permission '{name}'.");
            }

            if (!RoleCatalog.IsAssignable(role, p))
            {
                throw new DomainValidationException("permissions", $"'{name}' can never be granted to {RoleCatalog.DisplayName(role)}.");
            }

            permissions.Add(p);
        }

        if (role == FixedRole.SystemAdministrator && !permissions.Contains(Permission.RolePermissionsManage))
        {
            throw new DomainValidationException("permissions", "System Administrator must keep RolePermissionsManage to avoid lock-out.");
        }

        var existing = await db.RolePermissions.Where(rp => rp.Role == role).ToListAsync(ct);
        var before = existing.Select(e => e.Permission.ToString()).OrderBy(p => p).ToList();
        db.RolePermissions.RemoveRange(existing.Where(e => !permissions.Contains(e.Permission)));
        foreach (var p in permissions.Where(p => existing.All(e => e.Permission != p)))
        {
            db.RolePermissions.Add(new RolePermission { Role = role, Permission = p });
        }

        var privilegedAdded = permissions.Where(RoleCatalog.Privileged.Contains).Except(existing.Select(e => e.Permission)).Select(p => p.ToString()).ToList();
        audit.Stage(new AuditEntry(AuditCategories.Access, "role-permissions.set", AuditOutcome.Success, "Role", role.ToString(), null, new { before, after = permissions.Select(p => p.ToString()).OrderBy(p => p), privilegedAdded }));
        await db.SaveChangesAsync(ct);
        return await GetMatrixAsync(ct);
    }

    private void EnsureNotSelf(Guid userId)
    {
        if (access.Current.UserId == userId)
        {
            throw new DomainValidationException("userId", "You cannot change your own roles, customer scope or account state.");
        }
    }

    private static HashSet<FixedRole> ParseRoles(IReadOnlyList<string> names)
    {
        var roles = new HashSet<FixedRole>();
        foreach (var name in names)
        {
            if (!Enum.TryParse<FixedRole>(name, out var role) || !Enum.IsDefined(role))
            {
                throw new DomainValidationException("roles", $"Unknown role '{name}'. Only the six fixed roles exist.");
            }

            roles.Add(role);
        }

        return roles;
    }
}
