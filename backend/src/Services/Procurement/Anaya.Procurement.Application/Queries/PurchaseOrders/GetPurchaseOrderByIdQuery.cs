using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Queries.PurchaseOrders;

/// <summary>One purchase order with its lines.</summary>
public sealed record GetPurchaseOrderByIdQuery(Guid PurchaseOrderId) : IQuery<PurchaseOrderResponse>;

public sealed class GetPurchaseOrderByIdQueryValidator : AbstractValidator<GetPurchaseOrderByIdQuery>
{
    public GetPurchaseOrderByIdQueryValidator()
    {
        RuleFor(x => x.PurchaseOrderId).NotEmpty();
    }
}

public sealed class GetPurchaseOrderByIdQueryHandler : IRequestHandler<GetPurchaseOrderByIdQuery, Result<PurchaseOrderResponse>>
{
    private readonly IPurchaseOrderRepository _orders;
    private readonly IPurchaseOrderLineRepository _lines;

    public GetPurchaseOrderByIdQueryHandler(IPurchaseOrderRepository orders, IPurchaseOrderLineRepository lines)
    {
        _orders = orders;
        _lines = lines;
    }

    public async Task<Result<PurchaseOrderResponse>> Handle(GetPurchaseOrderByIdQuery query, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(query.PurchaseOrderId, ct);
        if (order is null)
        {
            return Result<PurchaseOrderResponse>.Failure(Errors.NotFound($"Purchase order {query.PurchaseOrderId} was not found."));
        }

        var lines = await _lines.ListAsync(l => l.PoId == order.Id,
            new PaginationParams(1, 500), ct);
        return Result<PurchaseOrderResponse>.Success(PurchaseOrderResponse.From(order, lines.Items));
    }
}
