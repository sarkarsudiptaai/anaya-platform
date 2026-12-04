using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.WorkOrders;

/// <summary>
/// Completes a QC_PENDING work order: the supervisor confirms it is done.
/// Covers accepted short production as well as full production — full
/// production does not auto-complete. Outbox
/// <c>ProductionWorkOrderCompleted</c>.
/// </summary>
public sealed record CompleteWorkOrderCommand(Guid WorkOrderId) : ICommand<WorkOrderResponse>;

public sealed class CompleteWorkOrderCommandValidator : AbstractValidator<CompleteWorkOrderCommand>
{
    public CompleteWorkOrderCommandValidator()
    {
        RuleFor(x => x.WorkOrderId).NotEmpty();
    }
}

public sealed class CompleteWorkOrderCommandHandler : IRequestHandler<CompleteWorkOrderCommand, Result<WorkOrderResponse>>
{
    private readonly IWorkOrderRepository _workOrders;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CompleteWorkOrderCommandHandler(IWorkOrderRepository workOrders, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _workOrders = workOrders;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<WorkOrderResponse>> Handle(CompleteWorkOrderCommand cmd, CancellationToken ct)
    {
        var workOrder = await _workOrders.GetByIdAsync(cmd.WorkOrderId, ct);
        if (workOrder is null)
        {
            return Result<WorkOrderResponse>.Failure(Errors.NotFound($"Work order {cmd.WorkOrderId} was not found."));
        }

        var completed = workOrder.Complete();
        if (completed.IsFailure)
        {
            return Result<WorkOrderResponse>.Failure(completed.Error!);
        }

        await _outbox.AddAsync("WorkOrder", workOrder.Id, nameof(ProductionWorkOrderCompleted),
            new ProductionWorkOrderCompleted(_tenant.TenantId, workOrder.Id, workOrder.WoNumber,
                workOrder.FgSkuId, workOrder.QtyProduced, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<WorkOrderResponse>.Success(WorkOrderResponse.From(workOrder));
    }
}
