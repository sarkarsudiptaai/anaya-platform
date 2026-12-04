using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.SubcontractOrders;

/// <summary>Closes a RECEIVED subcontract order. A closed order is final.</summary>
public sealed record CloseSubcontractOrderCommand(Guid SubcontractOrderId) : ICommand<SubcontractOrderResponse>;

public sealed class CloseSubcontractOrderCommandValidator : AbstractValidator<CloseSubcontractOrderCommand>
{
    public CloseSubcontractOrderCommandValidator()
    {
        RuleFor(x => x.SubcontractOrderId).NotEmpty();
    }
}

public sealed class CloseSubcontractOrderCommandHandler : IRequestHandler<CloseSubcontractOrderCommand, Result<SubcontractOrderResponse>>
{
    private readonly ISubcontractOrderRepository _orders;
    private readonly IUnitOfWork _uow;

    public CloseSubcontractOrderCommandHandler(ISubcontractOrderRepository orders, IUnitOfWork uow)
    {
        _orders = orders;
        _uow = uow;
    }

    public async Task<Result<SubcontractOrderResponse>> Handle(CloseSubcontractOrderCommand cmd, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.SubcontractOrderId, ct);
        if (order is null)
        {
            return Result<SubcontractOrderResponse>.Failure(Errors.NotFound($"Subcontract order {cmd.SubcontractOrderId} was not found."));
        }

        var closed = order.Close();
        if (closed.IsFailure)
        {
            return Result<SubcontractOrderResponse>.Failure(closed.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SubcontractOrderResponse>.Success(SubcontractOrderResponse.From(order));
    }
}
