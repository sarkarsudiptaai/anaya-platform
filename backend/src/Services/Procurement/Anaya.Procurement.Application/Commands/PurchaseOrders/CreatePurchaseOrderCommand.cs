using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Procurement.Application.Commands.PurchaseOrders;

/// <summary>
/// Creates a purchase order (DRAFT) with its lines. Outbox
/// <c>ProcurementPurchaseOrderCreated</c> with the real Id. A repeated create
/// with the same idempotency key returns the original order instead of a second
/// one (offline/sync replay safety).
/// </summary>
public sealed record CreatePurchaseOrderCommand(CreatePurchaseOrderRequest Request) : ICommand<PurchaseOrderResponse>;

public sealed class CreatePurchaseOrderCommandValidator : AbstractValidator<CreatePurchaseOrderCommand>
{
    public CreatePurchaseOrderCommandValidator()
    {
        RuleFor(x => x.Request.PoNumber).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.SupplierId).NotEmpty();
        RuleFor(x => x.Request.StoreId).NotEmpty();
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

public sealed class CreatePurchaseOrderCommandHandler : IRequestHandler<CreatePurchaseOrderCommand, Result<PurchaseOrderResponse>>
{
    private readonly IPurchaseOrderRepository _orders;
    private readonly IPurchaseOrderLineRepository _lines;
    private readonly ISupplierRepository _suppliers;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreatePurchaseOrderCommandHandler(IPurchaseOrderRepository orders,
        IPurchaseOrderLineRepository lines, ISupplierRepository suppliers,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _orders = orders;
        _lines = lines;
        _suppliers = suppliers;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<PurchaseOrderResponse>> Handle(CreatePurchaseOrderCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        // Idempotent replay: the same key returns the original order.
        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var existing = await _orders.ListAsync(o => o.IdempotencyKey == request.IdempotencyKey,
                new PaginationParams(1, 1), ct);
            if (existing.Items.Count > 0)
            {
                var existingOrder = existing.Items[0];
                var orderLines = await _lines.ListAsync(l => l.PoId == existingOrder.Id,
                    new PaginationParams(1, 500), ct);
                return Result<PurchaseOrderResponse>.SuccessReplay(
                    PurchaseOrderResponse.From(existingOrder, orderLines.Items));
            }
        }

        if (!await _suppliers.ExistsAsync(s => s.Id == request.SupplierId, ct))
        {
            return Result<PurchaseOrderResponse>.Failure(Errors.Validation("Supplier does not exist."));
        }

        var created = Domain.PurchaseOrder.Create(request.PoNumber, request.SupplierId,
            request.StoreId, request.OrderDate, request.ExpectedDate, request.IdempotencyKey);
        if (created.IsFailure)
        {
            return Result<PurchaseOrderResponse>.Failure(created.Error!);
        }

        if (await _orders.ExistsAsync(o => o.PoNumber == request.PoNumber, ct))
        {
            return Result<PurchaseOrderResponse>.Failure(Errors.Conflict($"PO number '{request.PoNumber}' already exists."));
        }

        var order = created.Value!;
        var lines = new List<Domain.PurchaseOrderLine>();
        foreach (var item in request.Lines)
        {
            var line = Domain.PurchaseOrderLine.Create(order.Id, item.SkuId, item.UomId,
                item.QtyOrdered, item.UnitCost);
            if (line.IsFailure)
            {
                return Result<PurchaseOrderResponse>.Failure(line.Error!);
            }

            lines.Add(line.Value!);
        }

        order.RecalculateTotal(lines);
        _orders.Add(order);
        foreach (var line in lines)
        {
            _lines.Add(line);
        }

        // Same SaveChanges as the entity: the event and the rows commit or roll back together.
        await _outbox.AddAsync("PurchaseOrder", order.Id, nameof(ProcurementPurchaseOrderCreated),
            new ProcurementPurchaseOrderCreated(_tenant.TenantId, order.Id, order.PoNumber,
                order.SupplierId, order.TotalAmount, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<PurchaseOrderResponse>.Failure(Errors.Conflict($"PO number '{request.PoNumber}' already exists."));
        }

        return Result<PurchaseOrderResponse>.Success(PurchaseOrderResponse.From(order, lines));
    }
}
