using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.Batches;

/// <summary>Paged batch list, filterable by SKU or status.</summary>
public sealed record ListBatchesQuery(PaginationParams Paging, Guid? SkuId, string? Status)
    : IQuery<PagedResult<BatchResponse>>;

public sealed class ListBatchesQueryValidator : AbstractValidator<ListBatchesQuery>
{
    public ListBatchesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.SkuId).NotEmpty().When(x => x.SkuId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.Batch.Active or Domain.Batch.Expired
                or Domain.Batch.Recalled or Domain.Batch.Disposed)
            .WithMessage("Status must be ACTIVE, EXPIRED, RECALLED or DISPOSED.")
            .When(x => x.Status is not null);
    }
}

public sealed class ListBatchesQueryHandler : IRequestHandler<ListBatchesQuery, Result<PagedResult<BatchResponse>>>
{
    private readonly IBatchRepository _batches;

    public ListBatchesQueryHandler(IBatchRepository batches)
    {
        _batches = batches;
    }

    public async Task<Result<PagedResult<BatchResponse>>> Handle(ListBatchesQuery query, CancellationToken ct)
    {
        var page = await _batches.ListAsync(b =>
            (!query.SkuId.HasValue || b.SkuId == query.SkuId.Value)
            && (query.Status == null || b.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<BatchResponse>>.Success(new PagedResult<BatchResponse>(
            page.Items.Select(BatchResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
