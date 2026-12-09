// Prosirius NOC load harness (Phase 1 baseline; ADR 0004 benchmark plan; docs/operations/load-testing.md).
//
// Seeds a clearly labelled LOADTEST hierarchy through the public API, then drives concurrent virtual users against
// the real endpoints and reports latency percentiles, error rates and server resource samples.
//
// Safety: it only runs against a host that reports the labelled DevelopmentTest sign-in mode, which the application
// itself refuses outside the Development/Testing environments. It therefore cannot run against a production
// deployment. The records it creates are hierarchy records (customers, sites, rooms, devices) named LOADTEST. They
// are not monitoring data, and nothing here fabricates device status, alarms or connector results.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

var options = HarnessOptions.Parse(args);
if (options is null)
{
    HarnessOptions.PrintUsage();
    return 2;
}

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

using var admin = await VirtualClient.SignInAsync(options.BaseUrl, options.Persona, json);
if (admin is null)
{
    return 1;
}

Console.WriteLine($"Seeding {options.Devices} devices under customer {options.RunLabel} ...");
var seedWatch = Stopwatch.StartNew();
var world = await Seeder.SeedAsync(admin, options);
seedWatch.Stop();
Console.WriteLine($"Seeded {world.Sites.Count} sites, {world.Rooms.Count} rooms, {world.Devices.Count} devices in {seedWatch.Elapsed.TotalSeconds:F1} s.");

var users = new List<VirtualClient>();
for (var i = 0; i < options.Users; i++)
{
    var client = await VirtualClient.SignInAsync(options.BaseUrl, options.Persona, json);
    if (client is null)
    {
        return 1;
    }

    users.Add(client);
}

var recorder = new Recorder();
var samples = new ConcurrentQueue<ResourceSample>();
using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(options.DurationSeconds));
Console.WriteLine($"Running {options.Users} virtual users for {options.DurationSeconds} s (think time {options.ThinkMs} ms) ...");

var sampler = Task.Run(() => ResourceSampler.RunAsync(admin, samples, stop.Token));
var runWatch = Stopwatch.StartNew();
await Task.WhenAll(users.Select((u, i) => Task.Run(() => Workload.RunUserAsync(u, world, recorder, options, i, stop.Token))));
runWatch.Stop();
await sampler;

var report = Report.Build(options, world, seedWatch.Elapsed, runWatch.Elapsed, recorder, samples.ToList());
Report.Print(report);
if (options.OutputPath is not null)
{
    await File.WriteAllTextAsync(options.OutputPath, JsonSerializer.Serialize(report, new JsonSerializerOptions(json) { WriteIndented = true }));
    Console.WriteLine($"Results written to {options.OutputPath}");
}

foreach (var u in users)
{
    u.Dispose();
}

return report.Overall.ErrorRate > options.MaxErrorRate ? 3 : 0;

