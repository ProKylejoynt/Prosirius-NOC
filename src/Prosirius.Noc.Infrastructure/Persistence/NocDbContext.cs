using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Domain.Common;
using Prosirius.Noc.Domain.Dashboards;
using Prosirius.Noc.Domain.Hierarchy;
using Prosirius.Noc.Domain.Identity;
using Prosirius.Noc.Domain.Integrations;
using Prosirius.Noc.Domain.Monitoring;
using Prosirius.Noc.Domain.Operations;
using Prosirius.Noc.Domain.Settings;

namespace Prosirius.Noc.Infrastructure.Persistence;

/// <summary>
/// The operational database context. Customer-owned entities carry a global query filter bound to the caller's
/// <see cref="CustomerScope"/>; with no scope the filter matches nothing (fail closed).
/// </summary>
public sealed class NocDbContext(DbContextOptions<NocDbContext> options, ICustomerScopeAccessor scopeAccessor, TimeProvider clock)
    : DbContext(options), INocDbContext
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<UserRoleAssignment> UserRoleAssignments => Set<UserRoleAssignment>();
    public DbSet<UserCustomerAssignment> UserCustomerAssignments => Set<UserCustomerAssignment>();
    public DbSet<EntraGroupMapping> EntraGroupMappings => Set<EntraGroupMapping>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<LocalAccount> LocalAccounts => Set<LocalAccount>();
    public DbSet<IntegrationType> IntegrationTypes => Set<IntegrationType>();
    public DbSet<IntegrationInstance> IntegrationInstances => Set<IntegrationInstance>();
    public DbSet<CustomerIntegrationMapping> CustomerIntegrationMappings => Set<CustomerIntegrationMapping>();
    public DbSet<MonitoringRecord> MonitoringRecords => Set<MonitoringRecord>();
    public DbSet<Alarm> Alarms => Set<Alarm>();
    public DbSet<StateChange> StateChanges => Set<StateChange>();
    public DbSet<DiscoveryRun> DiscoveryRuns => Set<DiscoveryRun>();
    public DbSet<DiscoveryChange> DiscoveryChanges => Set<DiscoveryChange>();
    public DbSet<DashboardLayout> DashboardLayouts => Set<DashboardLayout>();
    public DbSet<DisplayPlaylist> DisplayPlaylists => Set<DisplayPlaylist>();
    public DbSet<BrandingSettings> Branding => Set<BrandingSettings>();
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();
    public DbSet<SecretEntry> Secrets => Set<SecretEntry>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<JobExecution> JobExecutions => Set<JobExecution>();
    public DbSet<SystemHealthSample> SystemHealthSamples => Set<SystemHealthSample>();
    public DbSet<ReportDefinition> ReportDefinitions => Set<ReportDefinition>();
    public DbSet<BackupDefinition> BackupDefinitions => Set<BackupDefinition>();
    public DbSet<UpdatePackageRecord> UpdatePackages => Set<UpdatePackageRecord>();

    // Evaluated by EF Core per query execution, so each request sees its own scope.
    internal bool ScopeIsUnrestricted => scopeAccessor.Current.IsUnrestricted;

    internal Guid[] ScopeCustomerIds => scopeAccessor.Current.CustomerIds;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NocDbContext).Assembly);

        modelBuilder.Entity<Customer>().HasQueryFilter(c => ScopeIsUnrestricted || ScopeCustomerIds.Contains(c.Id));
        modelBuilder.Entity<Site>().HasQueryFilter(e => ScopeIsUnrestricted || ScopeCustomerIds.Contains(e.CustomerId));
        modelBuilder.Entity<Room>().HasQueryFilter(e => ScopeIsUnrestricted || ScopeCustomerIds.Contains(e.CustomerId));
        modelBuilder.Entity<Device>().HasQueryFilter(e => ScopeIsUnrestricted || ScopeCustomerIds.Contains(e.CustomerId));
        modelBuilder.Entity<CustomerIntegrationMapping>().HasQueryFilter(e => ScopeIsUnrestricted || ScopeCustomerIds.Contains(e.CustomerId));
        modelBuilder.Entity<MonitoringRecord>().HasQueryFilter(e => ScopeIsUnrestricted || ScopeCustomerIds.Contains(e.CustomerId));
        modelBuilder.Entity<Alarm>().HasQueryFilter(e => ScopeIsUnrestricted || ScopeCustomerIds.Contains(e.CustomerId));
        modelBuilder.Entity<StateChange>().HasQueryFilter(e => ScopeIsUnrestricted || ScopeCustomerIds.Contains(e.CustomerId));
        modelBuilder.Entity<DiscoveryRun>().HasQueryFilter(e => ScopeIsUnrestricted || ScopeCustomerIds.Contains(e.CustomerId));
        modelBuilder.Entity<DiscoveryChange>().HasQueryFilter(e => ScopeIsUnrestricted || ScopeCustomerIds.Contains(e.CustomerId));
        modelBuilder.Entity<ReportDefinition>().HasQueryFilter(e => ScopeIsUnrestricted || ScopeCustomerIds.Contains(e.CustomerId));
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        StampAndGuard();
        return base.SaveChangesAsync(cancellationToken);
    }

    public override int SaveChanges()
    {
        StampAndGuard();
        return base.SaveChanges();
    }

    private void StampAndGuard()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var scope = scopeAccessor.Current;
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is Entity entity)
            {
                if (entry.State == EntityState.Added)
                {
                    entity.CreatedUtc = now;
                    entity.UpdatedUtc = now;
                }
                else if (entry.State == EntityState.Modified)
                {
                    entity.UpdatedUtc = now;
                    entry.Property(nameof(Entity.CreatedUtc)).IsModified = false;
                }
            }

            // Defence in depth: writes to customer-owned rows must fall inside the caller's scope.
            if (entry.Entity is ICustomerOwned owned && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted && !scope.Allows(owned.CustomerId))
            {
                throw new UnauthorizedAccessException("Write outside the caller's customer scope was blocked.");
            }

            if (entry.Entity is AuditEvent && entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException("Audit events are append-only.");
            }
        }
    }
}
