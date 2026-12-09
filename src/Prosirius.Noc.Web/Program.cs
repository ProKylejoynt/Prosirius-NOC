using System.Reflection;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Prosirius.Noc.Application;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Connectors.Utelogy;
using Prosirius.Noc.Infrastructure;
using Prosirius.Noc.Infrastructure.Persistence;
using Prosirius.Noc.Web.Background;
using Prosirius.Noc.Web.Endpoints;
using Prosirius.Noc.Web.Hosting;
using Prosirius.Noc.Web.Security;
using Serilog;
using Serilog.Formatting.Compact;

const string ServiceName = "ProsiriusNoc";
var migrateOnly = args.Contains("--migrate", StringComparer.OrdinalIgnoreCase);

// --create-local-admin <user-name>: one-shot console command that creates the first local System Administrator.
// The password is typed by the operator at the console (never an argument, never logged).
var createAdminIndex = Array.FindIndex(args, a => string.Equals(a, "--create-local-admin", StringComparison.OrdinalIgnoreCase));
var createAdminUserName = createAdminIndex >= 0 && createAdminIndex + 1 < args.Length ? args[createAdminIndex + 1] : null;
var oneShot = migrateOnly || createAdminIndex >= 0;
var hostArgs = args.Where((a, i) => !string.Equals(a, "--migrate", StringComparison.OrdinalIgnoreCase) && i != createAdminIndex && !(createAdminIndex >= 0 && i == createAdminIndex + 1)).ToArray();

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = hostArgs,
    ContentRootPath = Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : null,
});
builder.Host.UseWindowsService(o => o.ServiceName = ServiceName);
builder.Configuration.AddEnvironmentVariables(prefix: "NOC_");

var environmentName = builder.Environment.EnvironmentName;
var devLike = StartupValidator.IsDevelopmentLike(environmentName);
var hosting = builder.Configuration.GetSection(NocHostingOptions.SectionName).Get<NocHostingOptions>() ?? new NocHostingOptions();
var dataDirectory = hosting.ResolveDataDirectory(builder.Environment.ContentRootPath, devLike);

// Bootstrap secrets (database password, Entra client secret) come only from this ACL-protected file; it is added
// last so it wins over appsettings and environment variables. See docs/adr/0006-secret-storage.md.
builder.Configuration.AddJsonFile(StartupValidator.ProtectedSecretsPath(dataDirectory), optional: true, reloadOnChange: false);

var configErrors = StartupValidator.Validate(builder.Configuration, environmentName);
if (configErrors.Count > 0)
{
    // A Windows service has no console, so the reasons are also written where an operator will look. They name
    // settings, never their values.
    try
    {
        var startupLog = Path.Combine(dataDirectory, "logs", "startup-errors.log");
        Directory.CreateDirectory(Path.GetDirectoryName(startupLog)!);
        File.AppendAllText(startupLog, $"{DateTime.UtcNow:O} Configuration is invalid ({environmentName}):{Environment.NewLine}{string.Join(Environment.NewLine, configErrors.Select(e => " - " + e))}{Environment.NewLine}");
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        // Fall through to the exception below; stderr still carries the message.
    }

    throw new InvalidOperationException("Configuration is invalid:" + Environment.NewLine + string.Join(Environment.NewLine, configErrors.Select(e => " - " + e)));
}

Directory.CreateDirectory(dataDirectory);
var authOptions = builder.Configuration.GetSection(NocAuthenticationOptions.SectionName).Get<NocAuthenticationOptions>() ?? new NocAuthenticationOptions();
var dbOptions = builder.Configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>() ?? new DatabaseOptions();
if (dbOptions.Provider == DatabaseProvider.Sqlite)
{
    // Relative SQLite paths resolve against the content root, never the caller's working directory.
    var sqlite = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(builder.Configuration.GetConnectionString(InfrastructureServiceCollectionExtensions.ConnectionStringName));
    if (!string.IsNullOrEmpty(sqlite.DataSource) && sqlite.DataSource != ":memory:" && !Path.IsPathRooted(sqlite.DataSource) && sqlite.Mode != Microsoft.Data.Sqlite.SqliteOpenMode.Memory)
    {
        sqlite.DataSource = Path.Combine(builder.Environment.ContentRootPath, sqlite.DataSource);
        Directory.CreateDirectory(Path.GetDirectoryName(sqlite.DataSource)!);
        builder.Configuration["ConnectionStrings:" + InfrastructureServiceCollectionExtensions.ConnectionStringName] = sqlite.ToString();
    }
}

