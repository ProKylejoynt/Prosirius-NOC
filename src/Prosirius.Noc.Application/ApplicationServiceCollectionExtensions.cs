using Microsoft.Extensions.DependencyInjection;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Application.Dashboards;
using Prosirius.Noc.Application.Hierarchy;
using Prosirius.Noc.Application.Integrations;
using Prosirius.Noc.Application.Monitoring;
using Prosirius.Noc.Application.Settings;

namespace Prosirius.Noc.Application;

public static class ApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddNocApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IAuditWriter, AuditWriter>();
        services.AddScoped<AuditQueryService>();
        services.AddScoped<AccessResolver>();
        services.AddScoped<UserProvisioningService>();
        services.AddScoped<AccessAdministrationService>();
        services.AddScoped<LocalAccountService>();
        services.AddScoped<HierarchyService>();
        services.AddScoped<SearchService>();
        services.AddScoped<IntegrationService>();
        services.AddScoped<IntegrationMappingService>();
        services.AddScoped<ConnectorRuntime>();
        services.AddScoped<PollingService>();
        services.AddScoped<DiscoveryService>();
        services.AddScoped<MonitoringService>();
        services.AddScoped<SecretService>();
        services.AddScoped<SettingsService>();
        services.AddScoped<DashboardService>();
        return services;
    }
}
