using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Queries.OfflineSync;

/// <summary>
/// Paged offline-sync-queue list, filterable by status, document type and
/// document id — the sync worker reads QUEUED entries through this.
/// </summary>
public sealed record ListOfflineSyncQueueQuery(PaginationParams Paging, string? Status,
    string? DocumentType, Guid? DocumentId) : IQuery<PagedResult<OfflineSyncQueueResponse>>;

public sealed class ListOfflineSyncQueueQueryValidator
    : AbstractValidator<ListOfflineSyncQueueQuery>
{
    public ListOfflineSyncQueueQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null || s is Domain.OfflineSyncQueue.Queued
                or Domain.OfflineSyncQueue.Synced or Domain.OfflineSyncQueue.Failed
                or Domain.OfflineSyncQueue.Conflict)
            .WithMessage("Status must be QUEUED, SYNCED, FAILED or CONFLICT.");
        RuleFor(x => x.DocumentId).NotEmpty().When(x => x.DocumentId.HasValue);
    }
}

public sealed class ListOfflineSyncQueueQueryHandler
    : IRequestHandler<ListOfflineSyncQueueQuery, Result<PagedResult<OfflineSyncQueueResponse>>>
{
    private readonly IOfflineSyncQueueRepository _queue;

    public ListOfflineSyncQueueQueryHandler(IOfflineSyncQueueRepository queue)
    {
        _queue = queue;
    }

    public async Task<Result<PagedResult<OfflineSyncQueueResponse>>> Handle(
        ListOfflineSyncQueueQuery query, CancellationToken ct)
    {
        var page = await _queue.ListAsync(q =>
            (query.Status == null || q.Status == query.Status)
            && (query.DocumentType == null || q.DocumentType == query.DocumentType)
            && (!query.DocumentId.HasValue || q.DocumentId == query.DocumentId.Value),
            query.Paging, ct);
        return Result<PagedResult<OfflineSyncQueueResponse>>.Success(
            new PagedResult<OfflineSyncQueueResponse>(
                page.Items.Select(OfflineSyncQueueResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
