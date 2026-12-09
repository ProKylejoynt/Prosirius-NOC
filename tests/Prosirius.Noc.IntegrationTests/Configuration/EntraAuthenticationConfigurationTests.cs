using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Prosirius.Noc.Web.Hosting;
using Prosirius.Noc.Web.Security;

namespace Prosirius.Noc.IntegrationTests.Configuration;

/// <summary>
/// The app registration created by deploy/windows/New-NocEntraApp.ps1 disables implicit id_token issuance, so the
/// sign-in challenge must use the authorization-code flow with PKCE (redeemed with the client certificate).
/// Values are placeholders; nothing here contacts Entra.
/// </summary>
public sealed class EntraAuthenticationConfigurationTests
{
    [Fact]
    public void Entra_sign_in_uses_authorization_code_flow_with_pkce()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Entra:Instance"] = "https://login.microsoftonline.com/",
            ["Entra:TenantId"] = "00000000-0000-0000-0000-000000000001",
            ["Entra:ClientId"] = "00000000-0000-0000-0000-000000000002",
            ["Entra:CallbackPath"] = "/signin-oidc",
            ["Entra:ClientCertificateThumbprint"] = "0000000000000000000000000000000000000000",
        }).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddNocAuthentication(configuration, new NocAuthenticationOptions { Mode = AuthenticationMode.Entra }, secureCookiesAlways: true);

        using var provider = services.BuildServiceProvider();
        var oidc = provider.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(OpenIdConnectDefaults.AuthenticationScheme);

        Assert.Equal(OpenIdConnectResponseType.Code, oidc.ResponseType);
        Assert.True(oidc.UsePkce);
        Assert.Equal("/signin-oidc", oidc.CallbackPath.Value);
    }
}
