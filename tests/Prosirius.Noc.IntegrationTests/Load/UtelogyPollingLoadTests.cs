using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Monitoring;
using Prosirius.Noc.IntegrationTests.Infrastructure;
using Prosirius.Noc.Testing;

namespace Prosirius.Noc.IntegrationTests.Load;

/// <summary>
/// Polling load measurement (not part of the normal test run). Runs only when NOC_POLLING_LOAD is set, e.g.
/// <c>$env:NOC_POLLING_LOAD='1000,5000'</c>. Uses the TEST Utelogy fake through the real HTTP connector code,
/// reviewed discovery and PollingService against a throw-away SQLite database, and writes a report to
/// NOC_POLLING_LOAD_OUT (default: the test output). All data is synthetic and labelled TEST.
/// </summary>
public sealed class UtelogyPollingLoadTests
{
    private const int Polls = 5;

    [Fact]
    public async Task Polling_scales_to_thousands_of_assets()
    {
        var setting = Environment.GetEnvironmentVariable("NOC_POLLING_LOAD");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(setting), "Set NOC_POLLING_LOAD=1000,5000 to run the polling load measurement.");
        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture, $"Utelogy polling load ({DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC, {Environment.ProcessorCount} logical CPUs, SQLite, in-process fake over HttpMessageHandler)");
        report.AppendLine("assets | rooms | active alerts | discovery+apply s | poll 1 s | steady poll median s | steady poll max s | CPU s per steady poll | managed heap MB | DB MB");
        foreach (var size in setting!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(s => int.Parse(s, CultureInfo.InvariantCulture)))
        {
            report.AppendLine(await MeasureAsync(size));
        }

        var output = Environment.GetEnvironmentVariable("NOC_POLLING_LOAD_OUT");
        if (!string.IsNullOrWhiteSpace(output))
        {
            await File.WriteAllTextAsync(output, report.ToString(), TestContext.Current.CancellationToken);
        }

        TestContext.Current.SendDiagnosticMessage(report.ToString());
    }

    private static async Task<string> MeasureAsync(int assets)
    {
        await using var factory = new NocApiFactory();
        var world = await World.CreateAsync(factory);
        var fake = factory.Utelogy;
        var rooms = Math.Max(1, assets / 10);
        var now = DateTime.UtcNow;
        lock (fake.Alerts)
        {
            for (var r = 0; r < rooms; r++)
            {
                fake.Rooms.Add(UtelogyFake.Room(UtelogyFake.Id('r', r), $"TEST Room {r}", isReporting: r % 50 != 0));
            }

            for (var a = 0; a < assets; a++)
            {
                var assetId = UtelogyFake.Id('a', a);
                var roomId = UtelogyFake.Id('r', a % rooms);
                fake.Assets.Add(UtelogyFake.Asset(assetId, $"TEST Asset {a}", roomId));
                if (a % 10 == 0)
                {
                    fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('e', a), a % 20 == 0 ? "Critical" : "Warning", assetId, roomId, now.AddMinutes(-a % 120)));
                }
            }
        }

        var matrix = await world.Admin.GetJsonAsync<JsonElement>("/api/access/permission-matrix");
        var permissions = matrix.EnumerateArray().First(r => r.GetProperty("role").GetString() == "SystemAdministrator")
            .GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).Concat(["IntegrationsManage", "SecretsManage"]).Distinct().ToArray();
        await world.Admin.PutJsonAsync<JsonElement>("/api/access/permission-matrix/SystemAdministrator", new { permissions });
        using var admin = await factory.SignInAsync("admin");

        var secret = await admin.PostJsonAsync<JsonElement>("/api/secrets", new { name = "utelogy-load", purpose = "TEST", value = UtelogyFake.ApiKey });
        var secretId = secret.GetProperty("id").GetGuid();
        var instance = await admin.PostJsonAsync<JsonElement>("/api/integrations/instances", new { typeKey = "utelogy", name = "Utelogy load", isEnabled = false, credentialSecretId = secretId });
        var instanceId = instance.GetProperty("id").GetGuid();
        var mapping = await admin.PostJsonAsync<JsonElement>($"/api/integrations/instances/{instanceId}/mappings", new { customerId = world.A.Id, sourceTenantReference = UtelogyFake.AccountKey });
        var mappingId = mapping.GetProperty("id").GetGuid();
        await admin.PostJsonAsync<JsonElement>($"/api/integrations/mappings/{mappingId}/verify", new { });

        var discoveryWatch = Stopwatch.StartNew();
        var run = await admin.PostJsonAsync<JsonElement>($"/api/integrations/mappings/{mappingId}/discoveries", new { });
        var ids = run.GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ToArray();
        await admin.PostJsonAsync<JsonElement>($"/api/integrations/discoveries/{run.GetProperty("id").GetGuid()}/apply", new { approvedChangeIds = ids });
        discoveryWatch.Stop();
        Assert.Equal(assets + rooms, ids.Length);

        await admin.PutJsonAsync<JsonElement>($"/api/integrations/instances/{instanceId}", new { typeKey = "utelogy", name = "Utelogy load", isEnabled = true, credentialSecretId = secretId });

        var durations = new List<double>();
        var cpu = new List<double>();
        var process = Process.GetCurrentProcess();
        for (var i = 0; i < Polls; i++)
        {
            if (i == 2)
            {
                // Churn: clear a third of alerts and raise new ones so steady polls do real work.
                lock (fake.Alerts)
                {
                    foreach (var alert in fake.Alerts.Where((_, n) => n % 3 == 0))
                    {
                        alert["State"] = "History";
                    }

                    for (var a = 5; a < assets; a += 40)
                    {
                        fake.Alerts.Add(UtelogyFake.Alert(UtelogyFake.Id('f', a), "Warning", UtelogyFake.Id('a', a), UtelogyFake.Id('r', a % rooms), DateTime.UtcNow));
                    }
                }
            }

            process.Refresh();
            var cpuBefore = process.TotalProcessorTime;
            var watch = Stopwatch.StartNew();
            using (var scope = factory.Services.CreateScope())
            using (scope.ServiceProvider.GetRequiredService<ICustomerScopeAccessor>().BeginSystemScope("load test"))
            {
                var result = await scope.ServiceProvider.GetRequiredService<PollingService>().PollInstanceAsync(instanceId, TestContext.Current.CancellationToken);
                Assert.True(result.Succeeded, result.Error);
            }

            watch.Stop();
            process.Refresh();
            durations.Add(watch.Elapsed.TotalSeconds);
            cpu.Add((process.TotalProcessorTime - cpuBefore).TotalSeconds);
        }

        var summary = await admin.GetJsonAsync<JsonElement>("/api/dashboard/summary");
        Assert.Equal("Available", summary.GetProperty("deviceStatus").GetProperty("availability").GetProperty("state").GetString());

        var steady = durations.Skip(1).Order().ToList();
        var heapMb = GC.GetTotalMemory(forceFullCollection: true) / 1024d / 1024d;
        var dbMb = new FileInfo(factory.DatabasePath).Length / 1024d / 1024d;
        int active;
        lock (fake.Alerts)
        {
            active = fake.Alerts.Count(a => (string?)a["State"] == "Active");
        }

        return string.Create(CultureInfo.InvariantCulture,
            $"{assets} | {rooms} | {active} | {discoveryWatch.Elapsed.TotalSeconds:F1} | {durations[0]:F2} | {steady[steady.Count / 2]:F2} | {steady[^1]:F2} | {cpu.Skip(1).Average():F2} | {heapMb:F0} | {dbMb:F1}");
    }
}
