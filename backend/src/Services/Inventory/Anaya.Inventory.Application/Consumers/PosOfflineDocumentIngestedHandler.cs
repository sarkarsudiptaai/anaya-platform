using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Inventory.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// Downstream consumer for offline handheld documents (Slice 7, landing
/// the S-E4.5 deferral for Inventory-owned types):
///  - COUNT: creates a cycle count for the store (or adds to the
///    referenced IN_PROGRESS count), system quantity snapshotted from
///    the balance at posting time — never caller-supplied (blind count,
///    S-E6.4) — and completes it for variance review. It does NOT
///    auto-post variances: a person reviews the recount queue and posts
///    (human approval for stock changes).
///  - SCAN_DEDUCT: posts each scanned line out of the store atomically
///    against governed availability (S-E6.9); insufficient ATP fails the
///    whole document (worker requeues / exception path), never negative
///    stock, never a half-deducted document.
/// RECEIVE_DRAFT / PICK_CONFIRM / RETURN belong to Procurement /
/// Warehouse / Returns consumers on their own queues — acked here.
/// Idempotent via inbox (event id per ingestion).
/// </summary>
public sealed class PosOfflineDocumentIngestedHandler
{
    private readonly IInboxStore _inbox;
    private readonly ICycleCountRepository _counts;
    private readonly ICycleCountLineRepository _countLines;
    private readonly IStockBalanceRepository _balances;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;

    public PosOfflineDocumentIngestedHandler(IInboxStore inbox,
        ICycleCountRepository counts, ICycleCountLineRepository countLines,
        IStockBalanceRepository balances, StockPostingService posting,
        IUnitOfWork uow)
    {
        _inbox = inbox; _counts = counts; _countLines = countLines;
        _balances = balances; _posting = posting; _uow = uow;
    }

    public async Task<Result> HandleAsync(PosOfflineDocumentIngested evt,
        CancellationToken ct = default)
    {
        var type = (evt.DocumentType ?? string.Empty).Trim().ToUpperInvariant();
        if (type is not ("COUNT" or "SCAN_DEDUCT"))
            return Result.Success(); // owned by another service's consumer
        var eventId = $"PosOfflineDocumentIngested:{evt.IngestionId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
            return Result.Success();
        if (evt.StoreId == Guid.Empty)
            return Result.Failure(Errors.Validation(
                "Offline handheld document carries no StoreId."));
        var lines = evt.Lines ?? Array.Empty<PosOfflineDocumentLineItem>();
        if (lines.Count == 0)
            return Result.Failure(Errors.Validation(
                $"{type} document carries no scanned lines; refusing to guess."));

        return type == "COUNT"
            ? await CountAsync(evt, lines, ct)
            : await ScanDeductAsync(evt, lines, ct);
    }

    private async Task<Result> CountAsync(PosOfflineDocumentIngested evt,
        IReadOnlyList<PosOfflineDocumentLineItem> lines, CancellationToken ct)
    {
        CycleCount? count = null;
        if (Guid.TryParse(evt.Reference, out var countId))
            count = await _counts.GetByIdAsync(countId, ct);
        if (count is null)
        {
            var created = CycleCount.Create(evt.StoreId,
                DateOnly.FromDateTime(evt.OccurredAt.UtcDateTime),
                evt.OperatorId);
            if (created.IsFailure) return Result.Failure(created.Error!);
            count = created.Value!;
            count.TenantId = evt.TenantId;
            var started = count.Start();
            if (started.IsFailure) return Result.Failure(started.Error!);
            _counts.Add(count);
        }
        else if (count.Status != CycleCount.InProgress)
        {
            return Result.Failure(Errors.Validation(
                $"Referenced cycle count is {count.Status}, not IN_PROGRESS."));
        }

        // Aggregate scans per SKU (continuous scanning accumulates).
        foreach (var group in lines.GroupBy(l => l.SkuId))
        {
            var counted = group.Sum(l => l.Qty);
            if (counted < 0)
                return Result.Failure(Errors.Validation(
                    $"Counted quantity for SKU {group.Key} is negative."));
            var balance = await _balances.GetBySkuStoreForTenantAsync(
                evt.TenantId, group.Key, evt.StoreId, ct);
            var systemQty = balance?.PhysicalQty ?? 0m;
            var existing = (await _countLines.ListAsync(
                l => l.CycleCountId == count.Id && l.SkuId == group.Key,
                new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
            if (existing is not null)
            {
                var recount = existing.Recount(counted);
                if (recount.IsFailure) return Result.Failure(recount.Error!);
                continue;
            }
            var line = CycleCountLine.Create(count.Id, group.Key,
                systemQty, counted);
            if (line.IsFailure) return Result.Failure(line.Error!);
            line.Value!.TenantId = evt.TenantId;
            _countLines.Add(line.Value);
        }
        var completed = count.Complete();
        if (completed.IsFailure) return Result.Failure(completed.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    private async Task<Result> ScanDeductAsync(
        PosOfflineDocumentIngested evt,
        IReadOnlyList<PosOfflineDocumentLineItem> lines, CancellationToken ct)
    {
        foreach (var group in lines.GroupBy(l => l.SkuId))
        {
            var qty = group.Sum(l => l.Qty);
            if (qty <= 0)
                return Result.Failure(Errors.Validation(
                    $"SCAN_DEDUCT line for SKU {group.Key} is not positive."));
            var balance = await _balances.GetBySkuStoreForTenantAsync(
                evt.TenantId, group.Key, evt.StoreId, ct);
            var available = balance?.Available() ?? 0m;
            if (qty > available)
            {
                return Result.Failure(Errors.Conflict(
                    $"Offline scan-deduct oversell: SKU {group.Key} needs " +
                    $"{qty} but only {available} is available at store " +
                    $"{evt.StoreId}. Nothing deducted; a manager resolves " +
                    "the oversell exception."));
            }
        }
        foreach (var line in lines)
        {
            var row = await _posting.PostOutAsync(line.SkuId, evt.StoreId,
                "HANDHELD_REGISTER", evt.IngestionId, evt.Reference,
                line.Qty, null, line.BatchId,
                $"scan-deduct:{evt.IngestionId}:{line.SkuId}", ct,
                evt.TenantId);
            if (row.IsFailure) return Result.Failure(row.Error!);
        }
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
