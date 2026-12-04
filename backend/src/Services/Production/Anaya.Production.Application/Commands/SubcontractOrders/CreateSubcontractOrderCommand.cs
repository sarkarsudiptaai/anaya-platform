using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.SubcontractOrders;

/// <summary>
/// Creates a subcontract order (DRAFT) against an ACTIVE subcontractor and an
/// existing work order. The subcontracted goods themselves come back through a
/// production receipt on the parent work order.
/// </summary>
public sealed record CreateSubcontractOrderCommand(CreateSubcontractOrderRequest Request) : ICommand<SubcontractOrderResponse>;

public sealed class CreateSubcontractOrderCommandValidator : AbstractValidator<CreateSubcontractOrderCommand>
{
    public CreateSubcontractOrderCommandValidator()
    {
        RuleFor(x => x.Request.SubcontractorId).NotEmpty();
        RuleFor(x => x.Request.WoId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
    }
}

public sealed class CreateSubcontractOrderCommandHandler : IRequestHandler<CreateSubcontractOrderCommand, Result<SubcontractOrderResponse>>
{
    private readonly ISubcontractOrderRepository _orders;
    private readonly ISubcontractorRepository _subcontractors;
    private readonly IWorkOrderRepository _workOrders;
    private readonly IUnitOfWork _uow;

    public CreateSubcontractOrderCommandHandler(ISubcontractOrderRepository orders,
        ISubcontractorRepository subcontractors, IWorkOrderRepository workOrders, IUnitOfWork uow)
    {
        _orders = orders;
        _subcontractors = subcontractors;
        _workOrders = workOrders;
        _uow = uow;
    }

    public async Task<Result<SubcontractOrderResponse>> Handle(CreateSubcontractOrderCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var subcontractor = await _subcontractors.GetByIdAsync(request.SubcontractorId, ct);
        if (subcontractor is null)
        {
            return Result<SubcontractOrderResponse>.Failure(Errors.Validation("Subcontractor does not exist."));
        }

        if (subcontractor.Status != Domain.Subcontractor.Active)
        {
            return Result<SubcontractOrderResponse>.Failure(Errors.Validation(
                $"Subcontract orders can only be raised against an ACTIVE subcontractor (current status: {subcontractor.Status})."));
        }

        if (!await _workOrders.ExistsAsync(w => w.Id == request.WoId, ct))
        {
            return Result<SubcontractOrderResponse>.Failure(Errors.Validation("Work order does not exist."));
        }

        var created = Domain.SubcontractOrder.Create(request.SubcontractorId, request.WoId, request.Qty);
        if (created.IsFailure)
        {
            return Result<SubcontractOrderResponse>.Failure(created.Error!);
        }

        var order = created.Value!;
        _orders.Add(order);
        await _uow.SaveChangesAsync(ct);
        return Result<SubcontractOrderResponse>.Success(SubcontractOrderResponse.From(order));
    }
}
