using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Infrastructure.Access;
using Prosirius.Noc.Infrastructure.Connectors;
using Prosirius.Noc.Infrastructure.Persistence;
using Prosirius.Noc.Infrastructure.Security;

namespace Prosirius.Noc.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public const string ConnectionStringName = "Noc";

    public static IServiceCollection AddNocInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>() ?? new DatabaseOptions();
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException($"ConnectionStrings:{ConnectionStringName} is not configured. See docs/operations/configuration.md.");
        }

        services.AddSingleton(options);
        services.AddDbContext<NocDbContext>(builder => Configure(builder, options.Provider, connectionString));
        services.AddScoped<INocDbContext>(sp => sp.GetRequiredService<NocDbContext>());
        services.AddScoped<ScopedAccessState>();
        services.AddScoped<ICurrentAccess>(sp => sp.GetRequiredService<ScopedAccessState>());
        services.AddScoped<ICustomerScopeAccessor>(sp => sp.GetRequiredService<ScopedAccessState>());
        services.AddScoped<IIndependentDbContextFactory, IndependentDbContextFactory>();
        services.AddSingleton<IConnectorCatalog, ConnectorCatalog>();
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        services.AddScoped<DatabaseInitializer>();
        return services;
    }

    public static void Configure(DbContextOptionsBuilder builder, DatabaseProvider provider, string connectionString)
    {
        switch (provider)
        {
            case DatabaseProvider.Sqlite:
                builder.UseSqlite(connectionString, o => o.MigrationsAssembly(DatabaseOptions.SqliteMigrationsAssembly));
                break;
            case DatabaseProvider.PostgreSql:
                builder.UseNpgsql(connectionString, o => o.MigrationsAssembly(DatabaseOptions.PostgreSqlMigrationsAssembly).EnableRetryOnFailure(3));
                break;
            default:
                throw new InvalidOperationException($"Unsupported database provider '{provider}'.");
        }
    }

    /// <summary>
    /// Creates a separate context for audit records that must persist even when the caller's unit of work fails.
    /// It shares the caller's scope accessor; audit events are not customer-filtered entities.
    /// </summary>
    private sealed class IndependentDbContextFactory(IServiceScopeFactory scopes, ScopedAccessState callerState) : IIndependentDbContextFactory
    {
        public INocDbContext Create(out IDisposable lifetime)
        {
            var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<ScopedAccessState>().Set(callerState.Current);
            lifetime = scope;
            return scope.ServiceProvider.GetRequiredService<NocDbContext>();
        }
    }
}
