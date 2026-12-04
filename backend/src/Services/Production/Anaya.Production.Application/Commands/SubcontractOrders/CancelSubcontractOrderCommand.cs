using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.SubcontractOrders;

/// <summary>Cancels a DRAFT or SENT subcontract order.</summary>
public sealed record CancelSubcontractOrderCommand(Guid SubcontractOrderId) : ICommand<SubcontractOrderResponse>;

public sealed class CancelSubcontractOrderCommandValidator : AbstractValidator<CancelSubcontractOrderCommand>
{
    public CancelSubcontractOrderCommandValidator()
    {
        RuleFor(x => x.SubcontractOrderId).NotEmpty();
    }
}

public sealed class CancelSubcontractOrderCommandHandler : IRequestHandler<CancelSubcontractOrderCommand, Result<SubcontractOrderResponse>>
{
    private readonly ISubcontractOrderRepository _orders;
    private readonly IUnitOfWork _uow;

    public CancelSubcontractOrderCommandHandler(ISubcontractOrderRepository orders, IUnitOfWork uow)
    {
        _orders = orders;
        _uow = uow;
    }

    public async Task<Result<SubcontractOrderResponse>> Handle(CancelSubcontractOrderCommand cmd, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.SubcontractOrderId, ct);
        if (order is null)
        {
            return Result<SubcontractOrderResponse>.Failure(Errors.NotFound($"Subcontract order {cmd.SubcontractOrderId} was not found."));
        }

        var cancelled = order.Cancel();
        if (cancelled.IsFailure)
        {
            return Result<SubcontractOrderResponse>.Failure(cancelled.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SubcontractOrderResponse>.Success(SubcontractOrderResponse.From(order));
    }
}
