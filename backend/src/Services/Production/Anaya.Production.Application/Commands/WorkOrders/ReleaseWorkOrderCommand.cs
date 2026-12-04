using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.WorkOrders;

/// <summary>
/// Releases a DRAFT work order: materials may now be issued against it.
/// Outbox <c>ProductionWorkOrderReleased</c>.
/// </summary>
public sealed record ReleaseWorkOrderCommand(Guid WorkOrderId) : ICommand<WorkOrderResponse>;

public sealed class ReleaseWorkOrderCommandValidator : AbstractValidator<ReleaseWorkOrderCommand>
{
    public ReleaseWorkOrderCommandValidator()
    {
        RuleFor(x => x.WorkOrderId).NotEmpty();
    }
}

public sealed class ReleaseWorkOrderCommandHandler : IRequestHandler<ReleaseWorkOrderCommand, Result<WorkOrderResponse>>
{
    private readonly IWorkOrderRepository _workOrders;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ReleaseWorkOrderCommandHandler(IWorkOrderRepository workOrders, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _workOrders = workOrders;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<WorkOrderResponse>> Handle(ReleaseWorkOrderCommand cmd, CancellationToken ct)
    {
        var workOrder = await _workOrders.GetByIdAsync(cmd.WorkOrderId, ct);
        if (workOrder is null)
        {
            return Result<WorkOrderResponse>.Failure(Errors.NotFound($"Work order {cmd.WorkOrderId} was not found."));
        }

        var released = workOrder.Release();
        if (released.IsFailure)
        {
            return Result<WorkOrderResponse>.Failure(released.Error!);
        }

        await _outbox.AddAsync("WorkOrder", workOrder.Id, nameof(ProductionWorkOrderReleased),
            new ProductionWorkOrderReleased(_tenant.TenantId, workOrder.Id, workOrder.WoNumber,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<WorkOrderResponse>.Success(WorkOrderResponse.From(workOrder));
    }
}
