using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Domain.Integrations;

namespace Prosirius.Noc.Infrastructure.Connectors;

/// <summary>
/// The connector types this build knows about. In Phase 1 no connector is implemented: every type is declared
/// AwaitingVerifiedDocumentation with all capabilities Unverified, and no implementation is registered.
/// Implementations are added in later phases only after the documentation evidence gate passes.
/// </summary>
public sealed class ConnectorCatalog : IConnectorCatalog
{
    private readonly Dictionary<string, IMonitoringConnector> _implementations;

    public ConnectorCatalog(IEnumerable<IMonitoringConnector> implementations)
    {
        _implementations = implementations.ToDictionary(c => c.Manifest.TypeKey, StringComparer.Ordinal);
        var defaults = new[]
        {
            ConnectorManifest.AwaitingDocumentation(IntegrationTypeKeys.Utelogy, "Utelogy Cloud", IntegrationKind.Monitoring),
            ConnectorManifest.AwaitingDocumentation(IntegrationTypeKeys.XioCloud, "Crestron XiO Cloud", IntegrationKind.Monitoring),
            ConnectorManifest.AwaitingDocumentation(IntegrationTypeKeys.Ymcs, "Yealink YMCS", IntegrationKind.Monitoring),
            ConnectorManifest.AwaitingDocumentation(IntegrationTypeKeys.MaxhubPivotPlus, "MAXHUB Pivot Plus", IntegrationKind.Monitoring),
            ConnectorManifest.AwaitingDocumentation(IntegrationTypeKeys.ZohoDesk, "Zoho Desk", IntegrationKind.Ticketing),
        };

        Manifests = defaults.Select(d => _implementations.TryGetValue(d.TypeKey, out var impl) ? impl.Manifest : d).ToList();
    }

    public IReadOnlyList<ConnectorManifest> Manifests { get; }

    public ConnectorManifest? Find(string typeKey) => Manifests.FirstOrDefault(m => string.Equals(m.TypeKey, typeKey, StringComparison.Ordinal));

    public IMonitoringConnector? GetImplementation(string typeKey) => _implementations.GetValueOrDefault(typeKey);
}
