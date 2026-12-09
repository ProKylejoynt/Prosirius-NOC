using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Prosirius.Noc.Infrastructure;
using Prosirius.Noc.Infrastructure.Access;
using Prosirius.Noc.Infrastructure.Persistence;

namespace Prosirius.Noc.Migrations.Sqlite;

/// <summary>Used only by the EF Core tools to generate SQLite (development/test) migrations. Opens no connection.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<NocDbContext>
{
    public NocDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<NocDbContext>();
        InfrastructureServiceCollectionExtensions.Configure(builder, DatabaseProvider.Sqlite, "Data Source=design-time.db");
        return new NocDbContext(builder.Options, new ScopedAccessState(), TimeProvider.System);
    }
}
