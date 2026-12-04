using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.WorkOrders;

/// <summary>Starts a RELEASED work order: production is underway.</summary>
public sealed record StartWorkOrderCommand(Guid WorkOrderId) : ICommand<WorkOrderResponse>;

public sealed class StartWorkOrderCommandValidator : AbstractValidator<StartWorkOrderCommand>
{
    public StartWorkOrderCommandValidator()
    {
        RuleFor(x => x.WorkOrderId).NotEmpty();
    }
}

public sealed class StartWorkOrderCommandHandler : IRequestHandler<StartWorkOrderCommand, Result<WorkOrderResponse>>
{
    private readonly IWorkOrderRepository _workOrders;
    private readonly IUnitOfWork _uow;

    public StartWorkOrderCommandHandler(IWorkOrderRepository workOrders, IUnitOfWork uow)
    {
        _workOrders = workOrders;
        _uow = uow;
    }

    public async Task<Result<WorkOrderResponse>> Handle(StartWorkOrderCommand cmd, CancellationToken ct)
    {
        var workOrder = await _workOrders.GetByIdAsync(cmd.WorkOrderId, ct);
        if (workOrder is null)
        {
            return Result<WorkOrderResponse>.Failure(Errors.NotFound($"Work order {cmd.WorkOrderId} was not found."));
        }

        var started = workOrder.Start();
        if (started.IsFailure)
        {
            return Result<WorkOrderResponse>.Failure(started.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<WorkOrderResponse>.Success(WorkOrderResponse.From(workOrder));
    }
}
