using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.SubcontractOrders;

/// <summary>Sends a DRAFT subcontract order to the subcontractor.</summary>
public sealed record SendSubcontractOrderCommand(Guid SubcontractOrderId) : ICommand<SubcontractOrderResponse>;

public sealed class SendSubcontractOrderCommandValidator : AbstractValidator<SendSubcontractOrderCommand>
{
    public SendSubcontractOrderCommandValidator()
    {
        RuleFor(x => x.SubcontractOrderId).NotEmpty();
    }
}

public sealed class SendSubcontractOrderCommandHandler : IRequestHandler<SendSubcontractOrderCommand, Result<SubcontractOrderResponse>>
{
    private readonly ISubcontractOrderRepository _orders;
    private readonly IUnitOfWork _uow;

    public SendSubcontractOrderCommandHandler(ISubcontractOrderRepository orders, IUnitOfWork uow)
    {
        _orders = orders;
        _uow = uow;
    }

    public async Task<Result<SubcontractOrderResponse>> Handle(SendSubcontractOrderCommand cmd, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.SubcontractOrderId, ct);
        if (order is null)
        {
            return Result<SubcontractOrderResponse>.Failure(Errors.NotFound($"Subcontract order {cmd.SubcontractOrderId} was not found."));
        }

        var sent = order.Send();
        if (sent.IsFailure)
        {
            return Result<SubcontractOrderResponse>.Failure(sent.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SubcontractOrderResponse>.Success(SubcontractOrderResponse.From(order));
    }
}
