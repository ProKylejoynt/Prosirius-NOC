using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Connectors.Utelogy;
using Prosirius.Noc.Testing;

namespace Prosirius.Noc.IntegrationTests.Infrastructure;

/// <summary>
/// Hosts the real application in the "Testing" environment with a throw-away SQLite database and
/// development-test identities. No production configuration, secrets or external services are used.
/// </summary>
public sealed class NocApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Settings that replace the defaults below (for configuration-specific tests). Read when the host is built.</summary>
    public IReadOnlyDictionary<string, string?> Overrides { get; init; } = new Dictionary<string, string?>();

    public static readonly string[] Personas = ["admin", "admin2", "manager", "senior", "engineer", "engineer2", "readonly", "customer"];

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "noc-tests", Guid.NewGuid().ToString("N"));

    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public string DatabasePath => Path.Combine(_directory, "noc-test.db");

    /// <summary>
    /// The Utelogy connector in tests talks to this in-memory fake (synthetic TEST fixtures), never to the network.
    /// The scheduler is off so tests drive polling deterministically through <c>PollingService</c>.
    /// </summary>
    public UtelogyFake Utelogy { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_directory);
        var settings = new Dictionary<string, string?>
        {
            ["Database:Provider"] = "Sqlite",
            ["Database:ApplyMigrationsOnStartup"] = "true",
            ["ConnectionStrings:Noc"] = $"Data Source={DatabasePath}",
            ["Hosting:DataDirectory"] = _directory,
            ["Authentication:Mode"] = "DevelopmentTest",
            ["Authentication:LocalAccounts:Enabled"] = "true",
            ["Authentication:LocalAccounts:SignInAttemptsPerMinute"] = "1000",
            ["Monitoring:SchedulerEnabled"] = "false",
        };

        var groups = new (string Group, string Role)[]
        {
            ("dev-group-sysadmin", "SystemAdministrator"), ("dev-group-manager", "NocManager"), ("dev-group-senior", "SeniorNocEngineer"),
            ("dev-group-engineer", "NocEngineer"), ("dev-group-readonly", "ReadOnlyUser"), ("dev-group-customer", "CustomerUser"),
        };
        for (var i = 0; i < groups.Length; i++)
        {
            settings[$"Authentication:BootstrapGroupMappings:{i}:GroupObjectId"] = groups[i].Group;
            settings[$"Authentication:BootstrapGroupMappings:{i}:Role"] = groups[i].Role;
        }

        var users = new (string Key, string Group)[]
        {
            ("admin", "dev-group-sysadmin"), ("admin2", "dev-group-sysadmin"), ("manager", "dev-group-manager"), ("senior", "dev-group-senior"),
            ("engineer", "dev-group-engineer"), ("engineer2", "dev-group-engineer"), ("readonly", "dev-group-readonly"), ("customer", "dev-group-customer"),
        };
        for (var i = 0; i < users.Length; i++)
        {
            settings[$"Authentication:DevelopmentUsers:{i}:Key"] = users[i].Key;
            settings[$"Authentication:DevelopmentUsers:{i}:ObjectId"] = $"dev-test-{users[i].Key}";
            settings[$"Authentication:DevelopmentUsers:{i}:DisplayName"] = $"TEST {users[i].Key}";
            settings[$"Authentication:DevelopmentUsers:{i}:Groups:0"] = users[i].Group;
        }

        foreach (var (key, value) in Overrides)
        {
            settings[key] = value;
        }

        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IMonitoringConnector>();
            services.AddSingleton<IMonitoringConnector>(sp => new UtelogyConnector(
                Utelogy,
                false,
                new UtelogyConnectorOptions { RetryBaseDelay = TimeSpan.FromMilliseconds(1), MaxRetryAfter = TimeSpan.FromMilliseconds(5) },
                sp.GetRequiredService<TimeProvider>(),
                NullLogger<UtelogyConnector>.Instance));
        });
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }
    }

    /// <summary>Signs in a persona and returns a client that sends the anti-forgery header on every request.</summary>
    public async Task<ApiClient> SignInAsync(string persona)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var preToken = await GetTokenAsync(client);
        using var login = new HttpRequestMessage(HttpMethod.Post, "/api/auth/dev-login") { Content = JsonContent.Create(new { key = persona }) };
        login.Headers.Add("X-XSRF-TOKEN", preToken);
        var response = await client.SendAsync(login);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        // Anti-forgery tokens are bound to the signed-in identity, so fetch a fresh one.
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", await GetTokenAsync(client));
        return new ApiClient(client);
    }

    /// <summary>Signs in with a local account. Returns the response and, on success, a client with the anti-forgery header.</summary>
    public async Task<(HttpResponseMessage Response, ApiClient? Client)> LocalSignInAsync(string userName, string password)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var preToken = await GetTokenAsync(client);
        using var login = new HttpRequestMessage(HttpMethod.Post, "/api/auth/local-login") { Content = JsonContent.Create(new { userName, password }) };
        login.Headers.Add("X-XSRF-TOKEN", preToken);
        var response = await client.SendAsync(login);
        if (!response.IsSuccessStatusCode)
        {
            client.Dispose();
            return (response, null);
        }

        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", await GetTokenAsync(client));
        return (response, new ApiClient(client));
    }

    public HttpClient CreateAnonymousClient() => CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });

    private static async Task<string> GetTokenAsync(HttpClient client)
    {
        var body = await client.GetFromJsonAsync<JsonElement>("/api/auth/antiforgery");
        return body.GetProperty("token").GetString()!;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            try
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
                // Temp directory clean-up is best effort.
            }
        }
    }
}

public sealed class ApiClient(HttpClient http) : IDisposable
{
    public HttpClient Http { get; } = http;

    public Task<HttpResponseMessage> GetAsync(string url) => Http.GetAsync(url);

    public Task<HttpResponseMessage> PostAsync(string url, object body) => Http.PostAsJsonAsync(url, body, NocApiFactory.Json);

    public Task<HttpResponseMessage> PutAsync(string url, object body) => Http.PutAsJsonAsync(url, body, NocApiFactory.Json);

    public Task<HttpResponseMessage> DeleteAsync(string url) => Http.DeleteAsync(url);

    public async Task<T> GetJsonAsync<T>(string url)
    {
        var response = await Http.GetAsync(url);
        Assert.True(response.IsSuccessStatusCode, $"GET {url} returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(NocApiFactory.Json))!;
    }

    public async Task<T> PostJsonAsync<T>(string url, object body)
    {
        var response = await PostAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, $"POST {url} returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(NocApiFactory.Json))!;
    }

    public async Task<T> PutJsonAsync<T>(string url, object body)
    {
        var response = await PutAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, $"PUT {url} returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(NocApiFactory.Json))!;
    }

    public void Dispose() => Http.Dispose();
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<NocApiFactory>
{
    public const string Name = "api";
}

