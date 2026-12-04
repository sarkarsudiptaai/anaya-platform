using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Consumers;

/// <summary>
/// Consumer of ProcurementInvoiceMatched and ProcurementInvoiceMismatch:
/// feeds the price-variance and match-exception inputs. K24 records
/// priceVariance (the event's VarianceAmount) per month — for a matched
/// invoice only; a mismatch's variance goes to the separate
/// "mismatchVariance" component, because D8's PPV formula covers matched
/// lines and mixing the two would overstate it. K26 records
/// matchedCount / mismatchCount / processedCount per week; the value is
/// the exception rate (mismatch ÷ processed × 100). Neither event
/// carries a supplier id, so the rows are cut by period only — the
/// supplier dimension is a named gap (see KpiCoverage). Idempotent via
/// inbox_events: the event id is the invoice id, prefixed by event type
/// (a matched invoice and a mismatched invoice are different events on
/// the same invoice id).
/// </summary>
public sealed class InvoiceMatchHandler
{
    private readonly IInboxStore _inbox;
    private readonly KpiValueUpdater _updater;
    private readonly IUnitOfWork _uow;

    public InvoiceMatchHandler(IInboxStore inbox, KpiValueUpdater updater, IUnitOfWork uow)
    {
        _inbox = inbox;
        _updater = updater;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(ProcurementInvoiceMatched evt, CancellationToken ct = default)
    {
        var eventId = $"InvoiceMatched:{evt.InvoiceId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var month = PeriodKeys.Month(evt.OccurredAt);
        var week = PeriodKeys.Week(evt.OccurredAt);

        var variance = await _updater.AddDeltaAsync(evt.TenantId, "K24", month,
            KpiDimensions.Empty,
            new Dictionary<string, decimal> { ["priceVariance"] = evt.VarianceAmount },
            eventId, ct);
        if (variance.IsFailure)
        {
            return Result.Failure(variance.Error!);
        }

        var rate = await _updater.AddDeltaAsync(evt.TenantId, "K26", week,
            KpiDimensions.Empty,
            new Dictionary<string, decimal>
            {
                ["matchedCount"] = 1m,
                ["processedCount"] = 1m,
            }, eventId, ct);
        if (rate.IsFailure)
        {
            return Result.Failure(rate.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(ProcurementInvoiceMismatch evt, CancellationToken ct = default)
    {
        var eventId = $"InvoiceMismatch:{evt.InvoiceId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var month = PeriodKeys.Month(evt.OccurredAt);
        var week = PeriodKeys.Week(evt.OccurredAt);

        var variance = await _updater.AddDeltaAsync(evt.TenantId, "K24", month,
            KpiDimensions.Empty,
            new Dictionary<string, decimal> { ["mismatchVariance"] = evt.VarianceAmount },
            eventId, ct);
        if (variance.IsFailure)
        {
            return Result.Failure(variance.Error!);
        }

        var rate = await _updater.AddDeltaAsync(evt.TenantId, "K26", week,
            KpiDimensions.Empty,
            new Dictionary<string, decimal>
            {
                ["mismatchCount"] = 1m,
                ["processedCount"] = 1m,
            }, eventId, ct);
        if (rate.IsFailure)
        {
            return Result.Failure(rate.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
