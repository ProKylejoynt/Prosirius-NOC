using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.Extensions.Options;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Domain.Identity;
using Prosirius.Noc.Domain.Operations;

namespace Prosirius.Noc.Web.Security;

public sealed class PermissionRequirement(Permission permission) : IAuthorizationRequirement
{
    public Permission Permission { get; } = permission;
}

/// <summary>Builds "perm:{Permission}" policies on demand; every policy also requires an authenticated user.</summary>
public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public const string Prefix = "perm:";

    public static string PolicyName(Permission permission) => Prefix + permission;

    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(Prefix, StringComparison.Ordinal) && Enum.TryParse<Permission>(policyName[Prefix.Length..], out var permission))
        {
            return new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(permission)).Build();
        }

        return await base.GetPolicyAsync(policyName);
    }
}

/// <summary>Grants a permission requirement only when the server-resolved access context holds it.</summary>
public sealed class PermissionHandler(IHttpContextAccessor http) : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var access = http.HttpContext?.RequestServices.GetRequiredService<ICurrentAccess>().Current;
        if (access is { IsAuthenticated: true } && access.Has(requirement.Permission))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

/// <summary>Audits every denied (403) authorisation decision before returning the standard response.</summary>
public sealed class AuditingAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Forbidden)
        {
            var required = policy.Requirements.OfType<PermissionRequirement>().Select(r => r.Permission.ToString()).ToList();
            await context.RequestServices.GetRequiredService<IAuditWriter>().WriteNowAsync(
                new AuditEntry(AuditCategories.Authorization, "request.denied", AuditOutcome.Denied, "Endpoint", $"{context.Request.Method} {context.Request.Path}", null, new { required }),
                context.RequestAborted);
        }

        await _default.HandleAsync(next, context, policy, authorizeResult);
    }
}

public static class AuthorizationExtensions
{
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, Permission permission)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(PermissionPolicyProvider.PolicyName(permission));
}
