using Anaya.Finance.Application.Repositories;
using Anaya.Finance.Application.Services;
using Anaya.Finance.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Finance.Application.Consumers;

// Slice 12 (S-E10.1/3/4/10/11/13 + COGS/loyalty/gift-card/udhaar subledgers):
// Finance's first consumers. Inbox-idempotent; a posting that cannot be made
// honestly (closed period, unknown cost, missing tender snapshot) is cased
// in the failed-posting queue and acked — visible, retryable, never guessed
// and never a poison requeue loop. Tenant comes from the event (worker
// override); rows are stamped explicitly where the DbContext stamp would
// otherwise use the ambient tenant.

public sealed class FinanceConsumers
{
    private readonly IInboxStore _inbox;
    private readonly IFinanceDbContext _db;
    private readonly FinancePostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;

    public FinanceConsumers(IInboxStore inbox, IFinanceDbContext db,
        FinancePostingService posting, IUnitOfWork uow, IOutboxWriter outbox)
    {
        _inbox = inbox; _db = db; _posting = posting; _uow = uow; _outbox = outbox;
    }

    private static DateOnly DateOf(DateTimeOffset at) => DateOnly.FromDateTime(at.UtcDateTime);

    private async Task<bool> FirstTime(string key, Guid tenantId, CancellationToken ct) =>
        await _inbox.TryRecordAsync(key, tenantId, ct);

