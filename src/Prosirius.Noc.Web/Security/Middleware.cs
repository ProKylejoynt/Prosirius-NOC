using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Domain.Identity;
using Prosirius.Noc.Infrastructure.Access;
using Serilog.Context;

namespace Prosirius.Noc.Web.Security;

/// <summary>Accepts a safe inbound X-Correlation-ID or creates one; echoes it and adds it to every log event.</summary>
public sealed partial class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-ID";

    public async Task InvokeAsync(HttpContext context)
    {
        var inbound = context.Request.Headers[HeaderName].ToString();
        var correlationId = SafeId().IsMatch(inbound) ? inbound : Guid.NewGuid().ToString("N");
        context.TraceIdentifier = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty("CorrelationId", correlationId))
        {
            await next(context);
        }
    }

    [GeneratedRegex("^[A-Za-z0-9\\-]{8,64}$")]
    private static partial Regex SafeId();
}

public sealed class HttpRequestInfo(IHttpContextAccessor accessor) : IRequestInfo
{
    public string? CorrelationId => accessor.HttpContext?.TraceIdentifier;

    public string? RemoteAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
}

/// <summary>Security headers for every response (CSP, framing, sniffing, referrer, permissions).</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; " +
        "connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self' https://login.microsoftonline.com; frame-ancestors 'none'";

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var h = context.Response.Headers;
            h["Content-Security-Policy"] = ContentSecurityPolicy;
            h["X-Content-Type-Options"] = "nosniff";
            h["X-Frame-Options"] = "DENY";
            h["Referrer-Policy"] = "no-referrer";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
            h["Cross-Origin-Opener-Policy"] = "same-origin";
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                h["Cache-Control"] = "no-store";
            }

            return Task.CompletedTask;
        });
        return next(context);
    }
}

/// <summary>Resolves roles, permissions and customer scope for the authenticated caller once per request.</summary>
public sealed class AccessContextMiddleware(RequestDelegate next)
{
    public const string MustChangePasswordItem = "noc:must-change-password";

    public async Task InvokeAsync(HttpContext context, ScopedAccessState state, AccessResolver resolver, LocalAccountService localAccounts)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var identity = NocAuthentication.ToExternalIdentity(context.User);
            var mustChangePassword = false;
            if (context.User.FindFirst(NocClaimTypes.AuthenticationMode)?.Value == LocalAccountService.AuthenticationMethod)
            {
                // Local sessions end when the password is changed or reset (security stamp) or the account is removed.
                var session = await localAccounts.GetSessionStateAsync(identity.ObjectId, context.User.FindFirst(NocClaimTypes.SecurityStamp)?.Value, context.RequestAborted);
                if (!session.Valid)
                {
                    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    context.User = new ClaimsPrincipal(new ClaimsIdentity());
                    await next(context);
                    return;
                }

                mustChangePassword = session.MustChangePassword;
            }

            if (!string.IsNullOrEmpty(identity.ObjectId))
            {
                var resolved = await resolver.ResolveAsync(identity, context.RequestAborted);
                if (mustChangePassword)
                {
                    // Until the temporary password is replaced the session carries no roles, permissions or customers.
                    context.Items[MustChangePasswordItem] = true;
                    resolved = new AccessContext(resolved.UserId, resolved.DisplayName, true, new HashSet<FixedRole>(), new HashSet<Permission>(), CustomerScope.None);
                }

                state.Set(resolved);
            }
        }

        await next(context);
    }
}

/// <summary>
/// CSRF protection for the cookie-authenticated API: every unsafe /api request must carry the antiforgery
/// request token in the X-XSRF-TOKEN header (fetched from /api/auth/antiforgery).
/// </summary>
public sealed class ApiAntiforgeryMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-XSRF-TOKEN";

    public async Task InvokeAsync(HttpContext context, IAntiforgery antiforgery)
    {
        var method = context.Request.Method;
        var unsafeMethod = !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method));
        if (unsafeMethod && context.Request.Path.StartsWithSegments("/api"))
        {
            if (!await antiforgery.IsRequestValidAsync(context))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new { title = "Missing or invalid anti-forgery token.", status = 400 });
                return;
            }
        }

        await next(context);
    }
}
