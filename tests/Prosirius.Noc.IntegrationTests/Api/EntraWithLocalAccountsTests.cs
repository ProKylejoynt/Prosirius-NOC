using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.IntegrationTests.Infrastructure;

namespace Prosirius.Noc.IntegrationTests.Api;

/// <summary>
/// Production runs with Microsoft sign-in (Entra) and local accounts together (ADR 0010). A local-account session must
/// authenticate in that mode too, while unauthenticated API calls still get 401 rather than a redirect to Microsoft.
/// Entra values are placeholders; no request reaches Entra.
/// </summary>
public sealed class EntraWithLocalAccountsTests
{
    private const string Password = "entra-mode-local-pass-1"; // secret-scan: allow (fake value)

    private static NocApiFactory CreateFactory() => new()
    {
        Overrides = new Dictionary<string, string?>
        {
            ["Authentication:Mode"] = "Entra",
            ["Entra:Instance"] = "https://login.microsoftonline.com/",
            ["Entra:TenantId"] = "00000000-0000-0000-0000-000000000001",
            ["Entra:ClientId"] = "00000000-0000-0000-0000-000000000002",
            ["Entra:CallbackPath"] = "/signin-oidc",
            ["Entra:ClientCertificateThumbprint"] = "0000000000000000000000000000000000000000",
        },
    };

    [Fact]
    public async Task Local_account_session_is_authenticated_when_microsoft_sign_in_is_configured()
    {
        await using var factory = CreateFactory();
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<LocalAccountService>()
                .CreateBootstrapAdministratorAsync("entra-local-admin", "TEST Entra-mode local admin", Password, CancellationToken.None);
        }

        var (response, client) = await factory.LocalSignInAsync("entra-local-admin", Password);
        Assert.True(response.IsSuccessStatusCode, $"local-login returned {(int)response.StatusCode}");
        using (client)
        {
            var me = await client!.GetJsonAsync<JsonElement>("/api/auth/me");
            Assert.Equal("local", me.GetProperty("authenticationMethod").GetString());
            Assert.Contains("SystemAdministrator", me.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));

            var status = await client.GetJsonAsync<JsonElement>("/api/auth/status");
            Assert.Equal("Entra", status.GetProperty("mode").GetString());
            Assert.True(status.GetProperty("isAuthenticated").GetBoolean());
        }
    }

    [Fact]
    public async Task Anonymous_api_call_gets_401_not_a_redirect_to_microsoft()
    {
        await using var factory = CreateFactory();
        using var anonymous = factory.CreateAnonymousClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/auth/me")).StatusCode);
    }
}
