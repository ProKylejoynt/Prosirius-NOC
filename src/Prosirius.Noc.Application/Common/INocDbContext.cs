using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Domain.Dashboards;
using Prosirius.Noc.Domain.Hierarchy;
using Prosirius.Noc.Domain.Identity;
using Prosirius.Noc.Domain.Integrations;
using Prosirius.Noc.Domain.Monitoring;
using Prosirius.Noc.Domain.Operations;
using Prosirius.Noc.Domain.Settings;

namespace Prosirius.Noc.Application.Common;

/// <summary>
/// Persistence boundary used by application services. Customer-owned sets are filtered by the caller's
/// customer scope inside the implementation, so services cannot forget to apply it.
/// </summary>
public interface INocDbContext
{
    DbSet<Customer> Customers { get; }
    DbSet<Site> Sites { get; }
    DbSet<Room> Rooms { get; }
    DbSet<Device> Devices { get; }
    DbSet<AppUser> Users { get; }
    DbSet<UserRoleAssignment> UserRoleAssignments { get; }
    DbSet<UserCustomerAssignment> UserCustomerAssignments { get; }
    DbSet<EntraGroupMapping> EntraGroupMappings { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<LocalAccount> LocalAccounts { get; }
    DbSet<IntegrationType> IntegrationTypes { get; }
    DbSet<IntegrationInstance> IntegrationInstances { get; }
    DbSet<CustomerIntegrationMapping> CustomerIntegrationMappings { get; }
    DbSet<MonitoringRecord> MonitoringRecords { get; }
    DbSet<Alarm> Alarms { get; }
    DbSet<StateChange> StateChanges { get; }
    DbSet<DiscoveryRun> DiscoveryRuns { get; }
    DbSet<DiscoveryChange> DiscoveryChanges { get; }
    DbSet<DashboardLayout> DashboardLayouts { get; }
    DbSet<DisplayPlaylist> DisplayPlaylists { get; }
    DbSet<BrandingSettings> Branding { get; }
    DbSet<AppSetting> AppSettings { get; }
    DbSet<SecretEntry> Secrets { get; }
    DbSet<AuditEvent> AuditEvents { get; }
    DbSet<JobExecution> JobExecutions { get; }
    DbSet<SystemHealthSample> SystemHealthSamples { get; }
    DbSet<ReportDefinition> ReportDefinitions { get; }
    DbSet<BackupDefinition> BackupDefinitions { get; }
    DbSet<UpdatePackageRecord> UpdatePackages { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Encrypts and decrypts secrets with a Windows-compatible protected key ring.</summary>
public interface ISecretProtector
{
    string Protect(string plaintext);

    string Unprotect(string protectedValue);
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed record PageRequest(int Page = 1, int PageSize = 50)
{
    public const int MaxPageSize = 200;

    public int SafePage => Math.Max(1, Page);

    public int SafePageSize => Math.Clamp(PageSize, 1, MaxPageSize);

    public int Skip => (SafePage - 1) * SafePageSize;
}

public static class QueryableExtensions
{
    public static async Task<PagedResult<T>> ToPagedAsync<T>(this IQueryable<T> query, PageRequest page, CancellationToken cancellationToken)
    {
        var total = await query.CountAsync(cancellationToken);
        var items = await query.Skip(page.Skip).Take(page.SafePageSize).ToListAsync(cancellationToken);
        return new PagedResult<T>(items, page.SafePage, page.SafePageSize, total);
    }
}
