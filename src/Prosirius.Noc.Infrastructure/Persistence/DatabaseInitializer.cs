using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Domain.Dashboards;
using Prosirius.Noc.Domain.Identity;
using Prosirius.Noc.Domain.Integrations;
using Prosirius.Noc.Domain.Monitoring;
using Prosirius.Noc.Domain.Operations;
using Prosirius.Noc.Domain.Settings;

namespace Prosirius.Noc.Infrastructure.Persistence;

/// <summary>A non-secret bootstrap mapping from an Entra group to a fixed role, supplied through configuration.</summary>
public sealed record BootstrapGroupMapping(string GroupObjectId, FixedRole Role, string? Description);

/// <summary>
/// Applies migrations (when configured) and seeds only safe reference data: the fixed-role permission matrix
/// (first run only), connector-type catalog rows, default branding, default polling and the default playlist.
/// It never seeds customers, devices, monitoring values or credentials.
/// </summary>
public sealed class DatabaseInitializer(NocDbContext db, IConnectorCatalog catalog, ICustomerScopeAccessor scope, ILogger<DatabaseInitializer> logger)
{
    public async Task InitializeAsync(bool applyMigrations, IReadOnlyList<BootstrapGroupMapping> bootstrapMappings, CancellationToken ct)
    {
        using var _ = scope.BeginSystemScope("database initialisation");
        if (applyMigrations)
        {
            await db.Database.MigrateAsync(ct);
        }

        await SeedAsync(bootstrapMappings, ct);
    }

    public async Task SeedAsync(IReadOnlyList<BootstrapGroupMapping> bootstrapMappings, CancellationToken ct)
    {
        if (!await db.RolePermissions.AnyAsync(ct))
        {
            foreach (var (role, permissions) in RoleCatalog.ConservativeDefaults)
            {
                foreach (var permission in permissions.Distinct())
                {
                    db.RolePermissions.Add(new RolePermission { Role = role, Permission = permission });
                }
            }

            AddSystemAudit("role-permissions.seed", new { matrix = "conservative-defaults" });
            logger.LogInformation("Seeded the approved fixed-role permission matrix defaults.");
        }

        foreach (var manifest in catalog.Manifests)
        {
            var row = await db.IntegrationTypes.SingleOrDefaultAsync(t => t.Key == manifest.TypeKey, ct);
            if (row is null)
            {
                row = new IntegrationType { Key = manifest.TypeKey };
                db.IntegrationTypes.Add(row);
            }

            row.DisplayName = manifest.DisplayName;
            row.Kind = manifest.Kind;
            row.ImplementationStatus = manifest.ImplementationStatus;
            row.EvidenceDocument = manifest.EvidenceDocument;
        }

        if (!await db.Branding.AnyAsync(ct))
        {
            db.Branding.Add(new BrandingSettings());
        }

        if (!await db.AppSettings.AnyAsync(s => s.Key == AppSettingKeys.DefaultPollingIntervalSeconds, ct))
        {
            db.AppSettings.Add(new AppSetting { Key = AppSettingKeys.DefaultPollingIntervalSeconds, Value = PollingIntervalResolver.DefaultSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }

        if (!await db.DisplayPlaylists.AnyAsync(ct))
        {
            db.DisplayPlaylists.Add(new DisplayPlaylist { Name = "Default NOC rotation", IntervalSeconds = 30, Views = DisplayPlaylist.DefaultViews, IsDefault = true });
        }

        foreach (var mapping in bootstrapMappings)
        {
            var groupId = mapping.GroupObjectId.Trim().ToLowerInvariant();
            if (!Guid.TryParse(groupId, out _) && !groupId.StartsWith("dev-", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Bootstrap group mapping '{mapping.GroupObjectId}' is not a valid Entra group object id.");
            }

            if (!await db.EntraGroupMappings.AnyAsync(m => m.GroupObjectId == groupId && m.Role == mapping.Role, ct))
            {
                db.EntraGroupMappings.Add(new EntraGroupMapping { GroupObjectId = groupId, Role = mapping.Role, Description = mapping.Description ?? "Bootstrap (configuration)", IsBootstrap = true });
                AddSystemAudit("group-mapping.bootstrap", new { groupId, role = mapping.Role.ToString() });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private void AddSystemAudit(string action, object details) =>
        db.AuditEvents.Add(new AuditEvent
        {
            TimestampUtc = DateTime.UtcNow,
            ActorDisplayName = "system",
            Category = AuditCategories.System,
            Action = action,
            Outcome = AuditOutcome.Success,
            DetailsJson = System.Text.Json.JsonSerializer.Serialize(details),
        });
}