// ---- Logging: structured JSON files under the data directory plus console. Secrets are never logged. ----
builder.Services.AddSerilog((services, logger) => logger
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Application", "Prosirius.Noc")
    .WriteTo.Console()
    .WriteTo.File(new CompactJsonFormatter(), Path.Combine(dataDirectory, "logs", "noc-.json"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30, fileSizeLimitBytes: 50_000_000, rollOnFileSizeLimit: true));

// ---- Services ----
builder.Services.AddNocApplication();
builder.Services.AddNocInfrastructure(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IRequestInfo, HttpRequestInfo>();
builder.Services.AddSingleton<SchedulerState>();

// Connectors implemented from verified documentation (docs/integrations/*.md). Each is a singleton holding one
// pooled HttpClient; ConnectorCatalog exposes only these as implemented.
builder.Services.AddSingleton(new UtelogyConnectorOptions());
builder.Services.AddSingleton<IMonitoringConnector>(sp => new UtelogyConnector(
    sp.GetRequiredService<UtelogyConnectorOptions>(),
    sp.GetRequiredService<TimeProvider>(),
    sp.GetRequiredService<ILogger<UtelogyConnector>>()));
builder.Services.AddScoped<SystemStatusService>();
builder.Services.AddSingleton(new NocRuntimeInfo
{
    ServiceName = ServiceName,
    Version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0",
    EnvironmentName = environmentName,
    DataDirectory = dataDirectory,
    AuthenticationMode = authOptions.Mode.ToString(),
    DatabaseProvider = dbOptions.Provider.ToString(),
});

var keyRing = builder.Services.AddDataProtection()
    .SetApplicationName("Prosirius.Noc")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDirectory, "keys")));
if (OperatingSystem.IsWindows() && !devLike)
{
    keyRing.ProtectKeysWithDpapi(protectToLocalMachine: true);
}

builder.Services.AddNocAuthentication(builder.Configuration, authOptions, secureCookiesAlways: !devLike);
builder.Services.AddNocRateLimits(authOptions.LocalAccounts);
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddScoped<IAuthorizationHandler, PermissionHandler>();
builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationMiddlewareResultHandler, AuditingAuthorizationResultHandler>();
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddAntiforgery(o =>
{
    o.HeaderName = ApiAntiforgeryMiddleware.HeaderName;
    o.Cookie.Name = "noc-xsrf";
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = devLike ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
});

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.MaxDepth = 32;
});
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<NocExceptionHandler>();
builder.Services.AddHealthChecks().AddDbContextCheck<NocDbContext>("database", tags: ["ready"]);
builder.Services.Configure<HostOptions>(o =>
{
    o.ShutdownTimeout = TimeSpan.FromSeconds(30);
    o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore;
});
builder.Services.Configure<ForwardedHeadersOptions>(o => o.ForwardedHeaders = ForwardedHeaders.None);
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 1_048_576);

if (!oneShot)
{
    builder.Services.AddHostedService<ServiceLifecycleMonitor>();
    // Monitoring:SchedulerEnabled=false is only for automated tests that drive polling directly.
    if (builder.Configuration.GetValue("Monitoring:SchedulerEnabled", true))
    {
        builder.Services.AddHostedService<MonitoringSchedulerService>();
    }
}

var app = builder.Build();

// ---- Database: migrate when configured (development) or when run with --migrate; always seed reference data. ----
var bootstrap = authOptions.BootstrapGroupMappings.Select(m => new BootstrapGroupMapping(m.GroupObjectId, m.Role, m.Description)).ToList();
await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<DatabaseInitializer>()
        .InitializeAsync(migrateOnly || dbOptions.ApplyMigrationsOnStartup, bootstrap, CancellationToken.None);
}

if (migrateOnly)
{
    Log.Information("Database migrations applied; exiting (--migrate).");
    return;
}

if (createAdminIndex >= 0)
{
    Environment.ExitCode = await LocalAdminCommand.RunAsync(app.Services, authOptions, createAdminUserName);
    return;
}

// ---- Pipeline ----
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseExceptionHandler();
app.UseMiddleware<SecurityHeadersMiddleware>();
if (!devLike)
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseSerilogRequestLogging(o => o.GetLevel = (http, _, ex) => ex is not null || http.Response.StatusCode >= 500 ? Serilog.Events.LogEventLevel.Error : Serilog.Events.LogEventLevel.Debug);
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseMiddleware<AccessContextMiddleware>();
app.UseMiddleware<ApiAntiforgeryMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") }).AllowAnonymous();
app.MapNocApi(authOptions);
app.MapFallback("/api/{**path}", () => Results.NotFound()).AllowAnonymous();
app.MapFallbackToFile("index.html").AllowAnonymous();

await app.RunAsync();

/// <summary>Entry point marker for WebApplicationFactory in integration tests.</summary>
public partial class Program;
