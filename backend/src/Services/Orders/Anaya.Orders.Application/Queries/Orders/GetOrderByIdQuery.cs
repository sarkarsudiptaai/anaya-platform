using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Queries.Orders;

public sealed record GetOrderByIdQuery(Guid OrderId) : IQuery<OrderResponse>;

public sealed class GetOrderByIdQueryValidator : AbstractValidator<GetOrderByIdQuery>
{
    public GetOrderByIdQueryValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
    }
}

public sealed class GetOrderByIdQueryHandler
    : IRequestHandler<GetOrderByIdQuery, Result<OrderResponse>>
{
    private readonly IOrderRepository _orders;

    public GetOrderByIdQueryHandler(IOrderRepository orders)
    {
        _orders = orders;
    }

    public async Task<Result<OrderResponse>> Handle(GetOrderByIdQuery query,
        CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(query.OrderId, ct);
        if (order is null)
        {
            return Result<OrderResponse>.Failure(Errors.NotFound("Order"));
        }

        return Result<OrderResponse>.Success(OrderResponse.From(order));
    }
}
