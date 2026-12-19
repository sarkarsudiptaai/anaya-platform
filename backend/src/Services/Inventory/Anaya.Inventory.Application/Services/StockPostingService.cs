using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Services;

/// <summary>
/// The one place that writes stock: every physical movement goes through here,
/// so the ledger row and the balance projection are always written together
/// and commit in the same transaction (the caller saves, never this service).
/// The ledger is append-only and quantities-only; the balance is its
/// projection. Holds (reservations, allocations, quarantine) do NOT go through
/// here — they change the balance buckets only, never the ledger.
/// </summary>
public sealed class StockPostingService
{
    private readonly IInventoryLedgerRepository _ledger;
    private readonly IStockBalanceRepository _balances;

    public StockPostingService(IInventoryLedgerRepository ledger, IStockBalanceRepository balances)
    {
        _ledger = ledger;
        _balances = balances;
    }

    /// <summary>
    /// Gets the balance for a (SKU, store) pair, creating the zero row on first movement.
    /// Pass <paramref name="tenantId"/> from a background consumer: the event, not the
    /// ambient provider, is the tenant authority there, and the ambient provider in a
    /// worker falls back to the configured default tenant. When it is set, the lookup
    /// bypasses the ambient tenant filter (see
    /// <c>IStockBalanceRepository.GetBySkuStoreForTenantAsync</c>) and the new row is
    /// stamped with it explicitly — the DbContext only stamps TenantId when it is
    /// empty, so an explicit value is preserved. API callers pass nothing: the
    /// ambient provider stamps the row.
    /// </summary>
    public async Task<Result<StockBalance>> GetOrCreateBalanceAsync(Guid skuId, Guid storeId,
        CancellationToken ct, Guid? tenantId = null)
    {
        var balance = tenantId.HasValue
            ? await _balances.GetBySkuStoreForTenantAsync(tenantId.Value, skuId, storeId, ct)
            : await _balances.GetBySkuStoreAsync(skuId, storeId, ct);
        if (balance is not null)
        {
            return Result<StockBalance>.Success(balance);
        }

        var created = StockBalance.Create(skuId, storeId);
        if (created.IsFailure)
        {
            return Result<StockBalance>.Failure(created.Error!);
        }

        if (tenantId.HasValue)
        {
            created.Value!.TenantId = tenantId.Value;
        }

        _balances.Add(created.Value!);
        return created;
    }

    /// <summary>
    /// Writes a ledger row for a balance change the caller already applied in
    /// this transaction (reservation consumption, quarantine disposal): the
    /// ledger row is the audit trail, the balance move already happened. Use
    /// only for those two cases — every other movement goes through
    /// <c>PostInAsync</c> / <c>PostOutAsync</c> / <c>PostAdjustmentAsync</c>,
    /// which apply the balance change themselves.
    /// </summary>
    public Task<Result<InventoryLedger>> PostLedgerOnlyAsync(Guid skuId, Guid storeId,
        string documentType, Guid documentId, string? documentNumber, string movementType,
        decimal qty, Guid? uomId, Guid? batchId, string? idempotencyKey, Guid? tenantId = null)
    {
        var created = InventoryLedger.Create(skuId, storeId, documentType, documentId,
            documentNumber, movementType, qty, uomId, batchId, idempotencyKey);
        if (created.IsFailure)
        {
            return Task.FromResult(Result<InventoryLedger>.Failure(created.Error!));
        }

        if (tenantId.HasValue)
        {
            created.Value!.TenantId = tenantId.Value;
        }

        _ledger.Add(created.Value!);
        return Task.FromResult(created);
    }

