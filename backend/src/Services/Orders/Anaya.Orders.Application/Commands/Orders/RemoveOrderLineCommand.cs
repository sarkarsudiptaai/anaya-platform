using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Orders;

/// <summary>
/// Removes a line from a DRAFT order and re-derives the order total. Lines
/// are never edited — removed and re-added.
/// </summary>
public sealed record RemoveOrderLineCommand(Guid OrderId, Guid OrderLineId) : ICommand;

public sealed class RemoveOrderLineCommandValidator
    : AbstractValidator<RemoveOrderLineCommand>
{
    public RemoveOrderLineCommandValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
        RuleFor(x => x.OrderLineId).NotEmpty();
    }
}

public sealed class RemoveOrderLineCommandHandler
    : IRequestHandler<RemoveOrderLineCommand, Result>
{
    private readonly IOrderRepository _orders;
    private readonly IOrderLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public RemoveOrderLineCommandHandler(IOrderRepository orders, IOrderLineRepository lines,
        IUnitOfWork uow)
    {
        _orders = orders;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result> Handle(RemoveOrderLineCommand cmd, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.OrderId, ct);
        if (order is null)
        {
            return Result.Failure(Errors.NotFound("Order"));
        }

        if (order.Status != Domain.Order.Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Lines can only be removed from a DRAFT order (current status: {order.Status})."));
        }

        var line = await _lines.GetByIdAsync(cmd.OrderLineId, ct);
        if (line is null || line.OrderId != cmd.OrderId)
        {
            return Result.Failure(Errors.NotFound("OrderLine"));
        }

        _lines.Remove(line);

        var all = await OrderLinesHelper.ListAllAsync(_lines, cmd.OrderId, ct);
        // The removed line is staged, not yet saved: drop it from the loaded
        // list explicitly — the same shape as POS's RemoveSaleLineCommand.
        all.RemoveAll(l => l.Id == line.Id);
        var recalculated = order.Recalculate(all);
        if (recalculated.IsFailure)
        {
            return Result.Failure(recalculated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