    public async Task<Result> HandleAsync(PosSaleCompleted evt, CancellationToken ct = default)
    {
        if (!await FirstTime($"PosSaleCompleted:{evt.SaleId}", evt.TenantId, ct))
            return Result.Success();
        var tenders = (evt.Tenders ?? Array.Empty<PosTenderItem>())
            .Select(t => (t.Method, t.Amount)).ToList();
        await _posting.PostOrCaseAsync("POS_SALE", evt.SaleId, DateOf(evt.OccurredAt),
            $"POS sale {evt.InvoiceNumber}",
            PostingTemplates.Sale(evt.GrandTotal, evt.TaxTotal ?? 0m, tenders),
            evt, ct, evt.TenantId);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(PosSaleVoided evt, CancellationToken ct = default)
    {
        if (!await FirstTime($"PosSaleVoided:{evt.SaleId}", evt.TenantId, ct))
            return Result.Success();
        var reversed = await _posting.ReverseSourceAsync("POS_SALE", evt.SaleId,
            DateOf(evt.OccurredAt), $"Void of POS sale {evt.InvoiceNumber}", ct, evt.TenantId);
        if (reversed.IsFailure)
            await _posting.CaseFailureAsync("POS_SALE_VOID", evt.SaleId,
                reversed.Error!.Message, evt, ct, evt.TenantId);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(OrderInvoiceIssued evt, CancellationToken ct = default)
    {
        if (!await FirstTime($"OrderInvoiceIssued:{evt.InvoiceId}", evt.TenantId, ct))
            return Result.Success();
        var tax = evt.CgstAmount + evt.SgstAmount + evt.IgstAmount;
        await _posting.PostOrCaseAsync("ORDER_INVOICE", evt.InvoiceId, DateOf(evt.OccurredAt),
            $"Order invoice {evt.InvoiceNumber}",
            PostingTemplates.OrderInvoice(evt.GrandTotal, tax,
                evt.DeliveryCharge + evt.CodFee, evt.PaymentMode),
            evt, ct, evt.TenantId);
        if (evt.PaymentMode == "CREDIT"
            && !await _db.Receivables.AnyAsync(r => r.OrderId == evt.OrderId, ct))
        {
            var receivable = Receivable.Create(null, evt.OrderId, evt.GrandTotal,
                DateOf(evt.OccurredAt).AddDays(30)).Value!;
            receivable.TenantId = evt.TenantId;
            _db.Receivables.Add(receivable);
            await _outbox.AddAsync("Receivable", receivable.Id, nameof(ReceivableCreated),
                new ReceivableCreated(evt.TenantId, receivable.Id, null, evt.OrderId,
                    evt.GrandTotal, receivable.DueDate, DateTimeOffset.UtcNow), ct);
        }
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(ProcurementGoodsReceived evt, CancellationToken ct = default)
    {
        if (!await FirstTime($"ProcurementGoodsReceived:{evt.GoodsReceiptId}", evt.TenantId, ct))
            return Result.Success();
        if (evt.Lines.Any(l => l.UnitCost is null))
        {
            await _posting.CaseFailureAsync("GRN", evt.GoodsReceiptId,
                $"GRN {evt.GrnNumber} has lines without unit cost; stock value not guessed.",
                evt, ct, evt.TenantId);
        }
        else
        {
            var value = evt.Lines.Sum(l => l.QtyAccepted * l.UnitCost!.Value);
            if (value > 0)
                await _posting.PostOrCaseAsync("GRN", evt.GoodsReceiptId, DateOf(evt.OccurredAt),
                    $"Goods received {evt.GrnNumber}",
                    PostingTemplates.GoodsReceived(value), evt, ct, evt.TenantId);
        }
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(ProcurementInvoiceApproved evt, CancellationToken ct = default)
    {
        if (!await FirstTime($"ProcurementInvoiceApproved:{evt.InvoiceId}", evt.TenantId, ct))
            return Result.Success();
        if (evt.SupplierId is null || evt.SupplierId == Guid.Empty)
        {
            await _posting.CaseFailureAsync("SUPPLIER_INVOICE", evt.InvoiceId,
                $"Supplier invoice {evt.InvoiceNumber} arrived without SupplierId " +
                "(older payload); payable not created.", evt, ct, evt.TenantId);
            await _uow.SaveChangesAsync(ct);
            return Result.Success();
        }
        // Payable exactly once per supplier invoice (duplicate guard).
        if (!await _db.Payables.AnyAsync(p => p.InvoiceId == evt.InvoiceId, ct))
        {
            var due = (evt.InvoiceDate ?? DateOf(evt.OccurredAt)).AddDays(30);
            var payable = Payable.Create(evt.SupplierId.Value, evt.InvoiceId,
                evt.Amount, due).Value!;
            payable.TenantId = evt.TenantId;
            _db.Payables.Add(payable);
            await _outbox.AddAsync("Payable", payable.Id, nameof(PayableCreated),
                new PayableCreated(evt.TenantId, payable.Id, evt.SupplierId.Value,
                    evt.InvoiceId, evt.Amount, due, DateTimeOffset.UtcNow), ct);
        }
        await _posting.PostOrCaseAsync("SUPPLIER_INVOICE", evt.InvoiceId,
            evt.InvoiceDate ?? DateOf(evt.OccurredAt),
            $"Supplier invoice {evt.InvoiceNumber}",
            PostingTemplates.SupplierInvoice(evt.Amount, evt.TaxAmount ?? 0m),
            evt, ct, evt.TenantId);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(ReturnRefunded evt, CancellationToken ct = default)
    {
        if (!await FirstTime($"ReturnRefunded:{evt.RefundId}", evt.TenantId, ct))
            return Result.Success();
        var taxReversal = (evt.CgstAmount ?? 0m) + (evt.SgstAmount ?? 0m)
            + (evt.IgstAmount ?? 0m) + (evt.CessAmount ?? 0m);
        await _posting.PostOrCaseAsync("RETURN_REFUND", evt.RefundId, DateOf(evt.OccurredAt),
            $"Refund for return {evt.ReturnId} ({evt.Method})",
            PostingTemplates.Refund(evt.Amount, taxReversal, evt.Method),
            evt, ct, evt.TenantId);
        await AddSettlementQueueAsync(evt.TenantId, DateOf(evt.OccurredAt), evt.Method,
            evt.Amount, "RETURN_REFUND", evt.RefundId, null, evt.Amount, ct);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(PosDaySessionClosed evt, CancellationToken ct = default)
    {
        if (!await FirstTime($"PosDaySessionClosed:{evt.DaySessionId}", evt.TenantId, ct))
            return Result.Success();
        // Settlement feed (S-E10.13): closing cash vs expected, shortage visible.
        await AddSettlementQueueAsync(evt.TenantId, DateOf(evt.OccurredAt), "CASH",
            evt.ClosingCash, "POS_DAY_CLOSE", evt.DaySessionId,
            $"till:{evt.TillId}", evt.ExpectedCash, ct);
        if (evt.Variance != 0m)
            await _posting.PostOrCaseAsync("POS_CASH_VARIANCE", evt.DaySessionId,
                DateOf(evt.OccurredAt), $"Cash variance at day close ({evt.Variance})",
                PostingTemplates.CashVarianceEntry(evt.Variance), evt, ct, evt.TenantId);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(OrderCodCollected evt, CancellationToken ct = default)
    {
        if (!await FirstTime($"OrderCodCollected:{evt.CodCollectionId}", evt.TenantId, ct))
            return Result.Success();
        // Queue only: the COD receivable was booked at invoice; courier
        // settlement clears it. Short collection stays visible as shortage.
        await AddSettlementQueueAsync(evt.TenantId, DateOf(evt.OccurredAt), "COD",
            evt.AmountCollected, "COD_COLLECTION", evt.CodCollectionId,
            $"delivery:{evt.DeliveryId}", evt.AmountDue, ct);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(CourierSettlementApproved evt, CancellationToken ct = default)
    {
        if (!await FirstTime($"CourierSettlementApproved:{evt.SettlementId}", evt.TenantId, ct))
            return Result.Success();
        await AddSettlementQueueAsync(evt.TenantId, DateOf(evt.OccurredAt), "COURIER",
            evt.RemittedAmount, "COURIER_SETTLEMENT", evt.SettlementId,
            evt.Courier, evt.ExpectedAmount, ct);
        await _posting.PostOrCaseAsync("COURIER_SETTLEMENT", evt.SettlementId,
            DateOf(evt.OccurredAt), $"Courier settlement {evt.Courier}",
            PostingTemplates.CourierSettlement(evt.ExpectedAmount, evt.RemittedAmount,
                evt.ShortageAmount, evt.CourierChargePayable),
            evt, ct, evt.TenantId);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(CustomerCreditDebited evt, CancellationToken ct = default)
    {
        var key = $"CustomerCreditDebited:{evt.CustomerId}:{evt.SaleId}:{evt.Amount}:{evt.BalanceDue}";
        if (!await FirstTime(key, evt.TenantId, ct)) return Result.Success();
        var receivable = Receivable.Create(null, evt.SaleId, evt.Amount,
            DateOf(evt.OccurredAt).AddDays(30)).Value!;
        receivable.SetKind(Receivable.KindUdhaar, evt.CustomerId);
        receivable.TenantId = evt.TenantId;
        _db.Receivables.Add(receivable);
        // The sale entry already debited udhaar when the tender snapshot was
        // present; this leg is the subledger record. Post only when the debit
        // is not tied to a POS sale (manual udhaar), to avoid double-counting.
        if (evt.SaleId is null)
            await _posting.PostOrCaseAsync("UDHAAR_DEBIT", receivable.Id,
                DateOf(evt.OccurredAt), "Udhaar given",
                PostingTemplates.UdhaarDebit(evt.Amount), evt, ct, evt.TenantId);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(CustomerCreditRepaid evt, CancellationToken ct = default)
    {
        var key = $"CustomerCreditRepaid:{evt.CustomerId}:{evt.Amount}:{evt.BalanceDue}:{evt.OccurredAt:O}";
        if (!await FirstTime(key, evt.TenantId, ct)) return Result.Success();
        // Apply FIFO to the oldest open udhaar receivables for this customer.
        var open = await _db.Receivables
            .Where(r => r.Kind == Receivable.KindUdhaar && r.CustomerId == evt.CustomerId
                        && r.Status != Receivable.Paid)
            .OrderBy(r => r.DueDate).ToListAsync(ct);
        var remaining = evt.Amount;
        foreach (var receivable in open)
        {
            if (remaining <= 0) break;
            var paidSoFar = await _db.Payments
                .Where(p => p.ReceivableId == receivable.Id)
                .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
            var due = receivable.Amount - paidSoFar;
            if (due <= 0) continue;
            var apply = Math.Min(due, remaining);
            var payment = Payment.Create(null, receivable.Id, apply, Payment.Cash,
                evt.OccurredAt, "UDHAAR_REPAY").Value!;
            payment.TenantId = evt.TenantId;
            _db.Payments.Add(payment);
            receivable.ApplyPayment(paidSoFar + apply);
            remaining -= apply;
        }
        if (remaining > 0)
            await _posting.CaseFailureAsync("UDHAAR_REPAY", evt.CustomerId,
                $"Udhaar repayment {evt.Amount} exceeds open udhaar receivable by {remaining}; " +
                "excess not booked as income.", evt, ct, evt.TenantId);
        await _posting.PostOrCaseAsync("UDHAAR_REPAY",
            Guid.NewGuid(), DateOf(evt.OccurredAt), "Udhaar repaid",
            PostingTemplates.UdhaarRepay(evt.Amount - remaining, "CASH"),
            evt, ct, evt.TenantId);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(LoyaltyLiabilityReported evt, CancellationToken ct = default)
    {
        var key = $"LoyaltyLiabilityReported:{evt.AsOf:O}:{evt.LiabilityRupees}";
        if (!await FirstTime(key, evt.TenantId, ct)) return Result.Success();
        var previous = await _db.LoyaltyLiabilitySnapshots
            .OrderByDescending(s => s.AsOf).FirstOrDefaultAsync(ct);
        var snapshot = LoyaltyLiabilitySnapshot.Create(evt.OutstandingPoints,
            evt.PointValueRupees, evt.LiabilityRupees, evt.AsOf);
        snapshot.TenantId = evt.TenantId;
        _db.LoyaltyLiabilitySnapshots.Add(snapshot);
        var delta = evt.LiabilityRupees - (previous?.LiabilityRupees ?? 0m);
        if (delta != 0m)
            await _posting.PostOrCaseAsync("LOYALTY_LIABILITY", snapshot.Id,
                DateOf(evt.AsOf), $"Loyalty liability {evt.OutstandingPoints} points",
                PostingTemplates.LoyaltyLiabilityDelta(delta), evt, ct, evt.TenantId);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(InventoryCogsPosted evt, CancellationToken ct = default)
    {
        if (!await FirstTime($"InventoryCogsPosted:{evt.CogsSnapshotId}", evt.TenantId, ct))
            return Result.Success();
        if (!evt.CostKnown)
        {
            await _posting.CaseFailureAsync("COGS", evt.CogsSnapshotId,
                $"COGS for SKU {evt.SkuId} ({evt.DocumentType} {evt.DocumentId}) has " +
                "unknown cost; not posted as silent zero.", evt, ct, evt.TenantId);
        }
        else if (evt.Amount > 0)
        {
            await _posting.PostOrCaseAsync("COGS", evt.CogsSnapshotId,
                DateOf(evt.OccurredAt), $"COGS {evt.DocumentType} {evt.DocumentId}",
                PostingTemplates.Cogs(evt.Amount), evt, ct, evt.TenantId);
        }
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    private async Task AddSettlementQueueAsync(Guid tenantId, DateOnly date, string method,
        decimal amount, string sourceType, Guid sourceId, string? reference,
        decimal? expected, CancellationToken ct)
    {
        if (await _db.Settlements.AnyAsync(
                s => s.SourceType == sourceType && s.SourceId == sourceId, ct))
            return;
        var settlement = Settlement.Create(date, method, Math.Max(amount, 0m)).Value!;
        settlement.SetSource(sourceType, sourceId, reference, expected);
        settlement.TenantId = tenantId;
        _db.Settlements.Add(settlement);
    }
}
