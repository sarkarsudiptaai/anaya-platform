using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Consumers;

/// <summary>
/// Consumer of ProcurementGoodsReceived: feeds the supplier receipt
/// inputs. K18 records qtySupplied per store/week (the fill % stays
/// null — qty requisitioned is not in the GRN event). K22 records
/// qtyAccepted per SKU/month (the fill % stays null — PO qty is not in
/// the GRN event; the supplier dimension is also not in the event, so
/// the row is cut by SKU only — a named gap, see KpiCoverage). K23
/// records receiptCount per month (the lead time stays null — the PO
/// confirmation date is not in the GRN event). Idempotent via
/// inbox_events: the event id is the goods receipt id.
/// </summary>
public sealed class GoodsReceivedHandler
{
    private readonly IInboxStore _inbox;
    private readonly KpiValueUpdater _updater;
    private readonly IUnitOfWork _uow;

    public GoodsReceivedHandler(IInboxStore inbox, KpiValueUpdater updater, IUnitOfWork uow)
    {
        _inbox = inbox;
        _updater = updater;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(ProcurementGoodsReceived evt, CancellationToken ct = default)
    {
        var eventId = $"GoodsReceived:{evt.GoodsReceiptId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var week = PeriodKeys.Week(evt.OccurredAt);
        var month = PeriodKeys.Month(evt.OccurredAt);
        var store = KpiDimensions.ForStore(evt.StoreId);
        var totalAccepted = evt.Lines.Sum(l => l.QtyAccepted);

        var fill = await _updater.AddDeltaAsync(evt.TenantId, "K18", week, store,
            new Dictionary<string, decimal> { ["qtySupplied"] = totalAccepted },
            eventId, ct, KpiValue.Recorded);
        if (fill.IsFailure)
        {
            return Result.Failure(fill.Error!);
        }

        foreach (var line in evt.Lines)
        {
            var accepted = await _updater.AddDeltaAsync(evt.TenantId, "K22", month,
                new KpiDimensions(null, null, line.SkuId, null, null, null),
                new Dictionary<string, decimal> { ["qtyAccepted"] = line.QtyAccepted },
                eventId, ct, KpiValue.Recorded);
            if (accepted.IsFailure)
            {
                return Result.Failure(accepted.Error!);
            }
        }

        var lead = await _updater.AddDeltaAsync(evt.TenantId, "K23", month,
            KpiDimensions.Empty,
            new Dictionary<string, decimal> { ["receiptCount"] = 1m },
            eventId, ct, KpiValue.Recorded);
        if (lead.IsFailure)
        {
            return Result.Failure(lead.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
