using Prosirius.Noc.Infrastructure.Persistence;

namespace Prosirius.Noc.Web.Hosting;

/// <summary>
/// Validates configuration before the host starts. Misconfiguration fails fast with an actionable message instead
/// of silently degrading security (for example HTTP in production, or test sign-in outside development).
/// </summary>
public static class StartupValidator
{
    public static readonly string[] DevelopmentLikeEnvironments = ["Development", "Testing"];

    /// <summary>
    /// File name of the ACL-protected configuration file in {DataDirectory}\config that may hold bootstrap secrets
    /// (database password, Entra client secret). It is the only accepted source for those values outside development:
    /// appsettings files are readable by anyone who can read the install folder, and machine or service environment
    /// variables are readable by ordinary local users.
    /// </summary>
    public const string ProtectedSecretsFileName = "secrets.json";

    public static string ProtectedSecretsPath(string dataDirectory) => Path.Combine(dataDirectory, "config", ProtectedSecretsFileName);

    public static bool IsDevelopmentLike(string environmentName) =>
        DevelopmentLikeEnvironments.Contains(environmentName, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<string> Validate(IConfiguration configuration, string environmentName)
    {
        var errors = new List<string>();
        var devLike = IsDevelopmentLike(environmentName);
        var auth = configuration.GetSection(NocAuthenticationOptions.SectionName).Get<NocAuthenticationOptions>() ?? new NocAuthenticationOptions();

        switch (auth.Mode)
        {
            case AuthenticationMode.DevelopmentTest when !devLike:
                errors.Add($"Authentication:Mode=DevelopmentTest is only permitted in Development or Testing (current environment: {environmentName}).");
                break;
            case AuthenticationMode.DevelopmentTest:
                foreach (var user in auth.DevelopmentUsers)
                {
                    if (string.IsNullOrWhiteSpace(user.Key) || string.IsNullOrWhiteSpace(user.ObjectId) || !user.ObjectId.StartsWith("dev-", StringComparison.Ordinal))
                    {
                        errors.Add("Each development user needs a Key and an ObjectId starting with 'dev-' so it can never collide with a real Entra object id.");
                    }
                }

                break;
            case AuthenticationMode.Entra:
                var entra = configuration.GetSection(EntraOptions.SectionName).Get<EntraOptions>() ?? new EntraOptions();
                errors.AddRange(ValidateEntra(entra));
                if (!devLike && !string.IsNullOrWhiteSpace(entra.ClientSecret) && !IsFromProtectedSecretsFile(configuration, "Entra:ClientSecret"))
                {
                    errors.Add($"Entra:ClientSecret must be supplied only through the protected {ProtectedSecretsFileName} (see docs/operations/configuration.md), or replaced by Entra:ClientCertificateThumbprint.");
                }

                break;
        }

        foreach (var mapping in auth.BootstrapGroupMappings)
        {
            var isDevGroup = mapping.GroupObjectId.StartsWith("dev-", StringComparison.Ordinal);
            if (!Guid.TryParse(mapping.GroupObjectId, out _) && !(devLike && isDevGroup))
            {
                errors.Add($"Bootstrap group mapping '{mapping.GroupObjectId}' must be an Entra group object id (GUID).");
            }

            if (!Enum.IsDefined(mapping.Role))
            {
                errors.Add($"Bootstrap group mapping '{mapping.GroupObjectId}' has an unknown role.");
            }
        }

        var db = configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>() ?? new DatabaseOptions();
        if (db.Provider == DatabaseProvider.Sqlite && !devLike && !db.AllowSqliteInProduction)
        {
            errors.Add("SQLite is a development/test database. Select the production provider approved in docs/adr/0004-database-selection.md.");
        }

        var connection = configuration.GetConnectionString("Noc");
        if (string.IsNullOrWhiteSpace(connection))
        {
            errors.Add("ConnectionStrings:Noc is not configured.");
        }
        else if (!devLike && ContainsInlinePassword(connection) && !IsFromProtectedSecretsFile(configuration, "ConnectionStrings:Noc"))
        {
            errors.Add($"ConnectionStrings:Noc contains an inline password outside the protected {ProtectedSecretsFileName}. Move the connection string there (see docs/operations/configuration.md).");
        }

        if (!devLike && !HasHttpsEndpoint(configuration))
        {
            errors.Add("No HTTPS endpoint is configured. Production must listen on HTTPS (Kestrel:Endpoints:Https); HTTP fallback is not allowed.");
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateEntra(EntraOptions entra)
    {
        var errors = new List<string>();
        if (!Uri.TryCreate(entra.Instance, UriKind.Absolute, out var instance) || instance.Scheme != Uri.UriSchemeHttps)
        {
            errors.Add("Entra:Instance must be an https URL such as https://login.microsoftonline.com/.");
        }

        if (!Guid.TryParse(entra.TenantId, out _))
        {
            errors.Add("Entra:TenantId must be the Prosirius tenant id (GUID). Multi-tenant values such as 'common' are not allowed.");
        }

        if (!Guid.TryParse(entra.ClientId, out _))
        {
            errors.Add("Entra:ClientId must be the application (client) id GUID.");
        }

        if (string.IsNullOrWhiteSpace(entra.CallbackPath) || !entra.CallbackPath.StartsWith('/'))
        {
            errors.Add("Entra:CallbackPath must be a relative path such as /signin-oidc.");
        }

        if (string.IsNullOrWhiteSpace(entra.ClientCertificateThumbprint) && string.IsNullOrWhiteSpace(entra.ClientSecret))
        {
            errors.Add("Entra needs a client credential: Entra:ClientCertificateThumbprint (preferred) or Entra:ClientSecret from a protected environment variable.");
        }

        return errors;
    }

    /// <summary>True only when the effective value of <paramref name="key"/> comes from the protected secrets file.</summary>
    public static bool IsFromProtectedSecretsFile(IConfiguration configuration, string key)
    {
        if (configuration is not IConfigurationRoot root)
        {
            return false;
        }

        var provider = root.Providers.Reverse().FirstOrDefault(p => p.TryGet(key, out _));
        return provider is FileConfigurationProvider file
            && string.Equals(Path.GetFileName(file.Source.Path), ProtectedSecretsFileName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContainsInlinePassword(string connectionString) =>
        connectionString.Split(';').Any(part =>
        {
            var kv = part.Split('=', 2);
            return kv.Length == 2 && kv[0].Trim().Replace(" ", string.Empty, StringComparison.Ordinal).ToLowerInvariant() is "password" or "pwd" && kv[1].Trim().Length > 0;
        });

    private static bool HasHttpsEndpoint(IConfiguration configuration)
    {
        var urls = new List<string?> { configuration["urls"], configuration["ASPNETCORE_URLS"], configuration["HTTPS_PORTS"] };
        urls.AddRange(configuration.GetSection("Kestrel:Endpoints").GetChildren().Select(e => e["Url"]));
        return urls.Any(u => u is not null && (u.Contains("https://", StringComparison.OrdinalIgnoreCase) || int.TryParse(u, out _)));
    }
}

