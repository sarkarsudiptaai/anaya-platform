using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Fulfilments;

/// <summary>
/// Dispatches a PACKED fulfilment — the point the stock actually leaves.
/// The over-fulfilment guard runs here: for every order line covered, the
/// quantity already fulfilled plus the quantities in all non-cancelled
/// fulfilments for that line (this one included) must not exceed what was
/// ordered. The covered order lines move from allocated to fulfilled, and
/// the fulfilment stamps its ship time. Emits
/// <c>OrderFulfilmentDispatched</c> with the lines, so Inventory can consume
/// the reservation and Finance can follow the dispatch.
/// </summary>
public sealed record DispatchFulfilmentCommand(Guid FulfilmentId)
    : ICommand<FulfilmentResponse>;

public sealed class DispatchFulfilmentCommandValidator
    : AbstractValidator<DispatchFulfilmentCommand>
{
    public DispatchFulfilmentCommandValidator()
    {
        RuleFor(x => x.FulfilmentId).NotEmpty();
    }
}

public sealed class DispatchFulfilmentCommandHandler
    : IRequestHandler<DispatchFulfilmentCommand, Result<FulfilmentResponse>>
{
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IFulfilmentLineRepository _lines;
    private readonly IOrderLineRepository _orderLines;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public DispatchFulfilmentCommandHandler(IFulfilmentRepository fulfilments,
        IFulfilmentLineRepository lines, IOrderLineRepository orderLines, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _fulfilments = fulfilments;
        _lines = lines;
        _orderLines = orderLines;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<FulfilmentResponse>> Handle(DispatchFulfilmentCommand cmd,
        CancellationToken ct)
    {
        var fulfilment = await _fulfilments.GetByIdAsync(cmd.FulfilmentId, ct);
        if (fulfilment is null)
        {
            return Result<FulfilmentResponse>.Failure(Errors.NotFound("Fulfilment"));
        }

        if (fulfilment.Status != Domain.Fulfilment.Packed)
        {
            return Result<FulfilmentResponse>.Failure(Errors.Validation(
                $"Only a PACKED fulfilment can be dispatched (current status: {fulfilment.Status})."));
        }

        var lines = await FulfilmentLinesHelper.ListAllAsync(_lines, cmd.FulfilmentId, ct);
        if (lines.Count == 0)
        {
            return Result<FulfilmentResponse>.Failure(Errors.Validation(
                "A fulfilment cannot be dispatched without at least one line."));
        }

        // Over-fulfilment guard: per order line, already fulfilled + every
        // non-cancelled fulfilment's quantity for that line must stay within
        // what was ordered. Several fulfilments may split one order line.
        var orderLines = new Dictionary<Guid, Domain.OrderLine>();
        foreach (var line in lines)
        {
            if (!orderLines.TryGetValue(line.OrderLineId, out var orderLine))
            {
                orderLine = await _orderLines.GetByIdAsync(line.OrderLineId, ct);
                if (orderLine is null)
                {
                    return Result<FulfilmentResponse>.Failure(Errors.NotFound("OrderLine"));
                }

                orderLines[line.OrderLineId] = orderLine;
            }

            var planned = await PlannedQtyAsync(line.OrderLineId, ct);
            if (orderLine.QtyFulfilled + planned > orderLine.QtyOrdered)
            {
                return Result<FulfilmentResponse>.Failure(Errors.Validation(
                    $"Dispatching would over-fulfil order line {line.OrderLineId}: " +
                    $"ordered {orderLine.QtyOrdered}, already fulfilled {orderLine.QtyFulfilled}, " +
                    $"planned across fulfilments {planned}."));
            }
        }

        foreach (var line in lines)
        {
            var fulfilled = orderLines[line.OrderLineId].Fulfil(line.Qty);
            if (fulfilled.IsFailure)
            {
                return Result<FulfilmentResponse>.Failure(fulfilled.Error!);
            }
        }

        var dispatched = fulfilment.Dispatch();
        if (dispatched.IsFailure)
        {
            return Result<FulfilmentResponse>.Failure(dispatched.Error!);
        }

        await _outbox.AddAsync("Fulfilment", fulfilment.Id,
            nameof(OrderFulfilmentDispatched),
            new OrderFulfilmentDispatched(_tenant.TenantId, fulfilment.Id,
                fulfilment.OrderId, fulfilment.WarehouseId,
                lines.Select(l => new OrderLineItem(orderLines[l.OrderLineId].SkuId, l.Qty))
                    .ToList(),
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<FulfilmentResponse>.Success(FulfilmentResponse.From(fulfilment));
    }

    /// <summary>
    /// The total quantity planned for one order line across all non-cancelled
    /// fulfilments (this one included). Cancelled fulfilments plan nothing.
    /// </summary>
    private async Task<decimal> PlannedQtyAsync(Guid orderLineId, CancellationToken ct)
    {
        var planned = 0m;
        var page = 1;
        var seen = new HashSet<Guid>();
        while (true)
        {
            var batch = await _lines.ListAsync(l => l.OrderLineId == orderLineId,
                new PaginationParams(page, 100), ct);
            foreach (var line in batch.Items)
            {
                if (!seen.Add(line.FulfilmentId))
                {
                    continue;
                }

                // Sum this fulfilment's lines for the order line once.
                var fulfilmentLines = await FulfilmentLinesHelper.ListAllAsync(
                    _lines, line.FulfilmentId, ct);
                var fulfilment = await _fulfilments.GetByIdAsync(line.FulfilmentId, ct);
                // Slice 9 fix: already-dispatched fulfilments are counted in
                // QtyFulfilled; including them here double-counted and made
                // every split fulfilment's second dispatch fail the guard.
                if (fulfilment is not null && fulfilment.Status is not (
                    Domain.Fulfilment.Cancelled or Domain.Fulfilment.Dispatched
                    or Domain.Fulfilment.Delivered
                    or Domain.Fulfilment.PartiallyDelivered))
                {
                    planned += fulfilmentLines
                        .Where(fl => fl.OrderLineId == orderLineId)
                        .Sum(fl => fl.Qty);
                }
            }

            if (batch.Items.Count < 100)
            {
                break;
            }

            page++;
        }

        return planned;
    }
}
