using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Queries.Audit;

/// <summary>
/// Sensitive-action audit log, queryable by store and cashier (actor)
/// (Slice 3, S-E2.2). Read-only; requires pos.audit.read at the API.
/// Store-scoped actors only see their stores: an explicit store filter
/// outside their scope is forbidden, and an unfiltered list is narrowed
/// to their assigned stores in the handler.
/// </summary>
public sealed record ListPosAuditLogQuery(PaginationParams Paging, Guid? StoreId,
    Guid? ActorId, string? Action, PosActor? Actor = null)
    : IQuery<PagedResult<PosAuditLogResponse>>;

public sealed class ListPosAuditLogQueryValidator : AbstractValidator<ListPosAuditLogQuery>
{
    public ListPosAuditLogQueryValidator()
    {
        RuleFor(x => x.Action).MaximumLength(64);
    }
}

public sealed class ListPosAuditLogQueryHandler
    : IRequestHandler<ListPosAuditLogQuery, Result<PagedResult<PosAuditLogResponse>>>
{
    private readonly IPosAuditLogRepository _audit;

    public ListPosAuditLogQueryHandler(IPosAuditLogRepository audit)
    {
        _audit = audit;
    }

    public async Task<Result<PagedResult<PosAuditLogResponse>>> Handle(
        ListPosAuditLogQuery query, CancellationToken ct)
    {
        var actorResult = PosActor.Require(query.Actor);
        if (actorResult.IsFailure)
        {
            return Result<PagedResult<PosAuditLogResponse>>.Failure(actorResult.Error!);
        }

        var actor = actorResult.Value!;
        if (query.StoreId.HasValue)
        {
            var scope = actor.RequireStore(query.StoreId.Value);
            if (scope.IsFailure)
            {
                return Result<PagedResult<PosAuditLogResponse>>.Failure(scope.Error!);
            }
        }

        var unrestricted = actor.Permissions.Contains(PosActor.StoreUnrestricted);
        var storeIds = actor.StoreIds;
        var page = await _audit.ListAsync(
            e => (query.StoreId == null || e.StoreId == query.StoreId)
                && (query.ActorId == null || e.ActorId == query.ActorId)
                && (query.Action == null || e.Action == query.Action)
                && (unrestricted || (e.StoreId != null && storeIds.Contains(e.StoreId.Value))),
            query.Paging, ct);
        return Result<PagedResult<PosAuditLogResponse>>.Success(
            new PagedResult<PosAuditLogResponse>(
                page.Items.Select(PosAuditLogResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
