using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.WorkOrders;

/// <summary>
/// Submits an IN_PROGRESS work order for QC: the shop floor says production is
/// done. The order waits here until a QC inspection passes it — only then can
/// finished goods be received.
/// </summary>
public sealed record SubmitWorkOrderForQcCommand(Guid WorkOrderId) : ICommand<WorkOrderResponse>;

public sealed class SubmitWorkOrderForQcCommandValidator : AbstractValidator<SubmitWorkOrderForQcCommand>
{
    public SubmitWorkOrderForQcCommandValidator()
    {
        RuleFor(x => x.WorkOrderId).NotEmpty();
    }
}

public sealed class SubmitWorkOrderForQcCommandHandler : IRequestHandler<SubmitWorkOrderForQcCommand, Result<WorkOrderResponse>>
{
    private readonly IWorkOrderRepository _workOrders;
    private readonly IUnitOfWork _uow;

    public SubmitWorkOrderForQcCommandHandler(IWorkOrderRepository workOrders, IUnitOfWork uow)
    {
        _workOrders = workOrders;
        _uow = uow;
    }

    public async Task<Result<WorkOrderResponse>> Handle(SubmitWorkOrderForQcCommand cmd, CancellationToken ct)
    {
        var workOrder = await _workOrders.GetByIdAsync(cmd.WorkOrderId, ct);
        if (workOrder is null)
        {
            return Result<WorkOrderResponse>.Failure(Errors.NotFound($"Work order {cmd.WorkOrderId} was not found."));
        }

        var submitted = workOrder.SubmitForQc();
        if (submitted.IsFailure)
        {
            return Result<WorkOrderResponse>.Failure(submitted.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<WorkOrderResponse>.Success(WorkOrderResponse.From(workOrder));
    }
}
