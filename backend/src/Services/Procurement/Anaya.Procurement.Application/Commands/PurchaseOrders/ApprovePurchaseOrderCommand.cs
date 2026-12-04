using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.PurchaseOrders;

/// <summary>
/// Maker-checker approval: records who approved. The order stays DRAFT until
/// submitted. Outbox <c>ProcurementPurchaseOrderApproved</c>. The approver id
/// comes from the caller (the Api passes the authenticated user's id).
/// </summary>
public sealed record ApprovePurchaseOrderCommand(Guid PurchaseOrderId, Guid ApprovedBy) : ICommand<PurchaseOrderResponse>;

public sealed class ApprovePurchaseOrderCommandValidator : AbstractValidator<ApprovePurchaseOrderCommand>
{
    public ApprovePurchaseOrderCommandValidator()
    {
        RuleFor(x => x.PurchaseOrderId).NotEmpty();
        RuleFor(x => x.ApprovedBy).NotEmpty();
    }
}

public sealed class ApprovePurchaseOrderCommandHandler : IRequestHandler<ApprovePurchaseOrderCommand, Result<PurchaseOrderResponse>>
{
    private readonly IPurchaseOrderRepository _orders;
    private readonly IPurchaseOrderLineRepository _lines;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ApprovePurchaseOrderCommandHandler(IPurchaseOrderRepository orders,
        IPurchaseOrderLineRepository lines, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _orders = orders;
        _lines = lines;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<PurchaseOrderResponse>> Handle(ApprovePurchaseOrderCommand cmd, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.PurchaseOrderId, ct);
        if (order is null)
        {
            return Result<PurchaseOrderResponse>.Failure(Errors.NotFound($"Purchase order {cmd.PurchaseOrderId} was not found."));
        }

        var approved = order.Approve(cmd.ApprovedBy);
        if (approved.IsFailure)
        {
            return Result<PurchaseOrderResponse>.Failure(approved.Error!);
        }

        await _outbox.AddAsync("PurchaseOrder", order.Id, nameof(ProcurementPurchaseOrderApproved),
            new ProcurementPurchaseOrderApproved(_tenant.TenantId, order.Id, order.PoNumber,
                cmd.ApprovedBy, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);

        var lines = await _lines.ListAsync(l => l.PoId == order.Id,
            new PaginationParams(1, 500), ct);
        return Result<PurchaseOrderResponse>.Success(PurchaseOrderResponse.From(order, lines.Items));
    }
}
