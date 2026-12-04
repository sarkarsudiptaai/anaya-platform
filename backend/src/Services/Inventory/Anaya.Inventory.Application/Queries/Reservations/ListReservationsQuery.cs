using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.Reservations;

/// <summary>Paged reservation list, filterable by SKU, store, source, or status.</summary>
public sealed record ListReservationsQuery(PaginationParams Paging, Guid? SkuId, Guid? StoreId,
    string? SourceType, string? Status) : IQuery<PagedResult<StockReservationResponse>>;

public sealed class ListReservationsQueryValidator : AbstractValidator<ListReservationsQuery>
{
    public ListReservationsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.SkuId).NotEmpty().When(x => x.SkuId.HasValue);
        RuleFor(x => x.StoreId).NotEmpty().When(x => x.StoreId.HasValue);
        RuleFor(x => x.SourceType).Must(s => s is null
                or Domain.StockReservation.Pos or Domain.StockReservation.B2B
                or Domain.StockReservation.Oms)
            .WithMessage("SourceType must be POS, B2B or OMS.")
            .When(x => x.SourceType is not null);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.StockReservation.Active or Domain.StockReservation.Released
                or Domain.StockReservation.Consumed or Domain.StockReservation.Expired)
            .WithMessage("Status must be ACTIVE, RELEASED, CONSUMED or EXPIRED.")
            .When(x => x.Status is not null);
    }
}

public sealed class ListReservationsQueryHandler : IRequestHandler<ListReservationsQuery, Result<PagedResult<StockReservationResponse>>>
{
    private readonly IStockReservationRepository _reservations;

    public ListReservationsQueryHandler(IStockReservationRepository reservations)
    {
        _reservations = reservations;
    }

    public async Task<Result<PagedResult<StockReservationResponse>>> Handle(ListReservationsQuery query, CancellationToken ct)
    {
        var page = await _reservations.ListAsync(r =>
            (!query.SkuId.HasValue || r.SkuId == query.SkuId.Value)
            && (!query.StoreId.HasValue || r.StoreId == query.StoreId.Value)
            && (query.SourceType == null || r.SourceType == query.SourceType)
            && (query.Status == null || r.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<StockReservationResponse>>.Success(new PagedResult<StockReservationResponse>(
            page.Items.Select(StockReservationResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
