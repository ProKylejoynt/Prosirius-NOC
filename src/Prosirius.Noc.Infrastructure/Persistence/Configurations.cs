using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Prosirius.Noc.Domain.Dashboards;
using Prosirius.Noc.Domain.Hierarchy;
using Prosirius.Noc.Domain.Identity;
using Prosirius.Noc.Domain.Integrations;
using Prosirius.Noc.Domain.Monitoring;
using Prosirius.Noc.Domain.Operations;
using Prosirius.Noc.Domain.Settings;

namespace Prosirius.Noc.Infrastructure.Persistence;

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> b)
    {
        b.Property(x => x.Name).HasMaxLength(Customer.NameMaxLength).IsRequired();
        b.Property(x => x.Code).HasMaxLength(Customer.CodeMaxLength).IsRequired();
        b.Property(x => x.Notes).HasMaxLength(1000);
        b.Property(x => x.TimeZoneId).HasMaxLength(100).IsRequired();
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => x.Name);
        b.HasMany(x => x.Sites).WithOne(x => x.Customer).HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SiteConfiguration : IEntityTypeConfiguration<Site>
{
    public void Configure(EntityTypeBuilder<Site> b)
    {
        b.Property(x => x.Name).HasMaxLength(Site.NameMaxLength).IsRequired();
        b.Property(x => x.Address).HasMaxLength(500);
        b.Property(x => x.Notes).HasMaxLength(1000);
        b.HasIndex(x => new { x.CustomerId, x.Name }).IsUnique();
        b.HasMany(x => x.Rooms).WithOne(x => x.Site).HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class RoomConfiguration : IEntityTypeConfiguration<Room>
{
    public void Configure(EntityTypeBuilder<Room> b)
    {
        b.Property(x => x.Name).HasMaxLength(Room.NameMaxLength).IsRequired();
        b.Property(x => x.Floor).HasMaxLength(100);
        b.Property(x => x.Notes).HasMaxLength(1000);
        b.HasIndex(x => new { x.SiteId, x.Name }).IsUnique();
        b.HasIndex(x => x.CustomerId);
        b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Devices).WithOne(x => x.Room).HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DeviceConfiguration : IEntityTypeConfiguration<Device>
{
    public void Configure(EntityTypeBuilder<Device> b)
    {
        b.Property(x => x.Name).HasMaxLength(Device.NameMaxLength).IsRequired();
        b.Property(x => x.Manufacturer).HasMaxLength(100);
        b.Property(x => x.Model).HasMaxLength(100);
        b.Property(x => x.SerialNumber).HasMaxLength(100);
        b.Property(x => x.Category).HasMaxLength(100);
        b.Property(x => x.Notes).HasMaxLength(1000);
        b.HasIndex(x => x.CustomerId);
        b.HasIndex(x => x.SiteId);

        // Deliberately no unique index on serial number or name: records are never merged by those attributes.
        b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> b)
    {
        b.ToTable("Users");
        b.Property(x => x.ExternalObjectId).HasMaxLength(128).IsRequired();
        b.Property(x => x.TenantId).HasMaxLength(128);
        b.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
        b.Property(x => x.UserPrincipalName).HasMaxLength(256);
        b.HasIndex(x => x.ExternalObjectId).IsUnique();
        b.HasMany(x => x.RoleAssignments).WithOne().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.CustomerAssignments).WithOne().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class UserRoleAssignmentConfiguration : IEntityTypeConfiguration<UserRoleAssignment>
{
    public void Configure(EntityTypeBuilder<UserRoleAssignment> b) => b.HasIndex(x => new { x.UserId, x.Role }).IsUnique();
}

internal sealed class UserCustomerAssignmentConfiguration : IEntityTypeConfiguration<UserCustomerAssignment>
{
    public void Configure(EntityTypeBuilder<UserCustomerAssignment> b)
    {
        b.HasIndex(x => new { x.UserId, x.CustomerId }).IsUnique();
        b.HasIndex(x => x.CustomerId);
    }
}

internal sealed class EntraGroupMappingConfiguration : IEntityTypeConfiguration<EntraGroupMapping>
{
    public void Configure(EntityTypeBuilder<EntraGroupMapping> b)
    {
        b.Property(x => x.GroupObjectId).HasMaxLength(64).IsRequired();
        b.Property(x => x.Description).HasMaxLength(200);
        b.HasIndex(x => new { x.GroupObjectId, x.Role }).IsUnique();
    }
}

internal sealed class LocalAccountConfiguration : IEntityTypeConfiguration<LocalAccount>
{
    public void Configure(EntityTypeBuilder<LocalAccount> b)
    {
        b.Ignore(x => x.ExternalObjectId);
        b.Property(x => x.UserName).HasMaxLength(LocalAccount.UserNameMaxLength).IsRequired();
        b.Property(x => x.PasswordHash).HasMaxLength(200).IsRequired();
        b.Property(x => x.SecurityStamp).HasMaxLength(64).IsRequired().IsConcurrencyToken();
        b.HasIndex(x => x.UserName).IsUnique();
        b.HasIndex(x => x.UserId).IsUnique();
        b.HasOne<AppUser>().WithOne().HasForeignKey<LocalAccount>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> b) => b.HasIndex(x => new { x.Role, x.Permission }).IsUnique();
}

internal sealed class IntegrationTypeConfiguration : IEntityTypeConfiguration<IntegrationType>
{
    public void Configure(EntityTypeBuilder<IntegrationType> b)
    {
        b.Property(x => x.Key).HasMaxLength(64).IsRequired();
        b.Property(x => x.DisplayName).HasMaxLength(100).IsRequired();
        b.Property(x => x.EvidenceDocument).HasMaxLength(200).IsRequired();
        b.HasIndex(x => x.Key).IsUnique();
    }
}

internal sealed class IntegrationInstanceConfiguration : IEntityTypeConfiguration<IntegrationInstance>
{
    public void Configure(EntityTypeBuilder<IntegrationInstance> b)
    {
        b.Property(x => x.TypeKey).HasMaxLength(64).IsRequired();
        b.Property(x => x.Name).HasMaxLength(IntegrationInstance.NameMaxLength).IsRequired();
        b.Property(x => x.SettingsJson).HasMaxLength(8000).IsRequired();
        b.Property(x => x.LastErrorSummary).HasMaxLength(1000);
        b.HasIndex(x => new { x.TypeKey, x.Name }).IsUnique();
        b.HasOne<SecretEntry>().WithMany().HasForeignKey(x => x.CredentialSecretId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CustomerIntegrationMappingConfiguration : IEntityTypeConfiguration<CustomerIntegrationMapping>
{
    public void Configure(EntityTypeBuilder<CustomerIntegrationMapping> b)
    {
        b.Property(x => x.SourceTenantReference).HasMaxLength(256).IsRequired();
        b.Property(x => x.SourceTenantDisplayName).HasMaxLength(200);
        b.HasIndex(x => new { x.IntegrationInstanceId, x.SourceTenantReference }).IsUnique();
        b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<IntegrationInstance>().WithMany().HasForeignKey(x => x.IntegrationInstanceId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class MonitoringRecordConfiguration : IEntityTypeConfiguration<MonitoringRecord>
{
    public void Configure(EntityTypeBuilder<MonitoringRecord> b)
    {
        b.Ignore(x => x.Identity);
        b.Property(x => x.SourcePlatform).HasMaxLength(64).IsRequired();
        b.Property(x => x.SourceTenantId).HasMaxLength(SourceIdentity.MaxComponentLength).IsRequired();
        b.Property(x => x.SourceObjectId).HasMaxLength(SourceIdentity.MaxComponentLength).IsRequired();
        b.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
        b.Property(x => x.SourceStateText).HasMaxLength(200);
        b.Property(x => x.SourceLink).HasMaxLength(2000);
        b.Property(x => x.SourceObjectKind).HasMaxLength(32).IsRequired();
        b.Property(x => x.ParentSourceObjectId).HasMaxLength(SourceIdentity.MaxComponentLength);
        b.Property(x => x.AttributesJson).HasMaxLength(8000).IsRequired();

        // Stable source identity. Note there is no index on name/serial: cross-platform records stay separate.
        b.HasIndex(x => new { x.SourcePlatform, x.IntegrationInstanceId, x.SourceTenantId, x.SourceObjectId }).IsUnique();
        b.HasIndex(x => x.CustomerId);
        b.HasIndex(x => x.DeviceId);
        b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<IntegrationInstance>().WithMany().HasForeignKey(x => x.IntegrationInstanceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Device>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AlarmConfiguration : IEntityTypeConfiguration<Alarm>
{
    public void Configure(EntityTypeBuilder<Alarm> b)
    {
        b.Property(x => x.SourceAlarmId).HasMaxLength(256).IsRequired();
        b.Property(x => x.DeduplicationKey).HasMaxLength(1400).IsRequired();
        b.Property(x => x.SourceSeverity).HasMaxLength(100).IsRequired();
        b.Property(x => x.SeverityMappingEvidence).HasMaxLength(500).IsRequired();
        b.Property(x => x.Summary).HasMaxLength(1000).IsRequired();
        b.Property(x => x.ClearedReason).HasMaxLength(200);
        b.Property(x => x.AcknowledgedBy).HasMaxLength(200);
        b.HasIndex(x => x.DeduplicationKey).IsUnique();
        b.HasIndex(x => new { x.CustomerId, x.State, x.Severity });
        b.HasIndex(x => new { x.MonitoringRecordId, x.State });
        b.HasOne<MonitoringRecord>().WithMany().HasForeignKey(x => x.MonitoringRecordId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StateChangeConfiguration : IEntityTypeConfiguration<StateChange>
{
    public void Configure(EntityTypeBuilder<StateChange> b)
    {
        b.Property(x => x.SourceStateText).HasMaxLength(200);
        b.HasIndex(x => new { x.MonitoringRecordId, x.ChangedUtc });
        b.HasIndex(x => x.ChangedUtc);
        b.HasOne<MonitoringRecord>().WithMany().HasForeignKey(x => x.MonitoringRecordId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class DiscoveryRunConfiguration : IEntityTypeConfiguration<DiscoveryRun>
{
    public void Configure(EntityTypeBuilder<DiscoveryRun> b)
    {
        b.Property(x => x.SourceTenantId).HasMaxLength(SourceIdentity.MaxComponentLength).IsRequired();
        b.Property(x => x.ErrorSummary).HasMaxLength(1000);
        b.HasIndex(x => new { x.CustomerIntegrationMappingId, x.Status });
        b.HasOne<CustomerIntegrationMapping>().WithMany().HasForeignKey(x => x.CustomerIntegrationMappingId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<IntegrationInstance>().WithMany().HasForeignKey(x => x.IntegrationInstanceId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DiscoveryChangeConfiguration : IEntityTypeConfiguration<DiscoveryChange>
{
    public void Configure(EntityTypeBuilder<DiscoveryChange> b)
    {
        b.Property(x => x.SourceObjectId).HasMaxLength(SourceIdentity.MaxComponentLength).IsRequired();
        b.Property(x => x.SourceObjectKind).HasMaxLength(32).IsRequired();
        b.Property(x => x.ParentSourceObjectId).HasMaxLength(SourceIdentity.MaxComponentLength);
        b.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
        b.Property(x => x.PreviousDisplayName).HasMaxLength(200);
        b.Property(x => x.ProposedAttributesJson).HasMaxLength(8000).IsRequired();
        b.Property(x => x.PreviousAttributesJson).HasMaxLength(8000);
        b.HasIndex(x => x.DiscoveryRunId);
        b.HasOne<DiscoveryRun>().WithMany().HasForeignKey(x => x.DiscoveryRunId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class DashboardLayoutConfiguration : IEntityTypeConfiguration<DashboardLayout>
{
    public void Configure(EntityTypeBuilder<DashboardLayout> b)
    {
        b.Ignore(x => x.Widgets);
        b.Property(x => x.WidgetsJson).HasMaxLength(8000).IsRequired();
        b.HasIndex(x => new { x.UserId, x.Kind }).IsUnique();
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class DisplayPlaylistConfiguration : IEntityTypeConfiguration<DisplayPlaylist>
{
    public void Configure(EntityTypeBuilder<DisplayPlaylist> b)
    {
        b.Ignore(x => x.Views);
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        b.Property(x => x.ViewsCsv).HasMaxLength(500).IsRequired();
    }
}

internal sealed class BrandingConfiguration : IEntityTypeConfiguration<BrandingSettings>
{
    public void Configure(EntityTypeBuilder<BrandingSettings> b)
    {
        b.ToTable("Branding");
        b.Property(x => x.ProductName).HasMaxLength(60).IsRequired();
        b.Property(x => x.OrganisationName).HasMaxLength(100).IsRequired();
        b.Property(x => x.PrimaryColour).HasMaxLength(7).IsRequired();
        b.Property(x => x.AccentColour).HasMaxLength(7).IsRequired();
    }
}

internal sealed class AppSettingConfiguration : IEntityTypeConfiguration<AppSetting>
{
    public void Configure(EntityTypeBuilder<AppSetting> b)
    {
        b.Property(x => x.Key).HasMaxLength(100).IsRequired();
        b.Property(x => x.Value).HasMaxLength(2000).IsRequired();
        b.HasIndex(x => x.Key).IsUnique();
    }
}

internal sealed class SecretEntryConfiguration : IEntityTypeConfiguration<SecretEntry>
{
    public void Configure(EntityTypeBuilder<SecretEntry> b)
    {
        b.ToTable("Secrets");
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        b.Property(x => x.Purpose).HasMaxLength(200).IsRequired();
        b.Property(x => x.ProtectedValue).IsRequired();
        b.HasIndex(x => x.Name).IsUnique();
    }
}

internal sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEvent>
{
    public void Configure(EntityTypeBuilder<AuditEvent> b)
    {
        b.Property(x => x.ActorDisplayName).HasMaxLength(200).IsRequired();
        b.Property(x => x.Category).HasMaxLength(50).IsRequired();
        b.Property(x => x.Action).HasMaxLength(100).IsRequired();
        b.Property(x => x.TargetType).HasMaxLength(100);
        b.Property(x => x.TargetId).HasMaxLength(100);
        b.Property(x => x.CorrelationId).HasMaxLength(100);
        b.Property(x => x.RemoteAddress).HasMaxLength(64);
        b.Property(x => x.DetailsJson).HasMaxLength(8000);
        b.HasIndex(x => x.TimestampUtc);
        b.HasIndex(x => new { x.Category, x.TimestampUtc });
    }
}

internal sealed class JobExecutionConfiguration : IEntityTypeConfiguration<JobExecution>
{
    public void Configure(EntityTypeBuilder<JobExecution> b)
    {
        b.Property(x => x.JobName).HasMaxLength(100).IsRequired();
        b.Property(x => x.ErrorSummary).HasMaxLength(1000);
        b.HasIndex(x => new { x.JobName, x.StartedUtc });
    }
}

internal sealed class ReportDefinitionConfiguration : IEntityTypeConfiguration<ReportDefinition>
{
    public void Configure(EntityTypeBuilder<ReportDefinition> b)
    {
        b.Property(x => x.Name).HasMaxLength(200).IsRequired();
        b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class BackupDefinitionConfiguration : IEntityTypeConfiguration<BackupDefinition>
{
    public void Configure(EntityTypeBuilder<BackupDefinition> b)
    {
        b.Property(x => x.Name).HasMaxLength(200).IsRequired();
        b.Property(x => x.DestinationType).HasMaxLength(64).IsRequired();
    }
}

internal sealed class UpdatePackageConfiguration : IEntityTypeConfiguration<UpdatePackageRecord>
{
    public void Configure(EntityTypeBuilder<UpdatePackageRecord> b)
    {
        b.ToTable("UpdatePackages");
        b.Property(x => x.FileName).HasMaxLength(260).IsRequired();
        b.Property(x => x.Sha256).HasMaxLength(64).IsRequired();
        b.Property(x => x.Status).HasMaxLength(50).IsRequired();
    }
}