    /// <summary>
    /// Posts a physical receipt (goods receipt, production receipt, transfer in):
    /// ledger IN row + physical stock up. <paramref name="movementType"/>
    /// overrides the ledger movement for transfer receipts
    /// (<see cref="InventoryLedger.TransferIn"/>), the convention the
    /// transfer document and the manual TransferStock API both name.
    /// </summary>
    public async Task<Result<InventoryLedger>> PostInAsync(Guid skuId, Guid storeId,
        string documentType, Guid documentId, string? documentNumber, decimal qty,
        Guid? uomId, Guid? batchId, string? idempotencyKey, CancellationToken ct,
        Guid? tenantId = null, string? movementType = null)
    {
        var created = InventoryLedger.Create(skuId, storeId, documentType, documentId,
            documentNumber, movementType ?? InventoryLedger.In, qty, uomId, batchId, idempotencyKey);
        if (created.IsFailure)
        {
            return Result<InventoryLedger>.Failure(created.Error!);
        }

        if (tenantId.HasValue)
        {
            created.Value!.TenantId = tenantId.Value;
        }

        var balance = await GetOrCreateBalanceAsync(skuId, storeId, ct, tenantId);
        if (balance.IsFailure)
        {
            return Result<InventoryLedger>.Failure(balance.Error!);
        }

        var received = balance.Value!.Receive(qty);
        if (received.IsFailure)
        {
            return Result<InventoryLedger>.Failure(received.Error!);
        }

        _ledger.Add(created.Value!);
        return created;
    }

    /// <summary>
    /// Posts a physical issue (raw-material issue, transfer out, disposal):
    /// ledger OUT row + physical stock down, from uncommitted stock only.
    /// <paramref name="movementType"/> overrides the ledger movement for
    /// transfer dispatches (<see cref="InventoryLedger.TransferOut"/>), the
    /// convention the transfer document and the manual TransferStock API
    /// both name.
    /// </summary>
    public async Task<Result<InventoryLedger>> PostOutAsync(Guid skuId, Guid storeId,
        string documentType, Guid documentId, string? documentNumber, decimal qty,
        Guid? uomId, Guid? batchId, string? idempotencyKey, CancellationToken ct,
        Guid? tenantId = null, string? movementType = null)
    {
        var created = InventoryLedger.Create(skuId, storeId, documentType, documentId,
            documentNumber, movementType ?? InventoryLedger.Out, qty, uomId, batchId, idempotencyKey);
        if (created.IsFailure)
        {
            return Result<InventoryLedger>.Failure(created.Error!);
        }

        if (tenantId.HasValue)
        {
            created.Value!.TenantId = tenantId.Value;
        }

        var balance = await GetOrCreateBalanceAsync(skuId, storeId, ct, tenantId);
        if (balance.IsFailure)
        {
            return Result<InventoryLedger>.Failure(balance.Error!);
        }

        var issued = balance.Value!.Issue(qty);
        if (issued.IsFailure)
        {
            return Result<InventoryLedger>.Failure(issued.Error!);
        }

        _ledger.Add(created.Value!);
        return created;
    }

    /// <summary>
    /// Posts a signed correction (approved adjustment, cycle-count variance):
    /// ledger ADJUSTMENT row + physical stock moved by the delta. A negative
    /// delta that would take physical stock below zero fails the whole posting.
    /// </summary>
    public async Task<Result<InventoryLedger>> PostAdjustmentAsync(Guid skuId, Guid storeId,
        string documentType, Guid documentId, string? documentNumber, decimal qtyDelta,
        Guid? uomId, Guid? batchId, string? idempotencyKey, CancellationToken ct,
        Guid? tenantId = null)
    {
        var created = InventoryLedger.Create(skuId, storeId, documentType, documentId,
            documentNumber, InventoryLedger.Adjustment, Math.Abs(qtyDelta), uomId, batchId,
            idempotencyKey);
        if (created.IsFailure)
        {
            return Result<InventoryLedger>.Failure(created.Error!);
        }

        if (tenantId.HasValue)
        {
            created.Value!.TenantId = tenantId.Value;
        }

        var balance = await GetOrCreateBalanceAsync(skuId, storeId, ct, tenantId);
        if (balance.IsFailure)
        {
            return Result<InventoryLedger>.Failure(balance.Error!);
        }

        var adjusted = balance.Value!.Adjust(qtyDelta);
        if (adjusted.IsFailure)
        {
            return Result<InventoryLedger>.Failure(adjusted.Error!);
        }

        _ledger.Add(created.Value!);
        return created;
    }
}
