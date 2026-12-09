using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Prosirius.Noc.Testing;

/// <summary>
/// TEST FIXTURE ONLY. An in-memory stand-in for the U-Manage REST gateway that serves documents shaped like the
/// Swagger definition (SW) and the guide's example (UG p.6–7). All values are synthetic and labelled TEST; nothing
/// here is real monitoring data. Used by unit tests, integration tests and the load harness, never by the product.
/// </summary>
public sealed class UtelogyFake : HttpMessageHandler
{
    public const string AccountKey = "TEST-0000-01";
    public const string OtherAccountKey = "TEST-0000-99";
    public const string ApiKey = "TEST-0000-01:test-key-not-real";

    private readonly ConcurrentQueue<Func<HttpRequestMessage, HttpResponseMessage?>> _oneShot = new();
    private int _sequence;

    public List<JsonObject> Assets { get; } = [];
    public List<JsonObject> Rooms { get; } = [];

    /// <summary>All alerts. Active list = State Active and not acknowledged (UG p.8).</summary>
    public List<JsonObject> Alerts { get; } = [];

    public ConcurrentQueue<RecordedRequest> Requests { get; } = new();

    /// <summary>The API key the fake accepts; any other Authorization value gets HTTP 401.</summary>
    public string ExpectedKey { get; set; } = ApiKey;

    /// <summary>Room list shape: Packet with an array Content (default), or an unrecognised Content object (D3).</summary>
    public bool RoomsUnrecognised { get; set; }

    /// <summary>Serve the asset list as a single object rather than an array (SW declares one object, D2).</summary>
    public bool AssetsAsSingleObject { get; set; }

    /// <summary>A persistent fault applied before routing; return null to let the request through.</summary>
    public Func<HttpRequestMessage, HttpResponseMessage?>? Fault { get; set; }

    public TimeSpan Delay { get; set; }

    public void QueueOneShot(Func<HttpRequestMessage, HttpResponseMessage?> response) => _oneShot.Enqueue(response);

    public static string Id(char prefix, int n) => prefix + n.ToString("x23", CultureInfo.InvariantCulture);

    public static JsonObject Asset(string id, string reference, string? roomId, string account = AccountKey) => new()
    {
        ["AccountKey"] = account,
        ["RoomID"] = roomId,
        ["RoomName"] = roomId is null ? null : "TEST Room",
        ["RoomKind"] = "Huddle",
        ["DeviceID"] = "TEST-DEV-" + id[^4..],
        ["LocationName"] = "TEST Location",
        ["Reference"] = reference,
        ["DeviceKindCode"] = "MSW",
        ["DeviceKindName"] = "Matrix Switcher",
        ["ManufacturerCode"] = "TST",
        ["ManufacturerName"] = "TEST Manufacturer",
        ["ModelName"] = "TEST-Model-1",
        ["CreateTimestamp"] = "2023-04-12T14:22:05.243Z",
        ["ClmID"] = "test-clm",
        ["Metrics"] = new JsonArray(),
#pragma warning disable CA1507 // SW property name, not a reference to the Alerts property
        ["Alerts"] = new JsonArray(),
#pragma warning restore CA1507
        ["_id"] = id,
    };

    public static JsonObject Room(string id, string name, bool isReporting = true, string account = AccountKey) => new()
    {
        ["AccountKey"] = account,
        ["ClmService"] = new JsonObject
        {
            ["ClmID"] = "test-clm",
            ["StatusTimestamp"] = "2023-05-10T20:50:09.556Z",
            ["IsReporting"] = isReporting,
            ["HostName"] = "TEST-HOST",
            ["ExecState"] = isReporting ? "Running" : "Stop",
        },
        ["Name"] = name,
        ["LocationName"] = "TEST Location",
        ["IsPool"] = false,
        ["IsManual"] = false,
        ["_id"] = id,
    };

