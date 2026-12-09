using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Domain.Common;
using Prosirius.Noc.Domain.Operations;

namespace Prosirius.Noc.Web.Hosting;

/// <summary>
/// Maps exceptions to RFC 7807 problem responses. Internal details are never returned; unexpected errors are
/// logged (redacted) and audited with the correlation id the user sees.
/// </summary>
public sealed class NocExceptionHandler(ILogger<NocExceptionHandler> logger, IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var http = httpContext;
        ProblemDetails problem;
        switch (exception)
        {
            case DomainValidationException validation:
                problem = new ValidationProblemDetails(validation.Errors.ToDictionary(e => e.Key, e => e.Value)) { Status = 400, Title = "Validation failed." };
                break;
            case NotFoundException:
                problem = new ProblemDetails { Status = 404, Title = "Not found." };
                break;
            case ConflictException conflict:
                problem = new ProblemDetails { Status = 409, Title = "Conflict.", Detail = conflict.Message };
                break;
            case DbUpdateException:
                logger.LogWarning("Database update rejected: {Message}", SensitiveDataRedactor.Redact(exception.InnerException?.Message ?? exception.Message));
                problem = new ProblemDetails { Status = 409, Title = "The change conflicts with existing data." };
                break;
            case UnauthorizedAccessException:
                await http.RequestServices.GetRequiredService<IAuditWriter>().WriteNowAsync(
                    new AuditEntry(AuditCategories.Authorization, "request.denied", AuditOutcome.Denied, "Endpoint", $"{http.Request.Method} {http.Request.Path}", null, new { reason = exception.Message }),
                    cancellationToken);
                problem = new ProblemDetails { Status = 403, Title = "Forbidden." };
                break;
            case OperationCanceledException when http.RequestAborted.IsCancellationRequested:
                return true;
            default:
                logger.LogError("Unhandled error {ExceptionType}: {Message}", exception.GetType().Name, SensitiveDataRedactor.Redact(exception.Message));
                try
                {
                    await http.RequestServices.GetRequiredService<IAuditWriter>().WriteNowAsync(
                        new AuditEntry(AuditCategories.Error, "unhandled-exception", AuditOutcome.Failure, "Endpoint", $"{http.Request.Method} {http.Request.Path}", null, new { type = exception.GetType().Name }),
                        cancellationToken);
                }
                catch (Exception auditFailure)
                {
                    logger.LogError("Could not audit unhandled error: {Type}", auditFailure.GetType().Name);
                }

                problem = new ProblemDetails { Status = 500, Title = "An unexpected error occurred.", Detail = "Quote the correlation id when reporting this problem." };
                break;
        }

        problem.Extensions["correlationId"] = http.TraceIdentifier;
        http.Response.StatusCode = problem.Status ?? 500;
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = http, ProblemDetails = problem, Exception = exception });
    }
}

