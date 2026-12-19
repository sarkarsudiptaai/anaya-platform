using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Queries.Sales;

/// <summary>
/// Paged sale list, filterable by store, till, day session, customer, status
/// and whether the sale was created offline.
/// </summary>
public sealed record ListSalesQuery(PaginationParams Paging, Guid? StoreId, Guid? TillId,
    Guid? DaySessionId, Guid? CustomerId, string? Status, bool? OfflineCreated)
    : IQuery<PagedResult<SaleResponse>>;

public sealed class ListSalesQueryValidator : AbstractValidator<ListSalesQuery>
{
    public ListSalesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.StoreId).NotEmpty().When(x => x.StoreId.HasValue);
        RuleFor(x => x.TillId).NotEmpty().When(x => x.TillId.HasValue);
        RuleFor(x => x.DaySessionId).NotEmpty().When(x => x.DaySessionId.HasValue);
        RuleFor(x => x.CustomerId).NotEmpty().When(x => x.CustomerId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null || s is Domain.Sale.Draft
                or Domain.Sale.Completed or Domain.Sale.Voided or Domain.Sale.Returned)
            .WithMessage("Status must be DRAFT, COMPLETED, VOIDED or RETURNED.");
    }
}

public sealed class ListSalesQueryHandler
    : IRequestHandler<ListSalesQuery, Result<PagedResult<SaleResponse>>>
{
    private readonly ISaleRepository _sales;

    public ListSalesQueryHandler(ISaleRepository sales)
    {
        _sales = sales;
    }

    public async Task<Result<PagedResult<SaleResponse>>> Handle(ListSalesQuery query,
        CancellationToken ct)
    {
        var page = await _sales.ListAsync(s =>
            (!query.StoreId.HasValue || s.StoreId == query.StoreId.Value)
            && (!query.TillId.HasValue || s.TillId == query.TillId.Value)
            && (!query.DaySessionId.HasValue || s.DaySessionId == query.DaySessionId.Value)
            && (!query.CustomerId.HasValue || s.CustomerId == query.CustomerId.Value)
            && (query.Status == null || s.Status == query.Status)
            && (!query.OfflineCreated.HasValue || s.OfflineCreated == query.OfflineCreated.Value),
            query.Paging, ct);
        return Result<PagedResult<SaleResponse>>.Success(new PagedResult<SaleResponse>(
            page.Items.Select(x => SaleResponse.From(x)).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
