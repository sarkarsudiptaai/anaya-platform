using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Queries.AuditEvents;

/// <summary>
/// Paged audit list, filterable by actor, action, entity type and entity id.
/// Audit rows are append-only — there is no update or delete.
/// </summary>
public sealed record ListAuditEventsQuery(PaginationParams Paging,
    Guid? ActorId, string? Action, string? EntityType, Guid? EntityId)
    : IQuery<PagedResult<AuditEventResponse>>;

public sealed class ListAuditEventsQueryValidator
    : AbstractValidator<ListAuditEventsQuery>
{
    public ListAuditEventsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListAuditEventsQueryHandler
    : IRequestHandler<ListAuditEventsQuery, Result<PagedResult<AuditEventResponse>>>
{
    private readonly IAuditEventRepository _auditEvents;

    public ListAuditEventsQueryHandler(IAuditEventRepository auditEvents)
    {
        _auditEvents = auditEvents;
    }

    public async Task<Result<PagedResult<AuditEventResponse>>> Handle(
        ListAuditEventsQuery query, CancellationToken ct)
    {
        var page = await _auditEvents.ListAsync(a =>
            (query.ActorId == null || a.ActorId == query.ActorId)
            && (query.Action == null || a.Action == query.Action)
            && (query.EntityType == null || a.EntityType == query.EntityType)
            && (query.EntityId == null || a.EntityId == query.EntityId),
            query.Paging, ct);
        return Result<PagedResult<AuditEventResponse>>.Success(
            new PagedResult<AuditEventResponse>(
                page.Items.Select(AuditEventResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
