using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Queries.StockTransfers;

/// <summary>Paged stock-transfer list, filterable by store or status.</summary>
public sealed record ListStockTransfersQuery(PaginationParams Paging, Guid? FromStoreId,
    Guid? ToStoreId, string? Status) : IQuery<PagedResult<StockTransferResponse>>;

public sealed class ListStockTransfersQueryValidator
    : AbstractValidator<ListStockTransfersQuery>
{
    public ListStockTransfersQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.FromStoreId).NotEmpty().When(x => x.FromStoreId.HasValue);
        RuleFor(x => x.ToStoreId).NotEmpty().When(x => x.ToStoreId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.StockTransfer.Draft or Domain.StockTransfer.InTransit
                or Domain.StockTransfer.Received or Domain.StockTransfer.Cancelled)
            .WithMessage("Status must be DRAFT, IN_TRANSIT, RECEIVED or CANCELLED.")
            .When(x => x.Status is not null);
    }
}

public sealed class ListStockTransfersQueryHandler
    : IRequestHandler<ListStockTransfersQuery, Result<PagedResult<StockTransferResponse>>>
{
    private readonly IStockTransferRepository _transfers;

    public ListStockTransfersQueryHandler(IStockTransferRepository transfers)
    {
        _transfers = transfers;
    }

    public async Task<Result<PagedResult<StockTransferResponse>>> Handle(
        ListStockTransfersQuery query, CancellationToken ct)
    {
        var page = await _transfers.ListAsync(t =>
            (!query.FromStoreId.HasValue || t.FromStoreId == query.FromStoreId.Value)
            && (!query.ToStoreId.HasValue || t.ToStoreId == query.ToStoreId.Value)
            && (query.Status == null || t.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<StockTransferResponse>>.Success(
            new PagedResult<StockTransferResponse>(
                page.Items.Select(StockTransferResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
