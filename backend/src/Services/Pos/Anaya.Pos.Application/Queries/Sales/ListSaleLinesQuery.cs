using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Queries.Sales;

public sealed record ListSaleLinesQuery(Guid SaleId, PaginationParams Paging)
    : IQuery<PagedResult<SaleLineResponse>>;

public sealed class ListSaleLinesQueryValidator : AbstractValidator<ListSaleLinesQuery>
{
    public ListSaleLinesQueryValidator()
    {
        RuleFor(x => x.SaleId).NotEmpty();
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListSaleLinesQueryHandler
    : IRequestHandler<ListSaleLinesQuery, Result<PagedResult<SaleLineResponse>>>
{
    private readonly ISaleRepository _sales;
    private readonly ISaleLineRepository _lines;

    public ListSaleLinesQueryHandler(ISaleRepository sales, ISaleLineRepository lines)
    {
        _sales = sales;
        _lines = lines;
    }

    public async Task<Result<PagedResult<SaleLineResponse>>> Handle(ListSaleLinesQuery query,
        CancellationToken ct)
    {
        if (!await _sales.ExistsAsync(s => s.Id == query.SaleId, ct))
        {
            return Result<PagedResult<SaleLineResponse>>.Failure(Errors.NotFound("Sale"));
        }

        var page = await _lines.ListAsync(l => l.SaleId == query.SaleId, query.Paging, ct);
        return Result<PagedResult<SaleLineResponse>>.Success(
            new PagedResult<SaleLineResponse>(
                page.Items.Select(SaleLineResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
