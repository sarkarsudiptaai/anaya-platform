using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.SubcontractOrders;

/// <summary>
/// Marks a SENT subcontract order received: the subcontractor has delivered.
/// The goods themselves enter stock through a production receipt on the parent
/// work order — this only moves the commercial state.
/// </summary>
public sealed record MarkSubcontractOrderReceivedCommand(Guid SubcontractOrderId) : ICommand<SubcontractOrderResponse>;

public sealed class MarkSubcontractOrderReceivedCommandValidator : AbstractValidator<MarkSubcontractOrderReceivedCommand>
{
    public MarkSubcontractOrderReceivedCommandValidator()
    {
        RuleFor(x => x.SubcontractOrderId).NotEmpty();
    }
}

public sealed class MarkSubcontractOrderReceivedCommandHandler : IRequestHandler<MarkSubcontractOrderReceivedCommand, Result<SubcontractOrderResponse>>
{
    private readonly ISubcontractOrderRepository _orders;
    private readonly IUnitOfWork _uow;

    public MarkSubcontractOrderReceivedCommandHandler(ISubcontractOrderRepository orders, IUnitOfWork uow)
    {
        _orders = orders;
        _uow = uow;
    }

    public async Task<Result<SubcontractOrderResponse>> Handle(MarkSubcontractOrderReceivedCommand cmd, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.SubcontractOrderId, ct);
        if (order is null)
        {
            return Result<SubcontractOrderResponse>.Failure(Errors.NotFound($"Subcontract order {cmd.SubcontractOrderId} was not found."));
        }

        var received = order.MarkReceived();
        if (received.IsFailure)
        {
            return Result<SubcontractOrderResponse>.Failure(received.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SubcontractOrderResponse>.Success(SubcontractOrderResponse.From(order));
    }
}
