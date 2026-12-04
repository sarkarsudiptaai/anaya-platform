using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Production.Application.Commands.WorkOrders;

/// <summary>
/// Creates a work order (DRAFT) against an ACTIVE BOM. The finished SKU must
/// match the BOM's — a work order cannot make a product its bill does not
/// describe. Outbox <c>ProductionWorkOrderCreated</c> with the real Id. A
/// repeated create with the same idempotency key returns the original order
/// instead of a second one (offline/sync replay safety).
/// </summary>
public sealed record CreateWorkOrderCommand(CreateWorkOrderRequest Request) : ICommand<WorkOrderResponse>;

public sealed class CreateWorkOrderCommandValidator : AbstractValidator<CreateWorkOrderCommand>
{
    public CreateWorkOrderCommandValidator()
    {
        RuleFor(x => x.Request.WoNumber).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.BomId).NotEmpty();
        RuleFor(x => x.Request.FgSkuId).NotEmpty();
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.QtyPlanned).GreaterThan(0);
        RuleFor(x => x.Request.PlannedStart).NotEqual(default(DateTimeOffset));
        RuleFor(x => x.Request.PlannedEnd).GreaterThanOrEqualTo(x => x.Request.PlannedStart)
            .When(x => x.Request.PlannedEnd.HasValue);
    }
}

public sealed class CreateWorkOrderCommandHandler : IRequestHandler<CreateWorkOrderCommand, Result<WorkOrderResponse>>
{
    private readonly IWorkOrderRepository _workOrders;
    private readonly IBomRepository _boms;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateWorkOrderCommandHandler(IWorkOrderRepository workOrders, IBomRepository boms,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _workOrders = workOrders;
        _boms = boms;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<WorkOrderResponse>> Handle(CreateWorkOrderCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        // Idempotent replay: the same key returns the original order.
        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var existing = await _workOrders.ListAsync(w => w.IdempotencyKey == request.IdempotencyKey,
                new PaginationParams(1, 1), ct);
            if (existing.Items.Count > 0)
            {
                return Result<WorkOrderResponse>.SuccessReplay(WorkOrderResponse.From(existing.Items[0]));
            }
        }

        var bom = await _boms.GetByIdAsync(request.BomId, ct);
        if (bom is null)
        {
            return Result<WorkOrderResponse>.Failure(Errors.Validation("BOM does not exist."));
        }

        if (bom.Status != Domain.Bom.Active)
        {
            return Result<WorkOrderResponse>.Failure(Errors.Validation(
                $"Work orders can only be raised against an ACTIVE BOM (current status: {bom.Status})."));
        }

        if (bom.FgSkuId != request.FgSkuId)
        {
            return Result<WorkOrderResponse>.Failure(Errors.Validation(
                "FgSkuId does not match the BOM's finished SKU."));
        }

        if (await _workOrders.ExistsAsync(w => w.WoNumber == request.WoNumber, ct))
        {
            return Result<WorkOrderResponse>.Failure(Errors.Conflict($"Work order number '{request.WoNumber}' already exists."));
        }

        var created = Domain.WorkOrder.Create(request.WoNumber, request.BomId, request.FgSkuId,
            request.StoreId, request.QtyPlanned, request.PlannedStart, request.PlannedEnd,
            request.IdempotencyKey);
        if (created.IsFailure)
        {
            return Result<WorkOrderResponse>.Failure(created.Error!);
        }

        var workOrder = created.Value!;
        _workOrders.Add(workOrder);

        // Same SaveChanges as the entity: the event and the row commit or roll back together.
        await _outbox.AddAsync("WorkOrder", workOrder.Id, nameof(ProductionWorkOrderCreated),
            new ProductionWorkOrderCreated(_tenant.TenantId, workOrder.Id, workOrder.WoNumber,
                workOrder.FgSkuId, workOrder.QtyPlanned, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<WorkOrderResponse>.Failure(Errors.Conflict($"Work order number '{request.WoNumber}' already exists."));
        }

        return Result<WorkOrderResponse>.Success(WorkOrderResponse.From(workOrder));
    }
}
