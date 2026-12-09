namespace Prosirius.Noc.Domain.Identity;

/// <summary>The six fixed application roles. Custom roles are intentionally not supported.</summary>
public enum FixedRole
{
    SystemAdministrator = 1,
    NocManager = 2,
    SeniorNocEngineer = 3,
    NocEngineer = 4,
    ReadOnlyUser = 5,
    CustomerUser = 6,
}

/// <summary>Application permissions. Role grants are stored as RolePermission rows.</summary>
public enum Permission
{
    DashboardView = 1,
    HierarchyView = 2,
    HierarchyManage = 3,
    CustomerCreate = 4,
    UsersManage = 5,
    RolePermissionsManage = 6,
    IntegrationsView = 7,
    IntegrationsManage = 8,
    SecretsManage = 9,
    SettingsManage = 10,
    AuditView = 11,
    DataExport = 12,
    RemoteActionsExecute = 13,
    TicketsCreate = 14,
    ReportsView = 15,
    ReportsGenerate = 16,
    BackupsManage = 17,
    UpdatesManage = 18,
    SystemHealthView = 19,
}

public static class RoleCatalog
{
    public static readonly IReadOnlyList<FixedRole> All = Enum.GetValues<FixedRole>();

    public static string DisplayName(FixedRole role) => role switch
    {
        FixedRole.SystemAdministrator => "System Administrator",
        FixedRole.NocManager => "NOC Manager",
        FixedRole.SeniorNocEngineer => "Senior NOC Engineer",
        FixedRole.NocEngineer => "NOC Engineer",
        FixedRole.ReadOnlyUser => "Read-Only User",
        FixedRole.CustomerUser => "Customer User",
        _ => throw new ArgumentOutOfRangeException(nameof(role)),
    };

    /// <summary>
    /// Permissions that the seeded defaults never grant. An administrator must enable them explicitly
    /// after the permission matrix is approved (Phase 1 approval gate).
    /// </summary>
    public static readonly IReadOnlySet<Permission> Privileged = new HashSet<Permission>
    {
        Permission.IntegrationsManage,
        Permission.SecretsManage,
        Permission.RemoteActionsExecute,
        Permission.TicketsCreate,
        Permission.BackupsManage,
        Permission.UpdatesManage,
    };

    /// <summary>
    /// The only permissions the Customer User role can ever hold, whatever the stored matrix says.
    /// Customer User is reserved for future external access and only sees its assigned customer.
    /// </summary>
    public static readonly IReadOnlySet<Permission> CustomerUserAllowed = new HashSet<Permission>
    {
        Permission.DashboardView,
        Permission.HierarchyView,
        Permission.ReportsView,
    };

    /// <summary>Conservative seed matrix; documented in docs/security/permission-matrix.md (approved 2026-12-08).</summary>
    public static IReadOnlyDictionary<FixedRole, Permission[]> ConservativeDefaults { get; } = new Dictionary<FixedRole, Permission[]>
    {
        [FixedRole.SystemAdministrator] =
        [
            Permission.DashboardView, Permission.HierarchyView, Permission.HierarchyManage, Permission.CustomerCreate,
            Permission.UsersManage, Permission.RolePermissionsManage, Permission.IntegrationsView,
            Permission.SettingsManage, Permission.AuditView, Permission.SystemHealthView, Permission.ReportsView,
        ],
        [FixedRole.NocManager] =
        [
            Permission.DashboardView, Permission.HierarchyView, Permission.HierarchyManage, Permission.IntegrationsView,
            Permission.AuditView, Permission.SystemHealthView, Permission.ReportsView, Permission.DataExport,
        ],
        [FixedRole.SeniorNocEngineer] =
        [
            Permission.DashboardView, Permission.HierarchyView, Permission.IntegrationsView, Permission.SystemHealthView,
            Permission.ReportsView,
        ],
        [FixedRole.NocEngineer] =
        [
            Permission.DashboardView, Permission.HierarchyView, Permission.IntegrationsView,
        ],
        [FixedRole.ReadOnlyUser] =
        [
            Permission.DashboardView, Permission.HierarchyView,
        ],
        [FixedRole.CustomerUser] =
        [
            Permission.DashboardView, Permission.HierarchyView,
        ],
    };

    /// <summary>True when the role may hold the permission at all (hard limit independent of stored grants).</summary>
    public static bool IsAssignable(FixedRole role, Permission permission) =>
        role != FixedRole.CustomerUser || CustomerUserAllowed.Contains(permission);
}
