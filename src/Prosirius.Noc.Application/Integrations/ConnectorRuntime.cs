using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Application.Settings;
using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Domain.Common;
using Prosirius.Noc.Domain.Integrations;
using Prosirius.Noc.Domain.Monitoring;

namespace Prosirius.Noc.Application.Integrations;

/// <summary>
/// Shared plumbing for calling a connector on behalf of an instance: resolves the implementation, builds a context
/// whose credential is decrypted server-side only when the connector asks for it, and computes polling intervals.
/// </summary>
public sealed class ConnectorRuntime(INocDbContext db, IConnectorCatalog catalog, ISecretProtector protector, SettingsService settings)
{
    public const int MaxErrorLength = 1000;

    public IMonitoringConnector Require(IntegrationInstance instance) =>
        catalog.GetImplementation(instance.TypeKey)
        ?? throw new DomainValidationException("typeKey", "No connector has been implemented for this integration type.");

    public ConnectorManifest? Manifest(string typeKey) => catalog.Find(typeKey);

    public ConnectorContext ContextFor(IntegrationInstance instance)
    {
        var secretId = instance.CredentialSecretId;
        return new ConnectorContext(instance.Id, instance.SettingsJson, async ct =>
        {
            if (secretId is not { } id)
            {
                return null;
            }

            var stored = await db.Secrets.AsNoTracking().Where(s => s.Id == id).Select(s => s.ProtectedValue).SingleOrDefaultAsync(ct);
            return stored is null ? null : protector.Unprotect(stored);
        });
    }

    /// <summary>The instance's polling interval (see <see cref="PollingIntervalResolver.ResolveForInstance"/>).</summary>
    public async Task<TimeSpan> InstanceIntervalAsync(IntegrationInstance instance, CancellationToken ct)
    {
        var defaultSeconds = await settings.GetDefaultPollingSecondsAsync(ct);
        var mappingSeconds = await db.CustomerIntegrationMappings.AsNoTracking()
            .Where(m => m.IntegrationInstanceId == instance.Id && m.IsVerified)
            .Select(m => m.PollingIntervalSeconds).ToListAsync(ct);
        var deviceSeconds = await db.MonitoringRecords.AsNoTracking()
            .Where(r => r.IntegrationInstanceId == instance.Id && r.RetiredUtc == null && r.PollingIntervalSeconds != null)
            .Select(r => r.PollingIntervalSeconds!.Value).Distinct().ToListAsync(ct);
        return PollingIntervalResolver.ResolveForInstance(defaultSeconds, instance.PollingIntervalSeconds, mappingSeconds, deviceSeconds, Manifest(instance.TypeKey)?.MinimumPollingIntervalSeconds);
    }

    /// <summary>Reads the administrator-selected field keys from instance settings (validated on save).</summary>
    public static IReadOnlySet<string> SelectedFields(string settingsJson)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(settingsJson) ? "{}" : settingsJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("selectedFields", out var fields) && fields.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in fields.EnumerateArray())
                {
                    if (f.ValueKind == JsonValueKind.String && f.GetString() is { } key)
                    {
                        result.Add(key);
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Invalid settings select nothing; saving settings validates them.
        }

        return result;
    }

    /// <summary>Serialises selected, non-empty attributes with sorted keys so equal content compares equal.</summary>
    public static string AttributesJson(IReadOnlyDictionary<string, string?> attributes, IReadOnlySet<string> selected)
    {
        var chosen = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in attributes)
        {
            if (selected.Contains(key) && !string.IsNullOrEmpty(value))
            {
                chosen[key] = value.Length > 500 ? value[..500] : value;
            }
        }

        return JsonSerializer.Serialize(chosen);
    }

    public static IReadOnlyDictionary<string, string> ReadAttributes(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string>();
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>();
        }
    }

    public static string Truncate(string? value, int max) => value is null ? string.Empty : value.Length <= max ? value : value[..max];

    /// <summary>A safe one-line failure description. Connector messages are written to exclude secrets and payloads.</summary>
    public static string DescribeFailure(Exception ex) => ex switch
    {
        ConnectorException c => Truncate(c.Message, MaxErrorLength),
        _ => $"Internal error ({ex.GetType().Name}). See the service log.",
    };

    public static string DescribeWarnings(IReadOnlyDictionary<string, int> warnings) =>
        warnings.Count == 0 ? string.Empty : "Skipped: " + string.Join(", ", warnings.OrderBy(w => w.Key, StringComparer.Ordinal).Select(w => $"{w.Value} {w.Key}"));
}
