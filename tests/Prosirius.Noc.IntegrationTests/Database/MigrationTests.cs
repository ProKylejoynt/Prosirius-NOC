using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Prosirius.Noc.Domain.Hierarchy;
using Prosirius.Noc.Domain.Identity;
using Prosirius.Noc.Domain.Integrations;
using Prosirius.Noc.Domain.Monitoring;
using Prosirius.Noc.Infrastructure;
using Prosirius.Noc.Infrastructure.Access;
using Prosirius.Noc.Infrastructure.Connectors;
using Prosirius.Noc.Infrastructure.Persistence;

namespace Prosirius.Noc.IntegrationTests.Database;

public sealed class MigrationTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"noc-migration-{Guid.NewGuid():N}.db");

    private NocDbContext Create(DatabaseProvider provider, string connection, ScopedAccessState? state = null)
    {
        var builder = new DbContextOptionsBuilder<NocDbContext>();
        InfrastructureServiceCollectionExtensions.Configure(builder, provider, connection);
        return new NocDbContext(builder.Options, state ?? new ScopedAccessState(), TimeProvider.System);
    }

    [Fact]
    public async Task Sqlite_migrations_apply_to_an_empty_database_and_seed_only_reference_data()
    {
        await using var db = Create(DatabaseProvider.Sqlite, $"Data Source={_path}");
        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken));

        var state = new ScopedAccessState();
        await using var seeded = Create(DatabaseProvider.Sqlite, $"Data Source={_path}", state);
        var initializer = new DatabaseInitializer(seeded, new ConnectorCatalog([]), state, NullLogger<DatabaseInitializer>.Instance);
        await initializer.InitializeAsync(applyMigrations: false, [], TestContext.Current.CancellationToken);
        await initializer.InitializeAsync(applyMigrations: false, [], TestContext.Current.CancellationToken); // idempotent

        using var _ = state.BeginSystemScope("test");
        Assert.Equal(RoleCatalog.ConservativeDefaults.Sum(r => r.Value.Length), await seeded.RolePermissions.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(5, await seeded.IntegrationTypes.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, await seeded.Customers.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, await seeded.Devices.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, await seeded.MonitoringRecords.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, await seeded.Alarms.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, await seeded.Secrets.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, await seeded.Branding.CountAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.PostgreSql)]
    public void Migrations_are_in_sync_with_the_model(DatabaseProvider provider)
    {
        using var db = Create(provider, provider == DatabaseProvider.Sqlite ? "Data Source=:memory:" : "Host=localhost;Database=unused");
        Assert.False(db.Database.HasPendingModelChanges(), $"{provider} migrations are missing model changes; add a migration.");
        Assert.NotEmpty(db.Database.GetMigrations());
    }

    [Fact]
    public async Task Source_identity_is_unique_but_other_platforms_with_the_same_ids_remain_separate()
    {
        var state = new ScopedAccessState();
        await using var db = Create(DatabaseProvider.Sqlite, $"Data Source={_path}", state);
        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        using var _ = state.BeginSystemScope("test");

        var customer = new Customer { Name = "C", Code = "C1" };
        var utelogy = new IntegrationInstance { TypeKey = IntegrationTypeKeys.Utelogy, Name = "U" };
        var xio = new IntegrationInstance { TypeKey = IntegrationTypeKeys.XioCloud, Name = "X" };
        db.AddRange(customer, utelogy, xio);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        db.MonitoringRecords.Add(MonitoringRecord.Create(new SourceIdentity(IntegrationTypeKeys.Utelogy, utelogy.Id, "t", "dev-1"), customer.Id, "Codec"));
        db.MonitoringRecords.Add(MonitoringRecord.Create(new SourceIdentity(IntegrationTypeKeys.XioCloud, xio.Id, "t", "dev-1"), customer.Id, "Codec"));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, await db.MonitoringRecords.CountAsync(TestContext.Current.CancellationToken));

        db.MonitoringRecords.Add(MonitoringRecord.Create(new SourceIdentity(IntegrationTypeKeys.Utelogy, utelogy.Id, "t", "dev-1"), customer.Id, "Duplicate"));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Query_filter_fails_closed_and_blocks_out_of_scope_writes()
    {
        var state = new ScopedAccessState();
        await using var db = Create(DatabaseProvider.Sqlite, $"Data Source={_path}", state);
        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        Customer a, b;
        using (state.BeginSystemScope("arrange"))
        {
            a = new Customer { Name = "A", Code = "FA" };
            b = new Customer { Name = "B", Code = "FB" };
            db.AddRange(a, b);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        // Anonymous scope: nothing visible.
        Assert.Equal(0, await db.Customers.CountAsync(TestContext.Current.CancellationToken));

        state.Set(new Application.Access.AccessContext(Guid.NewGuid(), "t", true, new HashSet<FixedRole> { FixedRole.NocManager }, new HashSet<Permission>(), Application.Access.CustomerScope.Restricted([a.Id])));
        Assert.Equal([a.Id], await db.Customers.Select(c => c.Id).ToListAsync(TestContext.Current.CancellationToken));

        db.Sites.Add(new Site { CustomerId = b.Id, Name = "Injected" });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => db.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_path))
        {
            File.Delete(_path);
        }
    }
}
