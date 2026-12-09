using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Web;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Domain.Identity;
using Prosirius.Noc.Domain.Operations;
using Prosirius.Noc.Web.Endpoints;
using Prosirius.Noc.Web.Hosting;

namespace Prosirius.Noc.Web.Security;

public static class NocClaimTypes
{
    public const string ObjectId = "oid";
    public const string ObjectIdLong = "http://schemas.microsoft.com/identity/claims/objectidentifier";
    public const string TenantId = "tid";
    public const string TenantIdLong = "http://schemas.microsoft.com/identity/claims/tenantid";
    public const string Groups = "groups";
    public const string Name = "name";
    public const string PreferredUsername = "preferred_username";
    public const string AuthenticationMode = "noc_auth_mode";
    public const string SecurityStamp = "noc_ss";
}

public static class NocAuthentication
{
    public const string CookieName = "noc-auth";

    public static IServiceCollection AddNocAuthentication(this IServiceCollection services, IConfiguration configuration, NocAuthenticationOptions options, bool secureCookiesAlways)
    {
        if (options.Mode == AuthenticationMode.Entra)
        {
            var entra = configuration.GetSection(EntraOptions.SectionName).Get<EntraOptions>()!;
            // The cookie is the default scheme for authenticate, challenge and forbid. Entra and local-account
            // sessions (ADR 0010) both live in it. If OpenIdConnect were the default, it would only accept
            // cookies issued by an Entra sign-in, so local sessions would be anonymous. Unauthenticated
            // requests would also trigger an Entra metadata fetch. Only /auth/login challenges OpenIdConnect,
            // and it does so explicitly.
            services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddMicrosoftIdentityWebApp(
                    msal =>
                    {
                        msal.Instance = entra.Instance;
                        msal.TenantId = entra.TenantId;
                        msal.ClientId = entra.ClientId;
                        msal.CallbackPath = entra.CallbackPath;
                        msal.ClientCredentials = string.IsNullOrWhiteSpace(entra.ClientCertificateThumbprint)
                            ? [new CredentialDescription { SourceType = CredentialSource.ClientSecret, ClientSecret = entra.ClientSecret }]
                            : [new CredentialDescription { SourceType = CredentialSource.StoreWithThumbprint, CertificateStorePath = "LocalMachine/My", CertificateThumbprint = entra.ClientCertificateThumbprint }];
                    },
                    cookies => ConfigureCookie(cookies, secureCookiesAlways))
                // Authorization-code flow (PKCE), redeemed by MSAL with the client certificate. Without token
                // acquisition Microsoft.Identity.Web uses the implicit id_token flow, which the app registration
                // deliberately does not allow (deploy/windows/New-NocEntraApp.ps1). No downstream API scopes.
                .EnableTokenAcquisitionToCallDownstreamApi([])
                .AddInMemoryTokenCaches();

            services.Configure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, oidc =>
            {
                oidc.UsePkce = true;
                var previousValidated = oidc.Events.OnTokenValidated;
                oidc.Events.OnTokenValidated = async ctx =>
                {
                    await previousValidated(ctx);
                    if (ctx.Principal is { } principal)
                    {
                        if (principal.HasClaim(c => c.Type == "_claim_names" && c.Value.Contains("groups", StringComparison.Ordinal)))
                        {
                            ctx.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Authentication")
                                .LogWarning("Entra group overage detected; group-mapped roles are unavailable for this user. Assign groups to the application to avoid overage.");
                        }

                        await OnSignedInAsync(ctx.HttpContext, principal, "entra");
                    }
                };
                var previousRedirect = oidc.Events.OnRedirectToIdentityProvider;
                oidc.Events.OnRedirectToIdentityProvider = async ctx =>
                {
                    if (ctx.Request.Path.StartsWithSegments("/api"))
                    {
                        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        ctx.HandleResponse();
                        return;
                    }

                    await previousRedirect(ctx);
                };
                oidc.Events.OnRemoteFailure = async ctx =>
                {
                    await WriteSignInFailureAsync(ctx.HttpContext, "entra", ctx.Failure?.GetType().Name ?? "unknown");
                    ctx.Response.Redirect("/?signin=failed");
                    ctx.HandleResponse();
                };
            });
        }
        else
        {
            services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddCookie(cookies => ConfigureCookie(cookies, secureCookiesAlways));
        }

