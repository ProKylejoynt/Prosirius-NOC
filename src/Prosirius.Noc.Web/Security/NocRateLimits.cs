using System.Threading.RateLimiting;
using Prosirius.Noc.Web.Hosting;

namespace Prosirius.Noc.Web.Security;

/// <summary>Per-client-IP rate limits for credential endpoints (complements per-account lockout).</summary>
public static class NocRateLimits
{
    public const string SignIn = "sign-in";

    public static IServiceCollection AddNocRateLimits(this IServiceCollection services, LocalAccountOptions options) =>
        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(SignIn, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, options.SignInAttemptsPerMinute),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
        });
}
