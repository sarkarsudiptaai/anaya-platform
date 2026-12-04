using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Queries.Sales;

public sealed record ListSalePaymentsQuery(Guid SaleId, PaginationParams Paging)
    : IQuery<PagedResult<SalePaymentResponse>>;

public sealed class ListSalePaymentsQueryValidator : AbstractValidator<ListSalePaymentsQuery>
{
    public ListSalePaymentsQueryValidator()
    {
        RuleFor(x => x.SaleId).NotEmpty();
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListSalePaymentsQueryHandler
    : IRequestHandler<ListSalePaymentsQuery, Result<PagedResult<SalePaymentResponse>>>
{
    private readonly ISaleRepository _sales;
    private readonly ISalePaymentRepository _payments;

    public ListSalePaymentsQueryHandler(ISaleRepository sales, ISalePaymentRepository payments)
    {
        _sales = sales;
        _payments = payments;
    }

    public async Task<Result<PagedResult<SalePaymentResponse>>> Handle(
        ListSalePaymentsQuery query, CancellationToken ct)
    {
        if (!await _sales.ExistsAsync(s => s.Id == query.SaleId, ct))
        {
            return Result<PagedResult<SalePaymentResponse>>.Failure(Errors.NotFound("Sale"));
        }

        var page = await _payments.ListAsync(p => p.SaleId == query.SaleId, query.Paging, ct);
        return Result<PagedResult<SalePaymentResponse>>.Success(
            new PagedResult<SalePaymentResponse>(
                page.Items.Select(SalePaymentResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
