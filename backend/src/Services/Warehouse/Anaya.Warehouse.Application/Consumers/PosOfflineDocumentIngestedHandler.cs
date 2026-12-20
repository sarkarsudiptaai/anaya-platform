using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Repositories;
using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Application.Consumers;

/// <summary>
/// Downstream consumer for offline scan-to-pick (Slice 7, S-E6.5,
/// landing the S-E4.5 deferral): a PICK_CONFIRM ingested from an
/// enrolled handheld records its scanned lines on the referenced pick
/// (Reference = pick id), location-verified against the pick's
/// warehouse, accumulating continuous scans, carton identity kept.
/// Wrong-location lines fail the document — never silently re-homed.
/// The pick is started, not completed: completion/short-pick sign-off
/// stays a human act. Idempotent via inbox. Other types acked.
/// </summary>
public sealed class PosOfflineDocumentIngestedHandler
{
    private readonly IInboxStore _inbox;
    private readonly IPickRepository _picks;
    private readonly IPickLineRepository _lines;
    private readonly IStorageLocationRepository _locations;
    private readonly IUnitOfWork _uow;

    public PosOfflineDocumentIngestedHandler(IInboxStore inbox,
        IPickRepository picks, IPickLineRepository lines,
        IStorageLocationRepository locations, IUnitOfWork uow)
    {
        _inbox = inbox; _picks = picks; _lines = lines;
        _locations = locations; _uow = uow;
    }

    public async Task<Result> HandleAsync(PosOfflineDocumentIngested evt,
        CancellationToken ct = default)
    {
        var type = (evt.DocumentType ?? string.Empty).Trim().ToUpperInvariant();
        if (type != "PICK_CONFIRM") return Result.Success();
        var eventId = $"PosOfflineDocumentIngested:{evt.IngestionId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
            return Result.Success();
        var lines = evt.Lines ?? Array.Empty<PosOfflineDocumentLineItem>();
        if (lines.Count == 0)
            return Result.Failure(Errors.Validation(
                "PICK_CONFIRM carries no scanned lines; refusing to guess."));
        if (!Guid.TryParse(evt.Reference, out var pickId))
            return Result.Failure(Errors.Validation(
                "PICK_CONFIRM reference must name the pick id scanned against."));
        var pick = await _picks.GetByIdAsync(pickId, ct);
        if (pick is null)
            return Result.Failure(Errors.Validation(
                $"Pick {pickId} does not exist."));
        if (pick.Status is Pick.Completed or Pick.Cancelled)
            return Result.Failure(Errors.Validation(
                $"Cannot confirm scans against a {pick.Status} pick."));

        foreach (var line in lines)
        {
            if (line.Qty <= 0)
                return Result.Failure(Errors.Validation(
                    $"Scanned quantity for SKU {line.SkuId} is not positive."));
            if (line.LocationId is not { } locationId)
                return Result.Failure(Errors.Validation(
                    "PICK_CONFIRM lines must carry the scanned location."));
            var location = await _locations.GetByIdAsync(locationId, ct);
            if (location is null || location.WarehouseId != pick.WarehouseId)
                return Result.Failure(Errors.Conflict(
                    "Wrong location scanned for this pick (not in its " +
                    "warehouse). Nothing recorded."));
            var existing = (await _lines.ListAsync(
                l => l.PickId == pickId && l.SkuId == line.SkuId
                    && l.LocationId == locationId,
                new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
            if (existing is not null)
            {
                var added = existing.AddPicked(line.Qty, line.CartonCode);
                if (added.IsFailure) return Result.Failure(added.Error!);
            }
            else
            {
                var created = PickLine.Create(pickId, line.SkuId,
                    locationId, line.Qty, null, line.CartonCode);
                if (created.IsFailure) return Result.Failure(created.Error!);
                created.Value!.TenantId = evt.TenantId;
                _lines.Add(created.Value);
            }
        }
        if (pick.Status == Pick.Draft)
        {
            var started = pick.Start();
            if (started.IsFailure) return Result.Failure(started.Error!);
        }
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
