using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Queries.SyncConflicts;

/// <summary>Paged sync-conflict list, filterable by status, document type and document id.</summary>
public sealed record ListSyncConflictsQuery(PaginationParams Paging, string? Status,
    string? DocumentType, Guid? DocumentId) : IQuery<PagedResult<SyncConflictResponse>>;

public sealed class ListSyncConflictsQueryValidator
    : AbstractValidator<ListSyncConflictsQuery>
{
    public ListSyncConflictsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null || s is Domain.SyncConflict.Open
                or Domain.SyncConflict.Resolved)
            .WithMessage("Status must be OPEN or RESOLVED.");
        RuleFor(x => x.DocumentId).NotEmpty().When(x => x.DocumentId.HasValue);
    }
}

public sealed class ListSyncConflictsQueryHandler
    : IRequestHandler<ListSyncConflictsQuery, Result<PagedResult<SyncConflictResponse>>>
{
    private readonly ISyncConflictRepository _conflicts;

    public ListSyncConflictsQueryHandler(ISyncConflictRepository conflicts)
    {
        _conflicts = conflicts;
    }

    public async Task<Result<PagedResult<SyncConflictResponse>>> Handle(
        ListSyncConflictsQuery query, CancellationToken ct)
    {
        var page = await _conflicts.ListAsync(c =>
            (query.Status == null || c.Status == query.Status)
            && (query.DocumentType == null || c.DocumentType == query.DocumentType)
            && (!query.DocumentId.HasValue || c.DocumentId == query.DocumentId.Value),
            query.Paging, ct);
        return Result<PagedResult<SyncConflictResponse>>.Success(
            new PagedResult<SyncConflictResponse>(
                page.Items.Select(SyncConflictResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
