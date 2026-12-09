using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Domain.Operations;

namespace Prosirius.Noc.Application.Audit;

public sealed record AuditEntry(
    string Category,
    string Action,
    AuditOutcome Outcome,
    string? TargetType = null,
    string? TargetId = null,
    Guid? CustomerId = null,
    object? Details = null);

public interface IAuditWriter
{
    /// <summary>Stages an audit event in the current unit of work; it is committed with the change it describes.</summary>
    void Stage(AuditEntry entry);

    /// <summary>Writes an audit event immediately in its own unit of work (for failures, denials and sign-ins).</summary>
    Task WriteNowAsync(AuditEntry entry, CancellationToken cancellationToken = default);
}

/// <summary>Creates a fresh, independent database context for audit writes that must survive a failed operation.</summary>
public interface IIndependentDbContextFactory
{
    INocDbContext Create(out IDisposable lifetime);
}

public sealed class AuditWriter(INocDbContext db, ICurrentAccess access, IRequestInfo request, TimeProvider clock, IIndependentDbContextFactory independent) : IAuditWriter
{
    public void Stage(AuditEntry entry) => db.AuditEvents.Add(Build(entry));

    public async Task WriteNowAsync(AuditEntry entry, CancellationToken cancellationToken = default)
    {
        var context = independent.Create(out var lifetime);
        using (lifetime)
        {
            context.AuditEvents.Add(Build(entry));
            await context.SaveChangesAsync(cancellationToken);
        }
    }

    private AuditEvent Build(AuditEntry entry)
    {
        var actor = access.Current;
        return new AuditEvent
        {
            TimestampUtc = clock.GetUtcNow().UtcDateTime,
            ActorUserId = actor.UserId,
            ActorDisplayName = Truncate(actor.DisplayName, 200),
            Category = entry.Category,
            Action = entry.Action,
            Outcome = entry.Outcome,
            TargetType = entry.TargetType,
            TargetId = entry.TargetId,
            CustomerId = entry.CustomerId,
            CorrelationId = request.CorrelationId,
            RemoteAddress = request.RemoteAddress,
            DetailsJson = Truncate(SensitiveDataRedactor.RedactToJson(entry.Details), 8000),
        };
    }

    private static string Truncate(string? value, int max) => value is null ? string.Empty : value.Length <= max ? value : value[..max];
}

public sealed record AuditEventDto(
    long Id,
    DateTime TimestampUtc,
    string Actor,
    string Category,
    string Action,
    string Outcome,
    string? TargetType,
    string? TargetId,
    Guid? CustomerId,
    string? CorrelationId,
    string? Details);

public sealed class AuditQueryService(INocDbContext db, ICurrentAccess access)
{
    /// <summary>Lists audit events; customer-bound events outside the caller's scope are excluded.</summary>
    public async Task<PagedResult<AuditEventDto>> ListAsync(string? category, PageRequest page, CancellationToken cancellationToken)
    {
        var scope = access.Current.Scope;
        var ids = scope.CustomerIds;
        var query = db.AuditEvents.AsNoTracking()
            .Where(e => scope.IsUnrestricted || e.CustomerId == null || ids.Contains(e.CustomerId.Value));
        if (!string.IsNullOrWhiteSpace(category))
        {
            query = query.Where(e => e.Category == category);
        }

        return await query
            .OrderByDescending(e => e.Id)
            .Select(e => new AuditEventDto(e.Id, e.TimestampUtc, e.ActorDisplayName, e.Category, e.Action, e.Outcome.ToString(), e.TargetType, e.TargetId, e.CustomerId, e.CorrelationId, e.DetailsJson))
            .ToPagedAsync(page, cancellationToken);
    }
}
