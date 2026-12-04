using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.PurchaseOrders;

/// <summary>
/// Updates a DRAFT order: order dates and the whole line set (old lines are
/// removed, new ones added) and the total is recomputed. PO number, supplier
/// and store never change after creation. No outbox event.
/// </summary>
public sealed record UpdatePurchaseOrderCommand(Guid PurchaseOrderId, UpdatePurchaseOrderRequest Request) : ICommand<PurchaseOrderResponse>;

public sealed class UpdatePurchaseOrderCommandValidator : AbstractValidator<UpdatePurchaseOrderCommand>
{
    public UpdatePurchaseOrderCommandValidator()
    {
        RuleFor(x => x.PurchaseOrderId).NotEmpty();
        RuleFor(x => x.Request.OrderDate).NotEqual(default(DateOnly));
        RuleFor(x => x.Request.ExpectedDate).GreaterThanOrEqualTo(x => x.Request.OrderDate)
            .When(x => x.Request.ExpectedDate.HasValue);
        RuleFor(x => x.Request.Lines).NotEmpty();
        RuleForEach(x => x.Request.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.SkuId).NotEmpty();
            line.RuleFor(l => l.QtyOrdered).GreaterThan(0);
            line.RuleFor(l => l.UnitCost).GreaterThanOrEqualTo(0);
        });
    }
}

public sealed class UpdatePurchaseOrderCommandHandler : IRequestHandler<UpdatePurchaseOrderCommand, Result<PurchaseOrderResponse>>
{
    private readonly IPurchaseOrderRepository _orders;
    private readonly IPurchaseOrderLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public UpdatePurchaseOrderCommandHandler(IPurchaseOrderRepository orders,
        IPurchaseOrderLineRepository lines, IUnitOfWork uow)
    {
        _orders = orders;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<PurchaseOrderResponse>> Handle(UpdatePurchaseOrderCommand cmd, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.PurchaseOrderId, ct);
        if (order is null)
        {
            return Result<PurchaseOrderResponse>.Failure(Errors.NotFound($"Purchase order {cmd.PurchaseOrderId} was not found."));
        }

        if (order.Status != Domain.PurchaseOrder.Draft)
        {
            return Result<PurchaseOrderResponse>.Failure(Errors.Validation(
                $"Only a DRAFT purchase order can be updated (current status: {order.Status})."));
        }

        if (cmd.Request.ExpectedDate.HasValue && cmd.Request.ExpectedDate.Value < cmd.Request.OrderDate)
        {
            return Result<PurchaseOrderResponse>.Failure(Errors.Validation("ExpectedDate cannot be before OrderDate."));
        }

        var newLines = new List<Domain.PurchaseOrderLine>();
        foreach (var item in cmd.Request.Lines)
        {
            var line = Domain.PurchaseOrderLine.Create(order.Id, item.SkuId, item.UomId,
                item.QtyOrdered, item.UnitCost);
            if (line.IsFailure)
            {
                return Result<PurchaseOrderResponse>.Failure(line.Error!);
            }

            newLines.Add(line.Value!);
        }

        var existingLines = await _lines.ListAsync(l => l.PoId == order.Id,
            new PaginationParams(1, 500), ct);
        foreach (var old in existingLines.Items)
        {
            _lines.Remove(old);
        }

        foreach (var line in newLines)
        {
            _lines.Add(line);
        }

        order.RecalculateTotal(newLines);
        await _uow.SaveChangesAsync(ct);
        return Result<PurchaseOrderResponse>.Success(PurchaseOrderResponse.From(order, newLines));
    }
}
