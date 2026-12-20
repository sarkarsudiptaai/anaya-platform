using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;
using Anaya.Shared.Contracts;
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
    private readonly IBatchBalanceRepository? _batchBalances;
    private readonly IBatchRepository? _batches;
    private readonly IStockValuationRepository? _valuations;
    private readonly ICogsSnapshotRepository? _cogs;
    private readonly IOutboxWriter? _outbox;
    private readonly ITenantProvider? _tenant;

    public StockPostingService(IInventoryLedgerRepository ledger, IStockBalanceRepository balances,
        IBatchBalanceRepository? batchBalances = null, IBatchRepository? batches = null,
        IStockValuationRepository? valuations = null, ICogsSnapshotRepository? cogs = null,
        IOutboxWriter? outbox = null, ITenantProvider? tenant = null)
    {
        _ledger = ledger;
        _balances = balances;
        _batchBalances = batchBalances;
        _batches = batches;
        _valuations = valuations;
        _cogs = cogs;
        _outbox = outbox;
        _tenant = tenant;
    }

    // ---- Slice 8 helpers (batch balances S-E8.3, WAC valuation S-E8.13) ----
    private async Task<Result<BatchBalance?>> GetOrCreateBatchBalanceAsync(Guid skuId, Guid storeId,
        Guid batchId, CancellationToken ct, Guid? tenantId)
    {
        if (_batchBalances is null) return Result<BatchBalance?>.Success(null);
        var existing = tenantId.HasValue
            ? await _batchBalances.GetForTenantAsync(tenantId.Value, skuId, storeId, batchId, ct)
            : await _batchBalances.GetAsync(skuId, storeId, batchId, ct);
        if (existing is not null) return Result<BatchBalance?>.Success(existing);
        var created = BatchBalance.Create(skuId, storeId, batchId);
        if (created.IsFailure) return Result<BatchBalance?>.Failure(created.Error!);
        if (tenantId.HasValue) created.Value!.TenantId = tenantId.Value;
        _batchBalances.Add(created.Value!);
        return Result<BatchBalance?>.Success(created.Value);
    }

    private async Task<Result> ValidateBatchSellableAsync(Guid batchId, Guid? tenantId, CancellationToken ct)
    {
        if (_batches is null) return Result.Success();
        var batch = tenantId.HasValue
            ? await _batches.GetForTenantAsync(tenantId.Value, batchId, ct)
            : await _batches.GetByIdAsync(batchId, ct);
        if (batch is null) return Result.Failure(Errors.Validation($"Batch {batchId} does not exist."));
        if (batch.Status != Batch.Active)
            return Result.Failure(Errors.Validation($"Batch {batch.BatchCode} is {batch.Status} and cannot be issued/sold."));
        if (batch.ExpiryDate.HasValue && batch.ExpiryDate.Value < DateOnly.FromDateTime(DateTime.UtcNow))
            return Result.Failure(Errors.Validation($"Batch {batch.BatchCode} expired {batch.ExpiryDate} and cannot be issued/sold."));
        return Result.Success();
    }

    private async Task<Result<StockValuation?>> GetOrCreateValuationAsync(Guid skuId, Guid storeId,
        CancellationToken ct, Guid? tenantId)
    {
        if (_valuations is null) return Result<StockValuation?>.Success(null);
        var existing = tenantId.HasValue
            ? await _valuations.GetForTenantAsync(tenantId.Value, skuId, storeId, ct)
            : await _valuations.GetAsync(skuId, storeId, ct);
        if (existing is not null) return Result<StockValuation?>.Success(existing);
        var created = StockValuation.Create(skuId, storeId);
        if (created.IsFailure) return Result<StockValuation?>.Failure(created.Error!);
        if (tenantId.HasValue) created.Value!.TenantId = tenantId.Value;
        _valuations.Add(created.Value!);
        return Result<StockValuation?>.Success(created.Value);
    }

    private async Task ApplyValuationInAsync(Guid skuId, Guid storeId, decimal qty,
        decimal? unitCost, CancellationToken ct, Guid? tenantId)
    {
        var v = await GetOrCreateValuationAsync(skuId, storeId, ct, tenantId);
        if (v.Value is not null) v.Value.Receive(qty, unitCost);
    }

    private async Task ApplyValuationOutAsync(Guid skuId, Guid storeId, string docType,
        Guid docId, decimal qty, CancellationToken ct, Guid? tenantId, bool recordCogs = true)
    {
        var v = await GetOrCreateValuationAsync(skuId, storeId, ct, tenantId);
        if (v.Value is null) return;
        var known = v.Value.WeightedAverageCost > 0;
        var unit = v.Value.WeightedAverageCost;
        v.Value.Issue(qty);
        if (recordCogs && _cogs is not null)
        {
            var snap = CogsSnapshot.Create(skuId, storeId, docType, docId, qty, unit, known);
            if (tenantId.HasValue) snap.TenantId = tenantId.Value;
            _cogs.Add(snap);
            // Slice 12: COGS feed for Finance's simple COGS entry/summary.
            // CostKnown=false travels with it — unknown cost is never a
            // silent zero downstream.
            if (_outbox is not null)
            {
                var tid = tenantId ?? _tenant?.TenantId ?? Guid.Empty;
                if (tid != Guid.Empty)
                    await _outbox.AddAsync("CogsSnapshot", snap.Id,
                        nameof(InventoryCogsPosted),
                        new InventoryCogsPosted(tid, snap.Id, skuId, storeId,
                            docType, docId, qty, unit, snap.Amount, known,
                            DateTimeOffset.UtcNow), ct);
            }
        }
    }

    /// <summary>S-E8.2: dispatched goods enter destination in-transit (not ATP).</summary>
    public async Task<Result> AddInTransitAsync(Guid skuId, Guid toStoreId, decimal qty,
        CancellationToken ct, Guid? tenantId = null)
    {
        var balance = await GetOrCreateBalanceAsync(skuId, toStoreId, ct, tenantId);
        if (balance.IsFailure) return Result.Failure(balance.Error!);
        return balance.Value!.AddInTransit(qty);
    }

    /// <summary>S-E8.2: receipt converts in-transit to physical up to what is
    /// in transit; any excess (receipt without dispatch record) still posts
    /// physical via PostIn by caller — here only the bucket is reduced.</summary>
    public async Task<Result> ReduceInTransitAsync(Guid skuId, Guid toStoreId, decimal qty,
        CancellationToken ct, Guid? tenantId = null)
    {
        var balance = await GetOrCreateBalanceAsync(skuId, toStoreId, ct, tenantId);
        if (balance.IsFailure) return Result.Failure(balance.Error!);
        var reduce = Math.Min(qty, balance.Value!.InTransitQty);
        return reduce <= 0 ? Result.Success() : balance.Value.WriteOffInTransit(reduce);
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
        Guid? tenantId = null, string? movementType = null, decimal? unitCost = null)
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
        if (batchId.HasValue)
        {
            var bb = await GetOrCreateBatchBalanceAsync(skuId, storeId, batchId.Value, ct, tenantId);
            if (bb.IsFailure) return Result<InventoryLedger>.Failure(bb.Error!);
            var br = bb.Value?.Receive(qty);
            if (br is { IsFailure: true }) return Result<InventoryLedger>.Failure(br.Error!);
        }
        await ApplyValuationInAsync(skuId, storeId, qty, unitCost, ct, tenantId);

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

        BatchBalance? batchBalance = null;
        if (batchId.HasValue)
        {
            var sellable = await ValidateBatchSellableAsync(batchId.Value, tenantId, ct);
            if (sellable.IsFailure) return Result<InventoryLedger>.Failure(sellable.Error!);
            var bb = await GetOrCreateBatchBalanceAsync(skuId, storeId, batchId.Value, ct, tenantId);
            if (bb.IsFailure) return Result<InventoryLedger>.Failure(bb.Error!);
            batchBalance = bb.Value;
            if (batchBalance is not null && qty > batchBalance.AvailableQty)
                return Result<InventoryLedger>.Failure(Errors.Validation(
                    $"Cannot issue {qty} from batch: only {batchBalance.AvailableQty} available in batch balance."));
        }
        var issued = balance.Value!.Issue(qty);
        if (issued.IsFailure)
        {
            return Result<InventoryLedger>.Failure(issued.Error!);
        }
        var batchIssued = batchBalance?.Issue(qty);
        if (batchIssued is { IsFailure: true }) return Result<InventoryLedger>.Failure(batchIssued.Error!);
        await ApplyValuationOutAsync(skuId, storeId, documentType, documentId, qty, ct, tenantId,
            recordCogs: movementType != InventoryLedger.TransferOut);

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
        if (batchId.HasValue)
        {
            var bb = await GetOrCreateBatchBalanceAsync(skuId, storeId, batchId.Value, ct, tenantId);
            if (bb.IsFailure) return Result<InventoryLedger>.Failure(bb.Error!);
            var br = bb.Value?.Adjust(qtyDelta);
            if (br is { IsFailure: true }) return Result<InventoryLedger>.Failure(br.Error!);
        }
        if (qtyDelta > 0) await ApplyValuationInAsync(skuId, storeId, qtyDelta, null, ct, tenantId);
        else await ApplyValuationOutAsync(skuId, storeId, documentType, documentId, -qtyDelta, ct, tenantId);

        _ledger.Add(created.Value!);
        return created;
    }
}
