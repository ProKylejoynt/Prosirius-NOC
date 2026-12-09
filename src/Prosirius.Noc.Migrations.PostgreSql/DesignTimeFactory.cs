using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Prosirius.Noc.Infrastructure;
using Prosirius.Noc.Infrastructure.Access;
using Prosirius.Noc.Infrastructure.Persistence;

namespace Prosirius.Noc.Migrations.PostgreSql;

/// <summary>
/// Used only by the EF Core tools to generate PostgreSQL migrations. The placeholder connection string contains no
/// credentials and is never opened during migration generation.
/// </summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<NocDbContext>
{
    public NocDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<NocDbContext>();
        InfrastructureServiceCollectionExtensions.Configure(builder, DatabaseProvider.PostgreSql, "Host=localhost;Database=prosirius_noc_design");
        return new NocDbContext(builder.Options, new ScopedAccessState(), TimeProvider.System);
    }
}