        return services;
    }

    private static void ConfigureCookie(CookieAuthenticationOptions cookies, bool secureAlways)
    {
        cookies.Cookie.Name = CookieName;
        cookies.Cookie.HttpOnly = true;
        cookies.Cookie.SameSite = SameSiteMode.Lax;
        cookies.Cookie.SecurePolicy = secureAlways ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        cookies.ExpireTimeSpan = TimeSpan.FromHours(8);
        cookies.SlidingExpiration = true;
        cookies.Events.OnRedirectToLogin = ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        cookies.Events.OnRedirectToAccessDenied = ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    }

    public static ExternalIdentity ToExternalIdentity(ClaimsPrincipal principal)
    {
        var objectId = principal.FindFirstValue(NocClaimTypes.ObjectId) ?? principal.FindFirstValue(NocClaimTypes.ObjectIdLong) ?? string.Empty;
        var tenant = principal.FindFirstValue(NocClaimTypes.TenantId) ?? principal.FindFirstValue(NocClaimTypes.TenantIdLong);
        var name = principal.FindFirstValue(NocClaimTypes.Name) ?? principal.Identity?.Name ?? objectId;
        var upn = principal.FindFirstValue(NocClaimTypes.PreferredUsername);
        var groups = principal.FindAll(NocClaimTypes.Groups).Select(c => c.Value).ToList();
        return new ExternalIdentity(objectId, tenant, name, upn, groups);
    }

    /// <summary>Provisions the application user and audits the successful sign-in.</summary>
    public static async Task OnSignedInAsync(HttpContext http, ClaimsPrincipal principal, string method)
    {
        var services = http.RequestServices;
        var identity = ToExternalIdentity(principal);
        var user = await services.GetRequiredService<UserProvisioningService>().UpsertOnSignInAsync(identity, http.RequestAborted);
        var access = await services.GetRequiredService<AccessResolver>().ResolveAsync(identity, http.RequestAborted);
        services.GetRequiredService<Infrastructure.Access.ScopedAccessState>().Set(access);
        await services.GetRequiredService<IAuditWriter>().WriteNowAsync(
            new AuditEntry(AuditCategories.Authentication, "sign-in", AuditOutcome.Success, "User", user.Id.ToString(), null,
                new { method, roles = access.Roles.Select(r => r.ToString()), groupCount = identity.GroupObjectIds.Count, disabled = user.IsDisabled }),
            http.RequestAborted);
    }

    public static Task WriteSignInFailureAsync(HttpContext http, string method, string reason) =>
        http.RequestServices.GetRequiredService<IAuditWriter>().WriteNowAsync(
            new AuditEntry(AuditCategories.Authentication, "sign-in", AuditOutcome.Failure, null, null, null, new { method, reason }),
            http.RequestAborted);

    /// <summary>Signs in a local (username/password) account. Every failure gets the same generic message.</summary>
    public static async Task<IResult> LocalSignInAsync(HttpContext http, LocalLoginRequest request)
    {
        var result = await http.RequestServices.GetRequiredService<LocalAccountService>().SignInAsync(request.UserName, request.Password, http.RequestAborted);
        if (result.Status != LocalSignInStatus.Succeeded)
        {
            // Lockout is not disclosed separately, so the response cannot be used to discover which user names exist.
            return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign-in failed.", detail: "The user name or password is incorrect, or the account is locked. After repeated failures, wait 15 minutes or ask an administrator.");
        }

        var claims = new List<Claim>
        {
            new(NocClaimTypes.ObjectId, result.ObjectId!),
            new(NocClaimTypes.Name, result.DisplayName!),
            new(NocClaimTypes.PreferredUsername, LocalAccount.NormaliseUserName(request.UserName)),
            new(NocClaimTypes.AuthenticationMode, LocalAccountService.AuthenticationMethod),
            new(NocClaimTypes.SecurityStamp, result.SecurityStamp!),
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme, NocClaimTypes.Name, null));
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        await OnSignedInAsync(http, principal, LocalAccountService.AuthenticationMethod);
        return Results.Ok(new { mustChangePassword = result.MustChangePassword });
    }

    /// <summary>Changes the signed-in local user's password and re-issues the session with the new security stamp.</summary>
    public static async Task<IResult> ChangeLocalPasswordAsync(HttpContext http, ChangePasswordRequest request)
    {
        if (http.User.FindFirstValue(NocClaimTypes.AuthenticationMode) != LocalAccountService.AuthenticationMethod)
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Only local accounts have a password here. Microsoft accounts change their password with Microsoft.");
        }

        var objectId = http.User.FindFirstValue(NocClaimTypes.ObjectId)!;
        var stamp = await http.RequestServices.GetRequiredService<LocalAccountService>().ChangeOwnPasswordAsync(objectId, request, http.RequestAborted);
        var claims = http.User.Claims.Where(c => c.Type != NocClaimTypes.SecurityStamp).Select(c => new Claim(c.Type, c.Value)).Append(new Claim(NocClaimTypes.SecurityStamp, stamp));
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme, NocClaimTypes.Name, null)));
        return Results.NoContent();
    }

    /// <summary>Signs in a configured development-test identity. Only mapped when the mode is DevelopmentTest.</summary>
    public static async Task<IResult> DevelopmentSignInAsync(HttpContext http, NocAuthenticationOptions options, string? key)
    {
        var user = options.DevelopmentUsers.FirstOrDefault(u => string.Equals(u.Key, key, StringComparison.Ordinal));
        if (user is null)
        {
            await WriteSignInFailureAsync(http, "development-test", "unknown development user");
            return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Unknown development user.");
        }

        var claims = new List<Claim>
        {
            new(NocClaimTypes.ObjectId, user.ObjectId),
            new(NocClaimTypes.Name, user.DisplayName),
            new(NocClaimTypes.AuthenticationMode, "development-test"),
        };
        claims.AddRange(user.Groups.Select(g => new Claim(NocClaimTypes.Groups, g)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme, NocClaimTypes.Name, null));
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        await OnSignedInAsync(http, principal, "development-test");
        return Results.NoContent();
    }
}

