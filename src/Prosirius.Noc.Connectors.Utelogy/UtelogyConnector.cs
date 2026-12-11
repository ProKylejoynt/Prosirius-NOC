using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Domain.Monitoring;

namespace Prosirius.Noc.Connectors.Utelogy;

/// <summary>
/// Utelogy U-Manage connector. One instance credential is one U-Manage account (one customer, Prosirius decision).
/// Endpoints used (all GET, UG p.8; SW): /api/asset/list, /api/room/list, /api/alert/list/active,
/// /api/alert/list?occurredFrom&amp;occurredTo, /api/alert/{id}/acknowledge.
/// </summary>
public sealed class UtelogyConnector : IMonitoringConnector, IAlarmHistorySource, ISourceActionExecutor, IDisposable
{
    public const string WarningForeignAccount = "items-for-other-account";
    public const string WarningUnrecognisedItem = "unrecognised-items";
    public const string WarningRoomsUnavailable = "room-list-unrecognised";
    public const string WarningUnmappedSeverity = "alerts-with-unmapped-severity";
    public const string WarningUnknownAlertState = "alerts-with-unknown-state";
    public const string WarningDuplicateItem = "duplicate-items";

    /// <summary>The longest alert-history window requested when resolving alerts that left the active list.</summary>
    public static readonly TimeSpan MaxResolutionWindow = TimeSpan.FromDays(180);

    private readonly HttpClient _http;
    private readonly bool _ownsClient;
    private readonly UtelogyConnectorOptions _options;
    private readonly TimeProvider _clock;
    private readonly UtelogyTransport _transport;
    private readonly SeverityMapper _severities = new(UtelogyManifest.SeverityRules);

