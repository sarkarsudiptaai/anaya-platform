using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.Ledger;

/// <summary>
/// Paged ledger list, filterable by SKU, store, document type/id, or movement
/// type. The ledger is the audit trail — this is how Finance and the
/// exception queue trace any stock movement back to its source document.
/// </summary>
public sealed record ListLedgerEntriesQuery(PaginationParams Paging, Guid? SkuId, Guid? StoreId,
    string? DocumentType, Guid? DocumentId, string? MovementType)
    : IQuery<PagedResult<InventoryLedgerResponse>>;

public sealed class ListLedgerEntriesQueryValidator : AbstractValidator<ListLedgerEntriesQuery>
{
    public ListLedgerEntriesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.SkuId).NotEmpty().When(x => x.SkuId.HasValue);
        RuleFor(x => x.StoreId).NotEmpty().When(x => x.StoreId.HasValue);
        RuleFor(x => x.DocumentId).NotEmpty().When(x => x.DocumentId.HasValue);
        RuleFor(x => x.MovementType).Must(s => s is null
                or Domain.InventoryLedger.In or Domain.InventoryLedger.Out
                or Domain.InventoryLedger.TransferIn or Domain.InventoryLedger.TransferOut
                or Domain.InventoryLedger.Adjustment)
            .WithMessage("MovementType must be IN, OUT, TRANSFER_IN, TRANSFER_OUT or ADJUSTMENT.")
            .When(x => x.MovementType is not null);
    }
}

public sealed class ListLedgerEntriesQueryHandler : IRequestHandler<ListLedgerEntriesQuery, Result<PagedResult<InventoryLedgerResponse>>>
{
    private readonly IInventoryLedgerRepository _ledger;

    public ListLedgerEntriesQueryHandler(IInventoryLedgerRepository ledger)
    {
        _ledger = ledger;
    }

    public async Task<Result<PagedResult<InventoryLedgerResponse>>> Handle(ListLedgerEntriesQuery query, CancellationToken ct)
    {
        var page = await _ledger.ListAsync(l =>
            (!query.SkuId.HasValue || l.SkuId == query.SkuId.Value)
            && (!query.StoreId.HasValue || l.StoreId == query.StoreId.Value)
            && (query.DocumentType == null || l.DocumentType == query.DocumentType)
            && (!query.DocumentId.HasValue || l.DocumentId == query.DocumentId.Value)
            && (query.MovementType == null || l.MovementType == query.MovementType),
            query.Paging, ct);
        return Result<PagedResult<InventoryLedgerResponse>>.Success(new PagedResult<InventoryLedgerResponse>(
            page.Items.Select(InventoryLedgerResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
