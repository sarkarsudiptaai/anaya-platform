using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.WorkOrders;

/// <summary>Closes a COMPLETED work order. A closed order is final.</summary>
public sealed record CloseWorkOrderCommand(Guid WorkOrderId) : ICommand<WorkOrderResponse>;

public sealed class CloseWorkOrderCommandValidator : AbstractValidator<CloseWorkOrderCommand>
{
    public CloseWorkOrderCommandValidator()
    {
        RuleFor(x => x.WorkOrderId).NotEmpty();
    }
}

public sealed class CloseWorkOrderCommandHandler : IRequestHandler<CloseWorkOrderCommand, Result<WorkOrderResponse>>
{
    private readonly IWorkOrderRepository _workOrders;
    private readonly IUnitOfWork _uow;

    public CloseWorkOrderCommandHandler(IWorkOrderRepository workOrders, IUnitOfWork uow)
    {
        _workOrders = workOrders;
        _uow = uow;
    }

    public async Task<Result<WorkOrderResponse>> Handle(CloseWorkOrderCommand cmd, CancellationToken ct)
    {
        var workOrder = await _workOrders.GetByIdAsync(cmd.WorkOrderId, ct);
        if (workOrder is null)
        {
            return Result<WorkOrderResponse>.Failure(Errors.NotFound($"Work order {cmd.WorkOrderId} was not found."));
        }

        var closed = workOrder.Close();
        if (closed.IsFailure)
        {
            return Result<WorkOrderResponse>.Failure(closed.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<WorkOrderResponse>.Success(WorkOrderResponse.From(workOrder));
    }
}