internal sealed record HarnessOptions(
    Uri BaseUrl,
    string Persona,
    int Devices,
    int Users,
    int DurationSeconds,
    int ThinkMs,
    int SeedConcurrency,
    double MaxErrorRate,
    string RunLabel,
    string? OutputPath)
{
    public static HarnessOptions? Parse(string[] args)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i + 1 < args.Length; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                return null;
            }

            map[args[i][2..]] = args[i + 1];
        }

        string[] known = ["base-url", "persona", "devices", "users", "duration", "think-ms", "seed-concurrency", "max-error-rate", "out"];
        if (args.Length % 2 != 0 || map.Keys.Any(k => !known.Contains(k, StringComparer.OrdinalIgnoreCase)))
        {
            return null;
        }

        string Get(string key, string fallback) => map.TryGetValue(key, out var v) ? v : fallback;
        int GetInt(string key, int fallback, int min, int max) =>
            Math.Clamp(int.Parse(Get(key, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture), min, max);

        var stamp = DateTime.UtcNow.ToString("yyMMddHHmmss", CultureInfo.InvariantCulture);
        return new HarnessOptions(
            new Uri(Get("base-url", "http://localhost:5080")),
            Get("persona", "admin"),
            GetInt("devices", 1000, 10, 20000),
            GetInt("users", 10, 1, 100),
            GetInt("duration", 60, 5, 3600),
            GetInt("think-ms", 250, 0, 60000),
            GetInt("seed-concurrency", 8, 1, 32),
            double.Parse(Get("max-error-rate", "0.001"), CultureInfo.InvariantCulture),
            "LOADTEST-" + stamp,
            map.TryGetValue("out", out var output) ? output : null);
    }

    public static void PrintUsage() => Console.WriteLine(
        """
        Prosirius NOC load harness (development/test hosts only)

          dotnet run --project tools/Prosirius.Noc.LoadHarness -- [options]

          --base-url <url>          Default http://localhost:5080
          --persona <key>           Development sign-in persona with HierarchyManage (default admin)
          --devices <n>             Devices to seed (default 1000)
          --users <n>               Concurrent virtual users (default 10)
          --duration <seconds>      Load duration (default 60)
          --think-ms <ms>           Pause between a user's requests (default 250)
          --seed-concurrency <n>    Parallel seeding requests (default 8)
          --max-error-rate <0..1>   Exit code 3 when exceeded (default 0.001)
          --out <file.json>         Write the full result as JSON
        """);
}

internal sealed class VirtualClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly JsonSerializerOptions _json;
    private string _token = string.Empty;

    private VirtualClient(Uri baseUrl, JsonSerializerOptions json)
    {
        _json = json;
#pragma warning disable CA2000 // The handler is owned and disposed by the HttpClient.
        var handler = new SocketsHttpHandler { CookieContainer = new CookieContainer(), UseCookies = true, PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
#pragma warning restore CA2000
        _http = new HttpClient(handler, disposeHandler: true) { BaseAddress = baseUrl, Timeout = TimeSpan.FromSeconds(30) };
    }

    public static async Task<VirtualClient?> SignInAsync(Uri baseUrl, string persona, JsonSerializerOptions json)
    {
        var client = new VirtualClient(baseUrl, json);
        try
        {
            var status = await client._http.GetFromJsonAsync<JsonElement>("/api/auth/status", json);
            var mode = status.GetProperty("mode").GetString();
            if (!string.Equals(mode, "DevelopmentTest", StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"Refusing to run: the target reports sign-in mode '{mode}'. The harness only runs against development/test hosts.");
                client.Dispose();
                return null;
            }

            await client.RefreshTokenAsync();
            using var login = await client.SendAsync(HttpMethod.Post, "/api/auth/dev-login", new { key = persona });
            if (!login.IsSuccessStatusCode)
            {
                Console.Error.WriteLine($"Development sign-in as '{persona}' failed: {(int)login.StatusCode}.");
                client.Dispose();
                return null;
            }

            await client.RefreshTokenAsync();
            return client;
        }
        catch (HttpRequestException ex)
        {
            Console.Error.WriteLine($"Cannot reach {baseUrl}: {ex.Message}");
            client.Dispose();
            return null;
        }
    }

    private async Task RefreshTokenAsync()
    {
        var body = await _http.GetFromJsonAsync<JsonElement>("/api/auth/antiforgery", _json);
        _token = body.GetProperty("token").GetString() ?? string.Empty;
    }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: _json);
        }

        if (method != HttpMethod.Get)
        {
            request.Headers.Add("X-XSRF-TOKEN", _token);
        }

        return await _http.SendAsync(request, ct);
    }

    public async Task<T> PostAsync<T>(string path, object body)
    {
        using var response = await SendAsync(HttpMethod.Post, path, body);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"POST {path} returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }

        return (await response.Content.ReadFromJsonAsync<T>(_json))!;
    }

    public void Dispose() => _http.Dispose();
}

