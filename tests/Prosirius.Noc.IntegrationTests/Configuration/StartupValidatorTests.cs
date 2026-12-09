using Microsoft.Extensions.Configuration;
using Prosirius.Noc.Web.Hosting;

namespace Prosirius.Noc.IntegrationTests.Configuration;

public sealed class StartupValidatorTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    private static readonly (string, string?)[] ValidProduction =
    [
        ("Database:Provider", "PostgreSql"),
        ("ConnectionStrings:Noc", "Host=db;Database=noc;Username=noc"),
        ("Kestrel:Endpoints:Https:Url", "https://noc.prosirius.internal:443"),
    ];

    [Fact]
    public void Valid_production_configuration_with_auth_not_configured_passes() =>
        Assert.Empty(StartupValidator.Validate(Config(ValidProduction), "Production"));

    [Fact]
    public void Development_test_sign_in_is_refused_in_production()
    {
        var errors = StartupValidator.Validate(Config([.. ValidProduction, ("Authentication:Mode", "DevelopmentTest")]), "Production");
        Assert.Contains(errors, e => e.Contains("DevelopmentTest", StringComparison.Ordinal));
    }

    [Fact]
    public void Http_only_production_is_refused()
    {
        var errors = StartupValidator.Validate(Config(("Database:Provider", "PostgreSql"), ("ConnectionStrings:Noc", "Host=db"), ("urls", "http://*:80")), "Production");
        Assert.Contains(errors, e => e.Contains("HTTPS", StringComparison.Ordinal));
    }

    [Fact]
    public void Sqlite_is_refused_in_production_without_an_approved_adr_override()
    {
        var errors = StartupValidator.Validate(Config(("Database:Provider", "Sqlite"), ("ConnectionStrings:Noc", "Data Source=x.db"), ("Kestrel:Endpoints:Https:Url", "https://x")), "Production");
        Assert.Contains(errors, e => e.Contains("SQLite", StringComparison.Ordinal));
    }

    [Fact]
    public void Inline_database_password_is_refused_in_production()
    {
        var errors = StartupValidator.Validate(Config(("Database:Provider", "PostgreSql"), ("ConnectionStrings:Noc", "Host=db;Password=hunter2"), ("Kestrel:Endpoints:Https:Url", "https://x")), "Production"); // secret-scan: allow (fake value)
        Assert.Contains(errors, e => e.Contains("inline password", StringComparison.Ordinal));
    }

    [Fact]
    public void Missing_connection_string_is_reported() =>
        Assert.Contains(StartupValidator.Validate(Config(("Database:Provider", "PostgreSql"), ("Kestrel:Endpoints:Https:Url", "https://x")), "Production"), e => e.Contains("ConnectionStrings:Noc", StringComparison.Ordinal));

    [Fact]
    public void Non_guid_bootstrap_group_is_refused_in_production()
    {
        var errors = StartupValidator.Validate(Config([.. ValidProduction, ("Authentication:BootstrapGroupMappings:0:GroupObjectId", "dev-group-sysadmin"), ("Authentication:BootstrapGroupMappings:0:Role", "SystemAdministrator")]), "Production");
        Assert.Contains(errors, e => e.Contains("Bootstrap", StringComparison.Ordinal));
    }

    [Fact]
    public void Development_users_must_use_dev_prefixed_object_ids()
    {
        var errors = StartupValidator.Validate(Config(("Authentication:Mode", "DevelopmentTest"), ("ConnectionStrings:Noc", "Data Source=x.db"), ("Authentication:DevelopmentUsers:0:Key", "a"), ("Authentication:DevelopmentUsers:0:ObjectId", "0b1c0f4e-0000-0000-0000-000000000000")), "Development");
        Assert.Contains(errors, e => e.Contains("dev-", StringComparison.Ordinal));
    }
}

