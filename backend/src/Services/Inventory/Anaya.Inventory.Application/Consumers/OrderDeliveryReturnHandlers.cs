using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// Slice 9 (S-E7.4/S-E7.5) stock legs: RTO goods and partial-delivery
/// refused/damaged goods are physically back at the fulfilling store.
/// Same shape as returns L6: post IN then quarantine the same qty in one
/// transaction — available unchanged until condition inspection decides
/// restock/dispose. Never straight back to available, never negative.
/// Inbox-idempotent per delivery; empty store fails (nack/retry), never
/// guessed. Ledger stays quantities-only.
/// </summary>
public sealed class OrderDeliveryRtoReceivedHandler
{
    private readonly DeliveryReturnStockLeg _leg;
    public OrderDeliveryRtoReceivedHandler(IInboxStore inbox,
        IStockBalanceRepository balances, StockPostingService posting,
        IUnitOfWork uow, IOutboxWriter outbox)
        => _leg = new DeliveryReturnStockLeg(inbox, balances, posting, uow, outbox);

    public Task<Result> HandleAsync(OrderDeliveryRtoReceived evt, CancellationToken ct = default)
        => _leg.HandleAsync($"OrderDeliveryRtoReceived:{evt.DeliveryId}", evt.TenantId,
            evt.StoreId, evt.DeliveryId, "RTO", evt.Lines, ct);
}

public sealed class OrderDeliveryPartiallyDeliveredHandler
{
    private readonly DeliveryReturnStockLeg _leg;
    public OrderDeliveryPartiallyDeliveredHandler(IInboxStore inbox,
        IStockBalanceRepository balances, StockPostingService posting,
        IUnitOfWork uow, IOutboxWriter outbox)
        => _leg = new DeliveryReturnStockLeg(inbox, balances, posting, uow, outbox);

    public Task<Result> HandleAsync(OrderDeliveryPartiallyDelivered evt,
        CancellationToken ct = default)
    {
        // No refused/damaged goods = no stock leg; ack as a clean no-op.
        if (evt.RefusedOrDamagedLines is null || evt.RefusedOrDamagedLines.Count == 0)
            return Task.FromResult(Result.Success());
        return _leg.HandleAsync($"OrderDeliveryPartiallyDelivered:{evt.DeliveryId}",
            evt.TenantId, evt.StoreId, evt.DeliveryId, "DELIVERY_REFUSAL",
            evt.RefusedOrDamagedLines, ct);
    }
}

internal sealed class DeliveryReturnStockLeg
{
    private readonly IInboxStore _inbox;
    private readonly IStockBalanceRepository _balances;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;

    public DeliveryReturnStockLeg(IInboxStore inbox, IStockBalanceRepository balances,
        StockPostingService posting, IUnitOfWork uow, IOutboxWriter outbox)
    {
        _inbox = inbox; _balances = balances; _posting = posting;
        _uow = uow; _outbox = outbox;
    }

    public async Task<Result> HandleAsync(string eventId, Guid tenantId, Guid storeId,
        Guid deliveryId, string documentType, IReadOnlyList<OrderLineItem> rawLines,
        CancellationToken ct)
    {
        if (!await _inbox.TryRecordAsync(eventId, tenantId, ct))
            return Result.Success();
        if (storeId == Guid.Empty)
            return Result.Failure(Errors.Validation(
                $"{documentType} for delivery {deliveryId} carries no StoreId; cannot post goods in."));
        if (rawLines is null || rawLines.Count == 0)
            return Result.Failure(Errors.Validation(
                $"{documentType} for delivery {deliveryId} carries no lines."));

        var lines = rawLines.GroupBy(l => l.SkuId)
            .Select(g => (SkuId: g.Key, Qty: g.Sum(l => l.Qty),
                AnyNonPositive: g.Any(l => l.Qty <= 0))).ToList();
        foreach (var line in lines)
            if (line.AnyNonPositive || line.Qty <= 0)
                return Result.Failure(Errors.Validation(
                    $"{documentType} line for SKU {line.SkuId} has a non-positive quantity."));

        foreach (var line in lines)
        {
            var row = await _posting.PostInAsync(line.SkuId, storeId, documentType,
                deliveryId, null, line.Qty, null, null, null, ct, tenantId);
            if (row.IsFailure) return Result.Failure(row.Error!);
            var balance = await _balances.GetBySkuStoreForTenantAsync(
                tenantId, line.SkuId, storeId, ct);
            if (balance is null) return Result.Failure(Errors.NotFound("StockBalance"));
            var quarantined = balance.Quarantine(line.Qty);
            if (quarantined.IsFailure) return Result.Failure(quarantined.Error!);
            await _outbox.AddAsync("StockBalance", balance.Id,
                nameof(InventoryStockQuarantined),
                new InventoryStockQuarantined(tenantId, line.SkuId, storeId,
                    line.Qty, null, DateTimeOffset.UtcNow), ct);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
