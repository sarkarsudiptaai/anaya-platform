using Anaya.Returns.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Returns.Application.Consumers;

/// <summary>
/// Slice 14 carry-over (S-E4.5 RETURN offline consumer, deferred since
/// Slice 5/7): an offline RETURN document ingested by POS becomes a
/// RECEIVED return here — goods into quarantine via ReturnReceived
/// (Inventory L6), sale marked RETURNED by POS (S-E1.8), inspection and
/// money outcome stay human acts. Fail-closed, never guessed:
/// Reference must be the source POS sale id and scanned lines must be
/// present; otherwise the document fails loudly (retry/DLQ, S-E12.1)
/// instead of inventing a return. ReturnedValue snapshot = the capped
/// offline GrandTotal allocated across lines by quantity; tax split is
/// unknown offline (0 — refund tax reversal then cases in GST rather
/// than guessing). Idempotent via inbox + return idempotency key.
/// Other document types belong to other consumers — acked.
/// </summary>
public sealed class PosOfflineReturnHandler
{
    private readonly IInboxStore _inbox;
    private readonly IReturnRepository _returns;
    private readonly IReturnLineRepository _lines;
    private readonly IOutboxWriter _outbox;
    private readonly IUnitOfWork _uow;

    public PosOfflineReturnHandler(IInboxStore inbox,
        IReturnRepository returns, IReturnLineRepository lines,
        IOutboxWriter outbox, IUnitOfWork uow)
    {
        _inbox = inbox; _returns = returns; _lines = lines;
        _outbox = outbox; _uow = uow;
    }

    public async Task<Result> HandleAsync(PosOfflineDocumentIngested evt,
        CancellationToken ct = default)
    {
        var type = (evt.DocumentType ?? string.Empty).Trim().ToUpperInvariant();
        if (type != "RETURN") return Result.Success();
        var eventId = $"PosOfflineDocumentIngested:{evt.IngestionId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
            return Result.Success();

        if (!Guid.TryParse(evt.Reference, out var saleId) || saleId == Guid.Empty)
            return Result.Failure(Errors.Validation(
                "Offline RETURN reference must be the source POS sale id; " +
                "refusing to guess which sale the goods came from."));
        var lines = evt.Lines ?? Array.Empty<PosOfflineDocumentLineItem>();
        if (lines.Count == 0 || lines.Any(l => l.SkuId == Guid.Empty || l.Qty <= 0))
            return Result.Failure(Errors.Validation(
                "Offline RETURN carries no valid scanned lines; refusing to " +
                "create a return without goods."));
        if (evt.StoreId == Guid.Empty)
            return Result.Failure(Errors.Validation(
                "Offline RETURN has no receiving store."));
        if (evt.GrandTotal < 0)
            return Result.Failure(Errors.Validation(
                "Offline RETURN value cannot be negative."));

        var returnNumber =
            $"RET-OFF-{evt.IngestionId.ToString("N")[..12].ToUpperInvariant()}";
        var created = Domain.Return.Create(returnNumber,
            Domain.Return.SourcePosSale, saleId, evt.StoreId, null,
            "OFFLINE_RETURN", DateOnly.FromDateTime(evt.OccurredAt.UtcDateTime),
            $"offline-return:{evt.IngestionId}");
        if (created.IsFailure) return Result.Failure(created.Error!);
        var ret = created.Value!;
        ret.TenantId = evt.TenantId;
        _returns.Add(ret);

        var totalQty = lines.Sum(l => l.Qty);
        var allocated = 0m;
        var eventLines = new List<ReturnLineItem>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            // Last line takes the rounding remainder so the snapshot
            // total equals the capped offline value exactly.
            var value = i == lines.Count - 1
                ? evt.GrandTotal - allocated
                : Math.Round(evt.GrandTotal * line.Qty / totalQty, 2);
            allocated += value;
            var createdLine = Domain.ReturnLine.Create(ret.Id, line.SkuId,
                line.Qty, Domain.ReturnLine.Good, value);
            if (createdLine.IsFailure)
                return Result.Failure(createdLine.Error!);
            createdLine.Value!.TenantId = evt.TenantId;
            _lines.Add(createdLine.Value);
            eventLines.Add(new ReturnLineItem(line.SkuId, line.Qty, 0, 0,
                Domain.ReturnLine.Good));
        }

        await _outbox.AddAsync("Return", ret.Id, nameof(ReturnReceived),
            new ReturnReceived(evt.TenantId, ret.Id, ret.ReturnNumber,
                Domain.Return.SourcePosSale, saleId, evt.StoreId,
                eventLines, evt.OccurredAt), ct);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