public sealed class EntraConfigurationTests
{
    private static EntraOptions Valid() => new()
    {
        Instance = "https://login.microsoftonline.com/",
        TenantId = "6f1d3c1e-1111-4a4a-9b9b-123456789abc",
        ClientId = "8c2a7e9f-2222-4b4b-8c8c-abcdef123456",
        CallbackPath = "/signin-oidc",
        ClientCertificateThumbprint = "ABCDEF0123456789ABCDEF0123456789ABCDEF01",
    };

    [Fact]
    public void Valid_entra_configuration_passes() => Assert.Empty(StartupValidator.ValidateEntra(Valid()));

    [Theory]
    [InlineData("common")]
    [InlineData("organizations")]
    [InlineData("")]
    public void Tenant_must_be_a_single_tenant_guid(string tenant)
    {
        var options = Valid();
        options.TenantId = tenant;
        Assert.Contains(StartupValidator.ValidateEntra(options), e => e.Contains("TenantId", StringComparison.Ordinal));
    }

    [Fact]
    public void Client_id_must_be_a_guid()
    {
        var options = Valid();
        options.ClientId = "my-app";
        Assert.Contains(StartupValidator.ValidateEntra(options), e => e.Contains("ClientId", StringComparison.Ordinal));
    }

    [Fact]
    public void Instance_must_be_https()
    {
        var options = Valid();
        options.Instance = "http://login.microsoftonline.com/";
        Assert.Contains(StartupValidator.ValidateEntra(options), e => e.Contains("Instance", StringComparison.Ordinal));
    }

    [Fact]
    public void A_client_credential_is_required()
    {
        var options = Valid();
        options.ClientCertificateThumbprint = null;
        options.ClientSecret = null;
        Assert.Contains(StartupValidator.ValidateEntra(options), e => e.Contains("credential", StringComparison.Ordinal));
    }

    [Fact]
    public void Entra_mode_with_placeholder_configuration_fails_startup_validation()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Mode"] = "Entra",
            ["ConnectionStrings:Noc"] = "Data Source=x.db",
        }).Build();
        Assert.NotEmpty(StartupValidator.Validate(config, "Development"));
    }

    [Fact]
    public void Database_password_is_accepted_only_from_the_protected_secrets_file()
    {
        var dir = Directory.CreateTempSubdirectory("noc-secrets-").FullName;
        try
        {
            var https = new Dictionary<string, string?> { ["Database:Provider"] = "PostgreSql", ["Kestrel:Endpoints:Https:Url"] = "https://x" };
            const string json = """{ "ConnectionStrings": { "Noc": "Host=db;Username=noc;Password=from-file" } }"""; // secret-scan: allow (fake value)

            var appsettings = Path.Combine(dir, "appsettings.Production.json");
            File.WriteAllText(appsettings, json);
            var fromAppsettings = new ConfigurationBuilder().AddInMemoryCollection(https).AddJsonFile(appsettings).Build();
            Assert.Contains(StartupValidator.Validate(fromAppsettings, "Production"), e => e.Contains("inline password", StringComparison.Ordinal));

            var secrets = StartupValidator.ProtectedSecretsPath(dir);
            Directory.CreateDirectory(Path.GetDirectoryName(secrets)!);
            File.WriteAllText(secrets, json);
            var fromSecrets = new ConfigurationBuilder().AddInMemoryCollection(https).AddJsonFile(appsettings).AddJsonFile(secrets).Build();
            Assert.Empty(StartupValidator.Validate(fromSecrets, "Production"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Entra_client_secret_outside_the_protected_file_is_refused_in_production()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:Provider"] = "PostgreSql",
            ["ConnectionStrings:Noc"] = "Host=db;Database=noc;Username=noc",
            ["Kestrel:Endpoints:Https:Url"] = "https://x",
            ["Authentication:Mode"] = "Entra",
            ["Entra:TenantId"] = Guid.NewGuid().ToString(),
            ["Entra:ClientId"] = Guid.NewGuid().ToString(),
            ["Entra:ClientSecret"] = "not-in-the-protected-file",
        }).Build();
        Assert.Contains(StartupValidator.Validate(config, "Production"), e => e.Contains("Entra:ClientSecret", StringComparison.Ordinal));
    }
}
