using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// L11 — consumer of ProcurementSupplierReturnCompleted: the returned goods
/// have left for the supplier, so this posts them out of stock (ledger OUT,
/// document type SUPPLIER_RETURN, document id SupplierReturnId) from the
/// store copied from the GRN onto the return at create (integration pass
/// §8, 2026-12-19) — exactly the store the GRN leg posted them into. The
/// cumulative cap in Procurement keeps total returns within the GRN's
/// accepted quantity; stock reserved/allocated/quarantined for another
/// channel is never taken, so a return that would break a hold fails and
/// the worker nacks/requeues rather than silently diverging.
///
/// Idempotent via inbox_events (event id
/// ProcurementSupplierReturnCompleted:{SupplierReturnId}): a redelivery is
/// a no-op. Tenant and store come from the event; an empty store (a stale
/// pre-2026-12-19 payload, which carried no StoreId) fails and requeues
/// rather than guessing. No Inventory outbox event is emitted: the
/// stock-out mirrors Procurement's own event, already on the bus. The
/// quantity is validated before posting, so a failure mutates nothing and
/// the retry re-attempts cleanly.
/// </summary>
public sealed class ProcurementSupplierReturnCompletedHandler
{
    private readonly IInboxStore _inbox;
    private readonly IStockBalanceRepository _balances;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;

    public ProcurementSupplierReturnCompletedHandler(IInboxStore inbox,
        IStockBalanceRepository balances, StockPostingService posting, IUnitOfWork uow)
    {
        _inbox = inbox;
        _balances = balances;
        _posting = posting;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(ProcurementSupplierReturnCompleted evt,
        CancellationToken ct = default)
    {
        var eventId = $"ProcurementSupplierReturnCompleted:{evt.SupplierReturnId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        if (evt.StoreId == Guid.Empty)
        {
            return Result.Failure(Errors.Validation(
                $"ProcurementSupplierReturnCompleted {evt.SupplierReturnId} carries no " +
                "StoreId; cannot post the returned goods out."));
        }

        if (evt.SkuId == Guid.Empty || evt.Qty <= 0)
        {
            return Result.Failure(Errors.Validation(
                $"ProcurementSupplierReturnCompleted {evt.SupplierReturnId} carries a " +
                "missing SKU or a non-positive quantity."));
        }

        var balance = await _balances.GetBySkuStoreForTenantAsync(
            evt.TenantId, evt.SkuId, evt.StoreId, ct);
        var available = balance?.Available() ?? 0m;
        if (evt.Qty > available)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot post supplier return {evt.SupplierReturnId} out: SKU {evt.SkuId} " +
                $"needs {evt.Qty} but only {available} is available at store {evt.StoreId}."));
        }

        var row = await _posting.PostOutAsync(evt.SkuId, evt.StoreId, "SUPPLIER_RETURN",
            evt.SupplierReturnId, null, evt.Qty, null, null, null, ct, evt.TenantId);
        if (row.IsFailure)
        {
            return Result.Failure(row.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