    public static JsonObject Alert(string id, string severity, string? assetId, string? roomId, DateTime occurredUtc, string state = "Active", bool acknowledged = false, string account = AccountKey) => new()
    {
        ["AccountKey"] = account,
        ["TargetInfo"] = new JsonObject
        {
            ["Target"] = assetId is not null ? "Asset" : roomId is not null ? "Room" : "Server",
            ["TargetID"] = assetId ?? roomId ?? "test-server",
            ["AssetID"] = assetId,
            ["RoomID"] = roomId,
            ["Description"] = "TEST target",
        },
        ["State"] = state,
        ["Feature"] = "Power",
        ["Subject"] = "TEST alert " + id[^4..],
        ["Severity"] = severity,
        ["Occurred"] = occurredUtc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
        ["Cleared"] = state == "History" ? occurredUtc.AddMinutes(5).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture) : null,
        ["Message"] = "TEST message",
        ["Acknowledged"] = acknowledged,
        ["AcknowledgeUserID"] = null,
        ["AcknowledgeUser"] = acknowledged ? "TEST user" : null,
        ["AcknowledgeDate"] = null,
        ["AlertKind"] = "Condition",
        ["_id"] = id,
    };

    public static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Packet(string code, JsonNode? content = null) =>
        Json(HttpStatusCode.OK, new JsonObject { ["MessageType"] = "Response", ["Sequence"] = 1, ["ResponseCode"] = code, ["Content"] = content, ["HasErrors"] = code is not ("Ok" or "None") }.ToJsonString());

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Enqueue(new RecordedRequest(request.Method.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), Interlocked.Increment(ref _sequence)));
        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, cancellationToken);
        }

        if (_oneShot.TryDequeue(out var once) && once(request) is { } shot)
        {
            return shot;
        }

        if (Fault?.Invoke(request) is { } fault)
        {
            return fault;
        }

        var expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(ExpectedKey));
        if (request.Headers.Authorization?.ToString() != expected)
        {
            return Json(HttpStatusCode.Unauthorized, "{\"Message\":\"Authorization has been denied for this request.\"}");
        }

        var path = request.RequestUri!.AbsolutePath;
        lock (Alerts)
        {
            switch (path)
            {
                case "/api/asset/list":
                    return AssetsAsSingleObject && Assets.Count == 1 ? Json(HttpStatusCode.OK, Assets[0].ToJsonString()) : Json(HttpStatusCode.OK, Array(Assets));
                case "/api/room/list":
                    return RoomsUnrecognised
                        ? Packet("Ok", new JsonObject { ["Unexpected"] = new JsonArray() })
                        : Packet("Ok", JsonNode.Parse(Array(Rooms)));
                case "/api/alert/list/active":
                    return Json(HttpStatusCode.OK, Array(Alerts.Where(a => (string?)a["State"] == "Active" && a["Acknowledged"]?.GetValue<bool>() != true)));
                case "/api/alert/list":
                    var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
                    var from = DateTime.Parse(query["occurredFrom"]!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
                    var to = DateTime.Parse(query["occurredTo"]!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
                    return Json(HttpStatusCode.OK, Array(Alerts.Where(a =>
                    {
                        var occurred = DateTime.Parse((string)a["Occurred"]!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
                        return occurred >= from && occurred <= to;
                    })));
            }

            if (path.StartsWith("/api/alert/", StringComparison.Ordinal) && path.EndsWith("/acknowledge", StringComparison.Ordinal))
            {
                var id = path["/api/alert/".Length..^"/acknowledge".Length];
                var alert = Alerts.FirstOrDefault(a => (string?)a["_id"] == id);
                if (alert is null)
                {
                    return Packet("NotFound");
                }

                alert["Acknowledged"] = true;
                alert["AcknowledgeUser"] = "TEST api";
                return Packet("Ok");
            }
        }

        return Json(HttpStatusCode.NotFound, "{\"Request\":{}}");
    }

    private static string Array(IEnumerable<JsonObject> items) => new JsonArray(items.Select(i => (JsonNode)i.DeepClone()).ToArray()).ToJsonString();
}

public sealed record RecordedRequest(string Method, Uri Uri, string? Authorization, int Sequence);
