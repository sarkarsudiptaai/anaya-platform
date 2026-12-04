using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.WorkOrders;

/// <summary>
/// Cancels a DRAFT, RELEASED or IN_PROGRESS work order. Once an order is in
/// QC or beyond it must be resolved, not cancelled — a cancelled order's
/// issued materials stay issued (reversal is a separate stock operation).
/// </summary>
public sealed record CancelWorkOrderCommand(Guid WorkOrderId) : ICommand<WorkOrderResponse>;

public sealed class CancelWorkOrderCommandValidator : AbstractValidator<CancelWorkOrderCommand>
{
    public CancelWorkOrderCommandValidator()
    {
        RuleFor(x => x.WorkOrderId).NotEmpty();
    }
}

public sealed class CancelWorkOrderCommandHandler : IRequestHandler<CancelWorkOrderCommand, Result<WorkOrderResponse>>
{
    private readonly IWorkOrderRepository _workOrders;
    private readonly IUnitOfWork _uow;

    public CancelWorkOrderCommandHandler(IWorkOrderRepository workOrders, IUnitOfWork uow)
    {
        _workOrders = workOrders;
        _uow = uow;
    }

    public async Task<Result<WorkOrderResponse>> Handle(CancelWorkOrderCommand cmd, CancellationToken ct)
    {
        var workOrder = await _workOrders.GetByIdAsync(cmd.WorkOrderId, ct);
        if (workOrder is null)
        {
            return Result<WorkOrderResponse>.Failure(Errors.NotFound($"Work order {cmd.WorkOrderId} was not found."));
        }

        var cancelled = workOrder.Cancel();
        if (cancelled.IsFailure)
        {
            return Result<WorkOrderResponse>.Failure(cancelled.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<WorkOrderResponse>.Success(WorkOrderResponse.From(workOrder));
    }
}