    public UtelogyConnector(UtelogyConnectorOptions options, TimeProvider clock, ILogger<UtelogyConnector> logger)
        : this(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AutomaticDecompression = DecompressionMethods.All }, true, options, clock, logger)
    {
    }

    /// <summary>For tests and the load harness: uses the supplied handler.</summary>
    public UtelogyConnector(HttpMessageHandler handler, bool disposeHandler, UtelogyConnectorOptions options, TimeProvider clock, ILogger<UtelogyConnector> logger)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _http = new HttpClient(handler, disposeHandler) { Timeout = Timeout.InfiniteTimeSpan };
        _ownsClient = true;
        _options = options;
        _clock = clock;
        _transport = new UtelogyTransport(_http, options, clock, logger);
    }

    public ConnectorManifest Manifest => UtelogyManifest.Manifest;

    public IReadOnlyDictionary<string, string[]> ValidateSettings(string settingsJson)
    {
        UtelogySettings.Parse(settingsJson, _options.AllowLoopbackHttp, out var errors);
        return errors;
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(ConnectorContext context, CancellationToken cancellationToken)
    {
        try
        {
            var (settings, key) = await PrepareAsync(context, cancellationToken);
            var assets = await ReadAssetsAsync(settings, key, new Warnings(), cancellationToken);
            var accounts = assets.Select(a => a.AccountKey).Where(a => !string.IsNullOrEmpty(a)).Distinct(StringComparer.Ordinal).Count();
            return new ConnectionTestResult(true, $"Authenticated to {settings.BaseUrl.Host}. {assets.Count} asset(s) returned for {accounts} account(s).");
        }
        catch (UtelogyException ex)
        {
            return new ConnectionTestResult(false, ex.Message);
        }
    }

    public async Task<IReadOnlyList<DiscoveredTenant>> DiscoverTenantsAsync(ConnectorContext context, CancellationToken cancellationToken)
    {
        var (settings, key) = await PrepareAsync(context, cancellationToken);
        var warnings = new Warnings();
        var assets = await ReadAssetsAsync(settings, key, warnings, cancellationToken);
        var rooms = await TryReadRoomsAsync(settings, key, warnings, cancellationToken) ?? [];
        return assets.Select(a => a.AccountKey).Concat(rooms.Select(r => r.AccountKey))
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Select(k => new DiscoveredTenant(k!, $"Utelogy account {k}"))
            .ToList();
    }

    public async Task<DiscoveryResult> DiscoverDevicesAsync(ConnectorContext context, string sourceTenantId, CancellationToken cancellationToken)
    {
        var (settings, key) = await PrepareAsync(context, cancellationToken);
        var warnings = new Warnings();
        var assets = Unique(Own(await ReadAssetsAsync(settings, key, warnings, cancellationToken), a => a.AccountKey, sourceTenantId, warnings), a => a.SourceObjectId, warnings);
        var rooms = Unique(Own(await TryReadRoomsAsync(settings, key, warnings, cancellationToken) ?? [], r => r.AccountKey, sourceTenantId, warnings), r => r.SourceObjectId, warnings);

        var devices = new List<DiscoveredDevice>();
        devices.AddRange(rooms.Select(r => new DiscoveredDevice(r.SourceObjectId, r.DisplayName, r.Attributes, UtelogyManifest.RoomKind)));
        devices.AddRange(assets.Select(a => new DiscoveredDevice(a.SourceObjectId, a.DisplayName, a.Attributes, UtelogyManifest.AssetKind, a.RoomId is null ? null : UtelogyIds.Room(a.RoomId))));
        devices.Add(AccountDevice(sourceTenantId));
        return new DiscoveryResult(devices, warnings.Snapshot());
    }

    public async Task<PollResult> PollAsync(ConnectorContext context, string sourceTenantId, PollRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (settings, key) = await PrepareAsync(context, cancellationToken);
        var warnings = new Warnings();
        var now = _clock.GetUtcNow().UtcDateTime;

        var active = Unique(Own(await ReadAlertsAsync(settings, key, "api/alert/list/active", "active alert list", warnings, cancellationToken), a => a.AccountKey, sourceTenantId, warnings), a => a.Id, warnings);
        var assets = Unique(Own(await ReadAssetsAsync(settings, key, warnings, cancellationToken), a => a.AccountKey, sourceTenantId, warnings), a => a.SourceObjectId, warnings);
        var roomList = await TryReadRoomsAsync(settings, key, warnings, cancellationToken);
        var rooms = roomList is null ? null : Unique(Own(roomList, r => r.AccountKey, sourceTenantId, warnings), r => r.SourceObjectId, warnings);

        // Every alert on the active list is open and unacknowledged (UG p.8).
        var alarms = active.Select(a => (Alert: a, Observed: ToObserved(a, isActive: true))).ToList();

        // Alerts the NOC holds open that left the active list were acknowledged or cleared: look them up in the
        // documented all-alerts list for the window since the oldest of them occurred.
        var activeIds = active.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        var missing = request.OpenAlarms.Where(t => !activeIds.Contains(t.SourceAlarmId)).ToList();
        var noLongerReported = new List<string>();
        if (missing.Count > 0)
        {
            var from = missing.Min(m => m.RaisedUtc).AddMinutes(-5);
            if (now - from > MaxResolutionWindow)
            {
                from = now - MaxResolutionWindow;
            }

            var history = Own(await ReadAlertsAsync(settings, key, HistoryPath(from, now), "alert history", warnings, cancellationToken), a => a.AccountKey, sourceTenantId, warnings)
                .GroupBy(a => a.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            foreach (var m in missing)
            {
                if (!history.TryGetValue(m.SourceAlarmId, out var alert))
                {
                    noLongerReported.Add(m.SourceAlarmId);
                    continue;
                }

                switch (alert.State)
                {
                    case "Active":
                        alarms.Add((alert, ToObserved(alert, isActive: true)));
                        break;
                    case "History":
                        alarms.Add((alert, ToObserved(alert, isActive: false) with { ClearedUtc = alert.Cleared ?? now }));
                        break;
                    default:
                        warnings.Add(WarningUnknownAlertState);
                        break;
                }
            }
        }

        var byObject = new Dictionary<string, List<ObservedAlarm>>(StringComparer.Ordinal);
        var knownAssets = assets.Select(a => a.SourceObjectId).ToHashSet(StringComparer.Ordinal);
        var knownRooms = rooms?.Select(r => r.SourceObjectId).ToHashSet(StringComparer.Ordinal) ?? [];
        var accountObjectId = UtelogyIds.Account(sourceTenantId);
        foreach (var (alert, observed) in alarms)
        {
            if (!_severities.Map(alert.Severity).IsMapped)
            {
                warnings.Add(WarningUnmappedSeverity);
                continue;
            }

            var (target, attributed) = Attribute(alert.Target, knownAssets, knownRooms, accountObjectId);
            if (!byObject.TryGetValue(target, out var list))
            {
                byObject[target] = list = [];
            }

            list.Add(attributed is null ? observed : observed with { Summary = $"{observed.Summary} ({attributed})" });
        }

        var roomsById = rooms?.ToDictionary(r => r.SourceObjectId, StringComparer.Ordinal);
        var observations = new List<DeviceObservation>();
        foreach (var room in rooms ?? [])
        {
            var (state, text) = Derive(byObject.GetValueOrDefault(room.SourceObjectId), room.IsReporting, roomKnown: true);
            observations.Add(new DeviceObservation(room.SourceObjectId, state, text, now, byObject.GetValueOrDefault(room.SourceObjectId) ?? []));
        }

        foreach (var asset in assets)
        {
            bool? reporting = null;
            var roomKnown = false;
            if (asset.RoomId is not null && roomsById is not null && roomsById.TryGetValue(UtelogyIds.Room(asset.RoomId), out var room))
            {
                reporting = room.IsReporting;
                roomKnown = true;
            }

            var (state, text) = Derive(byObject.GetValueOrDefault(asset.SourceObjectId), reporting, roomKnown);
            observations.Add(new DeviceObservation(asset.SourceObjectId, state, text, now, byObject.GetValueOrDefault(asset.SourceObjectId) ?? []));
        }

        // Always observed, so its alarms clear when the alerts go, and it stays Online when there are none.
        var (accountState, accountText) = Derive(byObject.GetValueOrDefault(accountObjectId), roomReporting: null, roomKnown: true);
        observations.Add(new DeviceObservation(accountObjectId, accountState, accountText, now, byObject.GetValueOrDefault(accountObjectId) ?? []));

        return new PollResult(observations, noLongerReported, warnings.Snapshot());
    }

    public async Task<IReadOnlyList<HistoricalAlarm>> ReadAlarmHistoryAsync(ConnectorContext context, string sourceTenantId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken)
    {
        if (toUtc <= fromUtc)
        {
            throw new ArgumentException("The end of the window must be after its start.", nameof(toUtc));
        }

        var (settings, key) = await PrepareAsync(context, cancellationToken);
        var warnings = new Warnings();
        var alerts = Own(await ReadAlertsAsync(settings, key, HistoryPath(fromUtc, toUtc), "alert history", warnings, cancellationToken), a => a.AccountKey, sourceTenantId, warnings);
        return alerts.Select(a => new HistoricalAlarm(a.Target?.AssetObjectId ?? a.Target?.RoomObjectId ?? UtelogyIds.Account(sourceTenantId), ToObserved(a, a.State == "Active") with { ClearedUtc = a.State == "History" ? a.Cleared : null }))
            .OrderByDescending(h => h.Alarm.RaisedUtc)
            .ToList();
    }

    public async Task<SourceActionResult> ExecuteAsync(ConnectorContext context, string actionKey, string sourceTargetId, CancellationToken cancellationToken)
    {
        if (!string.Equals(actionKey, UtelogyManifest.AcknowledgeAlertAction, StringComparison.Ordinal))
        {
            throw new CapabilityNotSupportedException($"Action '{actionKey}' is not a verified Utelogy action.");
        }

        if (!UtelogyIds.IsSafePathId(sourceTargetId))
        {
            return new SourceActionResult(false, "The alert identifier is not a valid Utelogy id.");
        }

        var (settings, key) = await PrepareAsync(context, cancellationToken);
        try
        {
            // State-changing GET (SW Alert_AcknowledgeAlert): never retried automatically.
            using var _ = await _transport.GetAsync(settings.BaseUrl, $"api/alert/{Uri.EscapeDataString(sourceTargetId)}/acknowledge", key, "acknowledge alert", allowRetry: false, cancellationToken);
            return new SourceActionResult(true, "Utelogy accepted the acknowledgement.");
        }
        catch (UtelogyException ex)
        {
            return new SourceActionResult(false, ex.Message);
        }
    }

    /// <summary>No source-link format is documented for Utelogy.</summary>
    public Uri? BuildSourceLink(ConnectorContext context, SourceIdentity identity) => null;

    public void Dispose()
    {
        if (_ownsClient)
        {
            _http.Dispose();
        }
    }

    /// <summary>
    /// Device health derived from Utelogy alerts (Prosirius decision 2026-12-09): a room whose CLM service is not
    /// reporting makes its objects Unknown; otherwise the worst mapped severity of active alerts decides.
    /// </summary>
    internal (LiveState State, string Text) Derive(IReadOnlyCollection<ObservedAlarm>? alarms, bool? roomReporting, bool roomKnown)
    {
        if (roomReporting == false)
        {
            return (LiveState.Unknown, "Utelogy room service is not reporting");
        }

        var activeAlarms = alarms?.Where(a => a.IsActive).ToList() ?? [];
        var worst = activeAlarms.Select(a => _severities.Map(a.SourceSeverity).Severity).Where(s => s is not null).DefaultIfEmpty(null).Max();
        var suffix = roomKnown ? string.Empty : " (room reporting status not available)";
        return worst switch
        {
            null => (LiveState.Online, "No active Utelogy alerts (derived from Utelogy alerts)" + suffix),
            NormalisedSeverity.Information => (LiveState.Online, $"{activeAlarms.Count} informational Utelogy alert(s) (derived from Utelogy alerts)" + suffix),
            NormalisedSeverity.Warning => (LiveState.Warning, $"{activeAlarms.Count} active Utelogy alert(s), worst Warning (derived from Utelogy alerts)" + suffix),
            _ => (LiveState.Critical, $"{activeAlarms.Count} active Utelogy alert(s), worst Critical (derived from Utelogy alerts)" + suffix),
        };
    }

    /// <summary>
    /// Where an alert is shown: its asset when that asset was discovered; otherwise its room when that room was
    /// discovered; otherwise the account record, so no active alert is hidden. When the alert is not on its own
    /// asset or room, a note with Utelogy's target type and description is returned to add to the alarm text.
    /// </summary>
    internal static (string ObjectId, string? Note) Attribute(UtelogyTarget? target, IReadOnlySet<string> knownAssets, IReadOnlySet<string> knownRooms, string accountObjectId)
    {
        if (target?.AssetObjectId is { } asset && knownAssets.Contains(asset))
        {
            return (asset, null);
        }

        var label = target?.Label;
        if (target?.RoomObjectId is { } room && knownRooms.Contains(room))
        {
            return target.AssetObjectId is null
                ? (room, null)
                : (room, "Utelogy target not in the asset list" + (label is null ? string.Empty : $": {label}"));
        }

        return (accountObjectId, label is null ? "Utelogy target not given" : $"Utelogy target: {label}");
    }

    internal static DiscoveredDevice AccountDevice(string accountKey) => new(
        UtelogyIds.Account(accountKey),
        $"Utelogy account {accountKey} – alerts not tied to an asset or room",
        new Dictionary<string, string?>(),
        UtelogyManifest.AccountKind);

    private ObservedAlarm ToObserved(UtelogyAlert alert, bool isActive) => new(
        alert.Id,
        alert.Severity,
        alert.Summary,
        alert.Occurred ?? _clock.GetUtcNow().UtcDateTime,
        isActive,
        null,
        alert.Acknowledged,
        alert.AcknowledgeUser,
        alert.AcknowledgeDate);

    private static string HistoryPath(DateTime fromUtc, DateTime toUtc) =>
        $"api/alert/list?occurredFrom={Uri.EscapeDataString(UtelogyJson.Iso(fromUtc))}&occurredTo={Uri.EscapeDataString(UtelogyJson.Iso(toUtc))}";

    private async Task<(UtelogySettings Settings, string Key)> PrepareAsync(ConnectorContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var settings = UtelogySettings.Parse(context.SettingsJson, _options.AllowLoopbackHttp, out var errors);
        if (errors.Count > 0)
        {
            throw UtelogyTransport.Fail(UtelogyFailureKind.NotConfigured, "The Utelogy instance settings are invalid.", transient: false);
        }

        var key = (await context.ResolveCredentialAsync(cancellationToken))?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            throw UtelogyTransport.Fail(UtelogyFailureKind.NotConfigured, "No Utelogy API key is configured for this instance.", transient: false);
        }

        // The U-Manage portal shows both the raw key and a ready-made "Basic <Base64>" header value. The
        // connector builds the header itself, so a stored header value would be encoded twice and rejected with 401.
        if (key.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            throw UtelogyTransport.Fail(
                UtelogyFailureKind.NotConfigured,
                "The stored secret is the 'Basic …' Authorization header, not the API key. Rotate the secret and paste the raw API key instead; the connector adds 'Basic ' and the Base64 encoding itself.",
                transient: false);
        }

        return (settings, key);
    }

    private async Task<List<UtelogyAsset>> ReadAssetsAsync(UtelogySettings settings, string key, Warnings warnings, CancellationToken ct)
    {
        using var doc = await _transport.GetAsync(settings.BaseUrl, "api/asset/list", key, "asset list", allowRetry: true, ct);
        var items = UtelogyJson.Documents(doc.RootElement) ?? throw UtelogyTransport.Fail(UtelogyFailureKind.MalformedPayload, "The Utelogy asset list was not in a recognised format.", transient: false);
        return Read(items, UtelogyDocumentReader.Asset, warnings);
    }

    /// <summary>Room list payloads are Packet envelopes with untyped Content (D3); an unrecognised shape is a warning.</summary>
    private async Task<List<UtelogyRoom>?> TryReadRoomsAsync(UtelogySettings settings, string key, Warnings warnings, CancellationToken ct)
    {
        using var doc = await _transport.GetAsync(settings.BaseUrl, "api/room/list", key, "room list", allowRetry: true, ct);
        var items = UtelogyJson.Documents(doc.RootElement);
        if (items is null)
        {
            warnings.Add(WarningRoomsUnavailable);
            return null;
        }

        return Read(items, UtelogyDocumentReader.Room, warnings);
    }

    private async Task<List<UtelogyAlert>> ReadAlertsAsync(UtelogySettings settings, string key, string path, string operation, Warnings warnings, CancellationToken ct)
    {
        using var doc = await _transport.GetAsync(settings.BaseUrl, path, key, operation, allowRetry: true, ct);
        var items = UtelogyJson.Documents(doc.RootElement) ?? throw UtelogyTransport.Fail(UtelogyFailureKind.MalformedPayload, $"The Utelogy {operation} was not in a recognised format.", transient: false);
        return Read(items, UtelogyDocumentReader.Alert, warnings);
    }

    private static List<T> Read<T>(IReadOnlyList<JsonElement> items, Func<JsonElement, T?> reader, Warnings warnings)
        where T : class
    {
        var result = new List<T>(items.Count);
        foreach (var item in items)
        {
            if (reader(item) is { } parsed)
            {
                result.Add(parsed);
            }
            else
            {
                warnings.Add(WarningUnrecognisedItem);
            }
        }

        return result;
    }

    /// <summary>Keeps only items of the mapped account; others are counted, never shown under this customer.</summary>
    private static List<T> Own<T>(List<T> items, Func<T, string?> account, string tenant, Warnings warnings)
    {
        var own = new List<T>(items.Count);
        foreach (var item in items)
        {
            if (string.Equals(account(item), tenant, StringComparison.Ordinal))
            {
                own.Add(item);
            }
            else
            {
                warnings.Add(WarningForeignAccount);
            }
        }

        return own;
    }

    /// <summary>Keeps the first item per source id; repeats are counted, never merged or guessed between.</summary>
    private static List<T> Unique<T>(List<T> items, Func<T, string> id, Warnings warnings)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var unique = new List<T>(items.Count);
        foreach (var item in items)
        {
            if (seen.Add(id(item)))
            {
                unique.Add(item);
            }
            else
            {
                warnings.Add(WarningDuplicateItem);
            }
        }

        return unique;
    }

    private sealed class Warnings
    {
        private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

        public void Add(string key) => _counts[key] = _counts.GetValueOrDefault(key) + 1;

        public Dictionary<string, int> Snapshot() => new Dictionary<string, int>(_counts, StringComparer.Ordinal);
    }
}