internal sealed record IdOnly(Guid Id);

internal sealed record World(Guid CustomerId, List<Guid> Sites, List<Guid> Rooms, List<Guid> Devices, string Label);

internal static class Seeder
{
    public static async Task<World> SeedAsync(VirtualClient admin, HarnessOptions o)
    {
        const int DevicesPerRoom = 10;
        const int RoomsPerSite = 25;
        var roomCount = Math.Max(1, (o.Devices + DevicesPerRoom - 1) / DevicesPerRoom);
        var siteCount = Math.Max(1, (roomCount + RoomsPerSite - 1) / RoomsPerSite);

        var customer = await admin.PostAsync<IdOnly>("/api/customers", new
        {
            name = $"{o.RunLabel} (load test, not a real customer)",
            code = o.RunLabel.Replace("LOADTEST-", "LT-", StringComparison.Ordinal),
            isActive = true,
            notes = "Created by tools/Prosirius.Noc.LoadHarness. Safe to delete.",
            timeZoneId = (string?)null,
        });

        var sites = new List<Guid>();
        for (var s = 0; s < siteCount; s++)
        {
            sites.Add((await admin.PostAsync<IdOnly>($"/api/customers/{customer.Id}/sites", new { name = $"{o.RunLabel} site {s + 1:D3}", address = (string?)null, notes = (string?)null })).Id);
        }

        var rooms = new ConcurrentBag<Guid>();
        await Parallel.ForEachAsync(Enumerable.Range(0, roomCount), new ParallelOptions { MaxDegreeOfParallelism = o.SeedConcurrency }, async (r, _) =>
        {
            var site = sites[r / RoomsPerSite];
            rooms.Add((await admin.PostAsync<IdOnly>($"/api/sites/{site}/rooms", new { name = $"{o.RunLabel} room {r + 1:D4}", floor = (string?)null, notes = (string?)null })).Id);
        });

        var roomList = rooms.ToList();
        var devices = new ConcurrentBag<Guid>();
        await Parallel.ForEachAsync(Enumerable.Range(0, o.Devices), new ParallelOptions { MaxDegreeOfParallelism = o.SeedConcurrency }, async (d, _) =>
        {
            var room = roomList[d % roomList.Count];
            devices.Add((await admin.PostAsync<IdOnly>($"/api/rooms/{room}/devices", new
            {
                name = $"LT-dev-{d + 1:D5}",
                manufacturer = (string?)null,
                model = (string?)null,
                serialNumber = (string?)null,
                category = (string?)null,
                notes = "Load-test hierarchy record.",
            })).Id);
        });

        return new World(customer.Id, sites, roomList, devices.ToList(), o.RunLabel);
    }
}

internal sealed class Recorder
{
    private readonly ConcurrentDictionary<string, ConcurrentBag<(double Ms, bool Ok)>> _results = new(StringComparer.Ordinal);

    public void Add(string kind, double ms, bool ok) => _results.GetOrAdd(kind, _ => []).Add((ms, ok));

    public IReadOnlyDictionary<string, List<(double Ms, bool Ok)>> Snapshot() =>
        _results.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.Ordinal);
}

internal static class Workload
{
    // Weighted request mix approximating NOC engineers browsing the dashboard and hierarchy, with occasional edits.
    private static readonly (string Kind, int Weight)[] Mix =
    [
        ("dashboard-summary", 25),
        ("customers-list", 10),
        ("sites-list", 10),
        ("rooms-list", 10),
        ("devices-list", 20),
        ("device-detail", 10),
        ("search", 10),
        ("device-update", 5),
    ];

