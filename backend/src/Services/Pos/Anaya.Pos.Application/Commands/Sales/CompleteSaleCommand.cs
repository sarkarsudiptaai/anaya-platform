using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.Sales;

/// <summary>
/// Completes a DRAFT sale: it must have at least one line, and the payments
/// that count (AUTHORISED or CAPTURED — a FAILED payment never did, a
/// REFUNDED one has been given back) must cover the grand total. Overpayment
/// is allowed — the excess is change given back. Emits
/// <c>PosSaleCompleted</c> with the lines, so Inventory can post the stock
/// out and consume the reservation without a follow-up read (the same shape
/// as ProcurementGoodsReceived). A completed sale's charged prices stand even
/// if master prices change later.
/// </summary>
public sealed record CompleteSaleCommand(Guid SaleId, PosActor? Actor = null)
    : ICommand<SaleResponse>;

public sealed class CompleteSaleCommandValidator : AbstractValidator<CompleteSaleCommand>
{
    public CompleteSaleCommandValidator()
    {
        RuleFor(x => x.SaleId).NotEmpty();
    }
}

public sealed class CompleteSaleCommandHandler
    : IRequestHandler<CompleteSaleCommand, Result<SaleResponse>>
{
    private readonly ISaleRepository _sales;
    private readonly ISaleLineRepository _lines;
    private readonly ISalePaymentRepository _payments;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly IDaySessionRepository? _sessions;
    private readonly IInvoiceSeriesRepository? _series;
    private readonly MoneyAuthorityOptions _options;
    private readonly IPosAuditLogRepository? _audit;

    public CompleteSaleCommandHandler(ISaleRepository sales, ISaleLineRepository lines,
        ISalePaymentRepository payments, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant, IDaySessionRepository? sessions = null,
        IInvoiceSeriesRepository? series = null,
        MoneyAuthorityOptions? options = null,
        IPosAuditLogRepository? audit = null)
    {
        _sales = sales;
        _lines = lines;
        _payments = payments;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
        _sessions = sessions;
        _series = series;
        _options = options ?? new MoneyAuthorityOptions();
        _audit = audit;
    }

    public async Task<Result<SaleResponse>> Handle(CompleteSaleCommand cmd, CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
        {
            return Result<SaleResponse>.Failure(actorResult.Error!);
        }

        var sale = await _sales.GetByIdAsync(cmd.SaleId, ct);
        if (sale is null)
        {
            return Result<SaleResponse>.Failure(Errors.NotFound("Sale"));
        }

        if (sale.Status != Domain.Sale.Draft)
        {
            return Result<SaleResponse>.Failure(Errors.Validation(
                $"Only a DRAFT sale can be completed (current status: {sale.Status})."));
        }

        var scope = actorResult.Value!.RequireStore(sale.StoreId);
        if (scope.IsFailure)
        {
            return Result<SaleResponse>.Failure(scope.Error!);
        }

        // Completion only in an OPEN session (S-E5.2): a draft left over a
        // close cannot complete into a closed day.
        if (_sessions is not null && sale.DaySessionId.HasValue)
        {
            var session = await _sessions.GetByIdAsync(sale.DaySessionId.Value, ct);
            if (session is null || session.Status != Domain.DaySession.Open)
            {
                return Result<SaleResponse>.Failure(Errors.Validation(
                    "This sale's day session is not OPEN — it cannot be completed. Start a new sale in the open day."));
            }
        }

        var lines = await ListLinesAsync(cmd.SaleId, ct);
        if (lines.Count == 0)
        {
            return Result<SaleResponse>.Failure(Errors.Validation(
                "A sale cannot be completed without at least one line."));
        }

        // Aggregate sum (S-E2.12): no 100-payment page-and-sum ceiling.
        var covered = await _payments.SumCountingTowardTotalAsync(cmd.SaleId, ct);
        if (covered < sale.GrandTotal)
        {
            return Result<SaleResponse>.Failure(Errors.Validation(
                $"Payments of {covered} do not cover the sale total of {sale.GrandTotal}."));
        }

        // Capture-before-complete (S-E2.8): an AUTHORISED electronic
        // tender is not money yet — a failed capture must never leave a
        // completed unpaid sale. Cash captures at completion.
        var payments = await ListPaymentsAsync(cmd.SaleId, ct);
        // Slice 10 Part B fail-closed: CREDIT/POINTS/COUPON tenders only
        // complete against the identified customer they were taken for.
        var customerTender = payments.FirstOrDefault(p =>
            Domain.SalePayment.RequiresCustomer(p.Method)
            && Domain.SalePayment.CountsTowardTotal(p.Status));
        if (customerTender is not null && sale.CustomerId is null)
        {
            return Result<SaleResponse>.Failure(Errors.Validation(
                $"{customerTender.Method} tender needs an identified " +
                "customer on the sale — it cannot complete as walk-in."));
        }

        var uncaptured = payments.Where(p => p.NeedsCaptureBeforeComplete).ToList();
        if (uncaptured.Count > 0)
        {
            return Result<SaleResponse>.Failure(Errors.Validation(
                $"{uncaptured[0].Method} payment {uncaptured[0].Reference} is " +
                "still AUTHORISED — capture it (or remove the tender) " +
                "before completing the sale." +
                (Domain.SalePayment.RequiresCustomer(uncaptured[0].Method)
                    ? " For CREDIT/POINTS/COUPON, capture only after the " +
                      "Customer debit/redeem succeeds."
                    : string.Empty)));
        }
        foreach (var cash in payments.Where(p =>
                     p.Method == Domain.SalePayment.Cash
                     && p.Status == Domain.SalePayment.Authorised))
        {
            cash.ChangeStatus(Domain.SalePayment.Captured);
        }
        var drawerKick = payments.Any(p => p.Method == Domain.SalePayment.Cash
            && Domain.SalePayment.CountsTowardTotal(p.Status));

        // Server invoice series (S-E2.7): allocated now, at completion,
        // per store + financial year. Explicit numbers (offline/legacy)
        // stand. Training sales burn no fiscal serial.
        if (_series is not null && !sale.IsTraining
            && sale.InvoiceNumber.StartsWith("DRAFT-", StringComparison.Ordinal))
        {
            var businessDate = DateOnly.FromDateTime(DateTime.UtcNow);
            if (_sessions is not null && sale.DaySessionId.HasValue)
            {
                var session = await _sessions.GetByIdAsync(
                    sale.DaySessionId.Value, ct);
                if (session is not null) businessDate = session.BusinessDate;
            }
            var fy = Domain.InvoiceSeries.FinancialYearFor(businessDate);
            var series = (await _series.ListAsync(
                x => x.StoreId == sale.StoreId && x.FinancialYear == fy
                    && x.SeriesCode == _options.SeriesCode,
                new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
            if (series is null)
            {
                series = Domain.InvoiceSeries.Create(sale.StoreId, fy,
                    _options.SeriesCode);
                _series.Add(series);
            }
            var serial = series.Allocate();
            sale.AssignInvoice(_options.SeriesCode, serial,
                series.Format(serial));
        }

        var completed = sale.Complete();
        if (completed.IsFailure)
        {
            return Result<SaleResponse>.Failure(completed.Error!);
        }

        if (sale.IsTraining)
        {
            // Training (S-E5.11): no stock leg, no fiscal serial, excluded
            // from expected cash / X / Z — audited only.
            _audit?.Add(Domain.PosAuditLog.Create(sale.StoreId, sale.TillId,
                actorResult.Value!.UserId, null,
                Domain.PosAuditLog.TrainingSaleCompleted, "Sale", sale.Id,
                null, $"total={sale.GrandTotal}").Value!);
        }
        else
        {
            await _outbox.AddAsync("Sale", sale.Id, nameof(PosSaleCompleted),
                new PosSaleCompleted(_tenant.TenantId, sale.Id, sale.InvoiceNumber,
                    sale.StoreId, sale.TillId, sale.DaySessionId!.Value, sale.GrandTotal,
                    // BaseQty: a case barcode deducts eaches (S-E2.14).
                    // Slice 10: LineAmount + CustomerId/TaxTotal feed loyalty earn.
                    lines.Select(l => new PosSaleLineItem(l.SkuId, l.BaseQty, l.BatchId,
                        l.LineTotal, l.HsnCode, l.TaxRate, l.TaxableValue,
                        l.CgstAmount, l.SgstAmount, l.IgstAmount, l.CessAmount)).ToList(),
                    DateTimeOffset.UtcNow, sale.CustomerId, sale.TaxTotal,
                    // Slice 12: tender legs + tax snapshot totals for the
                    // simple Finance day book / GST ledger (as charged).
                    payments.Where(x => Domain.SalePayment.CountsTowardTotal(x.Status))
                        .Select(x => new PosTenderItem(x.Method, x.Amount, x.Reference)).ToList(),
                    lines.Sum(l => l.TaxableValue), lines.Sum(l => l.CgstAmount),
                    lines.Sum(l => l.SgstAmount), lines.Sum(l => l.IgstAmount),
                    lines.Sum(l => l.CessAmount), sale.DiscountTotal), ct);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SaleResponse>.Success(
            SaleResponse.From(sale, drawerKick));
    }

    private async Task<List<Domain.SalePayment>> ListPaymentsAsync(Guid saleId,
        CancellationToken ct)
    {
        var all = new List<Domain.SalePayment>();
        var page = 1;
        while (true)
        {
            var batch = await _payments.ListAsync(p => p.SaleId == saleId,
                new PaginationParams(page, 100), ct);
            all.AddRange(batch.Items);
            if (batch.Items.Count < 100) break;
            page++;
        }
        return all;
    }

    private async Task<List<Domain.SaleLine>> ListLinesAsync(Guid saleId,
        CancellationToken ct)
    {
        var lines = new List<Domain.SaleLine>();
        var page = 1;
        while (true)
        {
            var batch = await _lines.ListAsync(l => l.SaleId == saleId,
                new PaginationParams(page, 100), ct);
            lines.AddRange(batch.Items);
            if (batch.Items.Count < 100)
            {
                break;
            }

            page++;
        }

        return lines;
    }
}
