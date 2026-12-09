using Prosirius.Noc.Domain.Identity;

namespace Prosirius.Noc.Web.Hosting;

public enum AuthenticationMode
{
    /// <summary>Default. Nobody can sign in; the UI explains that Entra ID has not been configured.</summary>
    NotConfigured = 0,

    /// <summary>Microsoft Entra ID (OpenID Connect) for the Prosirius tenant.</summary>
    Entra = 1,

    /// <summary>Local test identities. Refused unless the environment is Development or Testing.</summary>
    DevelopmentTest = 2,
}

public sealed class NocAuthenticationOptions
{
    public const string SectionName = "Authentication";

    public AuthenticationMode Mode { get; set; } = AuthenticationMode.NotConfigured;

    /// <summary>Non-secret Entra group to fixed role mappings applied at start-up so the first administrator can sign in.</summary>
    public List<BootstrapMappingOptions> BootstrapGroupMappings { get; set; } = [];

    /// <summary>Development-test identities. Only read when Mode is DevelopmentTest.</summary>
    public List<DevelopmentUserOptions> DevelopmentUsers { get; set; } = [];

    /// <summary>Application username/password accounts (ADR 0010). Off unless enabled explicitly.</summary>
    public LocalAccountOptions LocalAccounts { get; set; } = new();
}

public sealed class LocalAccountOptions
{
    public bool Enabled { get; set; }

    /// <summary>Sign-in attempts allowed per client IP address per minute (in addition to per-account lockout).</summary>
    public int SignInAttemptsPerMinute { get; set; } = 10;
}

public sealed class BootstrapMappingOptions
{
    public string GroupObjectId { get; set; } = string.Empty;
    public FixedRole Role { get; set; }
    public string? Description { get; set; }
}

public sealed class DevelopmentUserOptions
{
    public string Key { get; set; } = string.Empty;
    public string ObjectId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public List<string> Groups { get; set; } = [];
}

/// <summary>Entra ID settings. The client credential is never read from appsettings files (see configuration.md).</summary>
public sealed class EntraOptions
{
    public const string SectionName = "Entra";

    public string Instance { get; set; } = "https://login.microsoftonline.com/";
    public string TenantId { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string CallbackPath { get; set; } = "/signin-oidc";

    /// <summary>Thumbprint of a certificate in LocalMachine\My (preferred credential).</summary>
    public string? ClientCertificateThumbprint { get; set; }

    /// <summary>Client secret, supplied only through an environment variable or protected store.</summary>
    public string? ClientSecret { get; set; }
}

public sealed class NocHostingOptions
{
    public const string SectionName = "Hosting";

    /// <summary>Directory for logs, data-protection keys and service state. Defaults to %ProgramData%\Prosirius\NOC.</summary>
    public string? DataDirectory { get; set; }

    /// <summary>Internal DNS name the service is published on, used for documentation and validation.</summary>
    public string? PublicHostName { get; set; }

    public string ResolveDataDirectory(string contentRoot, bool isDevelopmentLike) =>
        !string.IsNullOrWhiteSpace(DataDirectory)
            ? Environment.ExpandEnvironmentVariables(DataDirectory)
            : isDevelopmentLike
                ? Path.Combine(contentRoot, "data")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Prosirius", "NOC");
}
