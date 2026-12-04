using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Queries.Orders;

/// <summary>Paged lines of one order.</summary>
public sealed record ListOrderLinesQuery(Guid OrderId, PaginationParams Paging)
    : IQuery<PagedResult<OrderLineResponse>>;

public sealed class ListOrderLinesQueryValidator : AbstractValidator<ListOrderLinesQuery>
{
    public ListOrderLinesQueryValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListOrderLinesQueryHandler
    : IRequestHandler<ListOrderLinesQuery, Result<PagedResult<OrderLineResponse>>>
{
    private readonly IOrderRepository _orders;
    private readonly IOrderLineRepository _lines;

    public ListOrderLinesQueryHandler(IOrderRepository orders, IOrderLineRepository lines)
    {
        _orders = orders;
        _lines = lines;
    }

    public async Task<Result<PagedResult<OrderLineResponse>>> Handle(
        ListOrderLinesQuery query, CancellationToken ct)
    {
        if (await _orders.GetByIdAsync(query.OrderId, ct) is null)
        {
            return Result<PagedResult<OrderLineResponse>>.Failure(Errors.NotFound("Order"));
        }

        var page = await _lines.ListAsync(l => l.OrderId == query.OrderId,
            query.Paging, ct);
        return Result<PagedResult<OrderLineResponse>>.Success(
            new PagedResult<OrderLineResponse>(
                page.Items.Select(OrderLineResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