    public static async Task RunUserAsync(VirtualClient client, World world, Recorder recorder, HarnessOptions o, int seed, CancellationToken stop)
    {
#pragma warning disable CA5394 // Workload selection, not security.
        var random = new Random(seed * 7919 + 17);
        var total = Mix.Sum(m => m.Weight);
        while (!stop.IsCancellationRequested)
        {
            var pick = random.Next(total);
            var kind = Mix.First(m => (pick -= m.Weight) < 0).Kind;
            var device = world.Devices[random.Next(world.Devices.Count)];
            var room = world.Rooms[random.Next(world.Rooms.Count)];
            var site = world.Sites[random.Next(world.Sites.Count)];
            var (method, path, body) = kind switch
            {
                "dashboard-summary" => (HttpMethod.Get, "/api/dashboard/summary", null),
                "customers-list" => (HttpMethod.Get, "/api/customers?search=LOADTEST&page=1&pageSize=50", null),
                "sites-list" => (HttpMethod.Get, $"/api/customers/{world.CustomerId}/sites?page=1&pageSize=50", null),
                "rooms-list" => (HttpMethod.Get, $"/api/sites/{site}/rooms?page=1&pageSize=50", null),
                "devices-list" => (HttpMethod.Get, $"/api/rooms/{room}/devices?page=1&pageSize=50", null),
                "device-detail" => (HttpMethod.Get, $"/api/devices/{device}", null),
                "search" => (HttpMethod.Get, $"/api/search?q=LT-dev-{random.Next(1, Math.Max(2, world.Devices.Count / 10)):D4}", null),
                _ => (HttpMethod.Put, $"/api/devices/{device}", (object?)new
                {
                    name = $"LT-dev-upd-{random.Next(1_000_000):D7}",
                    manufacturer = (string?)null,
                    model = (string?)null,
                    serialNumber = (string?)null,
                    category = (string?)null,
                    notes = "Load-test hierarchy record (updated).",
                }),
            };
#pragma warning restore CA5394

            var watch = Stopwatch.StartNew();
            var ok = false;
            try
            {
                using var response = await client.SendAsync(method, path, body, stop);
                await response.Content.LoadIntoBufferAsync(stop);
                ok = response.IsSuccessStatusCode;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                break;
            }
            catch (HttpRequestException)
            {
                ok = false;
            }

            recorder.Add(kind, watch.Elapsed.TotalMilliseconds, ok);
            if (o.ThinkMs > 0)
            {
                try
                {
                    await Task.Delay(o.ThinkMs, stop);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }
}

internal sealed record ResourceSample(DateTime Utc, long WorkingSetBytes, long ManagedHeapBytes, double ProcessorTimeSeconds, int ProcessorCount);

internal static class ResourceSampler
{
    public static async Task RunAsync(VirtualClient admin, ConcurrentQueue<ResourceSample> samples, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var response = await admin.SendAsync(HttpMethod.Get, "/api/system/status", ct: stop);
                if (response.IsSuccessStatusCode)
                {
                    var s = await response.Content.ReadFromJsonAsync<JsonElement>(stop);
                    samples.Enqueue(new ResourceSample(
                        DateTime.UtcNow,
                        s.GetProperty("workingSetBytes").GetInt64(),
                        s.GetProperty("managedHeapBytes").GetInt64(),
                        s.GetProperty("processorTimeSeconds").GetDouble(),
                        s.GetProperty("processorCount").GetInt32()));
                }

                await Task.Delay(TimeSpan.FromSeconds(5), stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (HttpRequestException)
            {
                // A missed sample is reported as fewer samples, never interpolated.
            }
        }
    }
}

internal sealed record LatencyStats(string Kind, int Count, int Errors, double ErrorRate, double P50Ms, double P95Ms, double P99Ms, double MaxMs, double RequestsPerSecond);

internal sealed record ResourceSummary(int Samples, double WorkingSetMinMb, double WorkingSetAvgMb, double WorkingSetMaxMb, double ManagedHeapMaxMb, double? CpuAveragePercentOfHost);

internal sealed record HarnessReport(
    string RunLabel,
    string BaseUrl,
    int Devices,
    int Users,
    int ThinkMs,
    double SeedSeconds,
    double RunSeconds,
    LatencyStats Overall,
    IReadOnlyList<LatencyStats> ByKind,
    ResourceSummary Resources);

internal static class Report
{
    public static HarnessReport Build(HarnessOptions o, World world, TimeSpan seed, TimeSpan run, Recorder recorder, List<ResourceSample> samples)
    {
        var snapshot = recorder.Snapshot();
        var byKind = snapshot.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => Stats(kv.Key, kv.Value, run)).ToList();
        var overall = Stats("all", snapshot.Values.SelectMany(v => v).ToList(), run);

        double? cpu = null;
        if (samples.Count >= 2)
        {
            var first = samples[0];
            var last = samples[^1];
            var wall = (last.Utc - first.Utc).TotalSeconds;
            if (wall > 0)
            {
                cpu = (last.ProcessorTimeSeconds - first.ProcessorTimeSeconds) / (wall * last.ProcessorCount) * 100;
            }
        }

        const double Mb = 1024 * 1024;
        var resources = samples.Count == 0
            ? new ResourceSummary(0, 0, 0, 0, 0, null)
            : new ResourceSummary(
                samples.Count,
                samples.Min(s => s.WorkingSetBytes) / Mb,
                samples.Average(s => s.WorkingSetBytes) / Mb,
                samples.Max(s => s.WorkingSetBytes) / Mb,
                samples.Max(s => s.ManagedHeapBytes) / Mb,
                cpu);

        return new HarnessReport(world.Label, o.BaseUrl.ToString(), world.Devices.Count, o.Users, o.ThinkMs, seed.TotalSeconds, run.TotalSeconds, overall, byKind, resources);
    }

    private static LatencyStats Stats(string kind, List<(double Ms, bool Ok)> results, TimeSpan run)
    {
        if (results.Count == 0)
        {
            return new LatencyStats(kind, 0, 0, 0, 0, 0, 0, 0, 0);
        }

        var sorted = results.Select(r => r.Ms).Order().ToArray();
        double Percentile(double p) => sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Length) - 1, 0, sorted.Length - 1)];
        var errors = results.Count(r => !r.Ok);
        return new LatencyStats(kind, results.Count, errors, (double)errors / results.Count, Percentile(0.50), Percentile(0.95), Percentile(0.99), sorted[^1], results.Count / run.TotalSeconds);
    }

    public static void Print(HarnessReport r)
    {
        var c = CultureInfo.InvariantCulture;
        Console.WriteLine();
        Console.WriteLine($"Run {r.RunLabel}: {r.Devices} devices, {r.Users} users, think {r.ThinkMs} ms, {r.RunSeconds:F0} s against {r.BaseUrl}");
        Console.WriteLine();
        Console.WriteLine("| Request | Count | Errors | p50 ms | p95 ms | p99 ms | max ms | req/s |");
        Console.WriteLine("|---|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var s in r.ByKind.Append(r.Overall))
        {
            Console.WriteLine(string.Format(c, "| {0} | {1} | {2} | {3:F1} | {4:F1} | {5:F1} | {6:F1} | {7:F1} |", s.Kind, s.Count, s.Errors, s.P50Ms, s.P95Ms, s.P99Ms, s.MaxMs, s.RequestsPerSecond));
        }

        Console.WriteLine();
        var cpu = r.Resources.CpuAveragePercentOfHost is { } v ? v.ToString("F1", c) + " %" : "n/a";
        Console.WriteLine(string.Format(c, "Server process ({0} samples): working set min/avg/max {1:F0}/{2:F0}/{3:F0} MB, managed heap max {4:F0} MB, CPU avg {5} of host", r.Resources.Samples, r.Resources.WorkingSetMinMb, r.Resources.WorkingSetAvgMb, r.Resources.WorkingSetMaxMb, r.Resources.ManagedHeapMaxMb, cpu));
        Console.WriteLine(string.Format(c, "Seeding took {0:F1} s.", r.SeedSeconds));
    }
}
