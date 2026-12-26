using System.Globalization;
using System.Text.Json;
using Anaya.Finance.Application.Services;
using Anaya.Finance.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Finance.Application.Books;

/// <summary>
/// Slice 12 books operations behind the FinanceBooks controller: registers
/// and day book read from the posted entries, minimal periods, expenses,
/// gift cards, AP/AR ageing + dunning log, maker-checker payment proposals,
/// simple bank/cash reconciliation, minimal budget check, account mappings
/// and the accounting import/export integration point. Writes go through
/// FinancePostingService so every money movement lands in the day book.
/// </summary>
public sealed class BooksService
{
    private readonly IFinanceDbContext _db;
    private readonly FinancePostingService _posting;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public BooksService(IFinanceDbContext db, FinancePostingService posting,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _db = db; _posting = posting; _outbox = outbox; _tenant = tenant;
    }

    private async Task<Dictionary<Guid, GlAccount>> AccountsById(CancellationToken ct) =>
        await _db.GlAccounts.ToDictionaryAsync(a => a.Id, ct);

    private async Task<List<(JournalEntry Entry, List<JournalLine> Lines)>> EntriesAsync(
        DateOnly from, DateOnly to, string[]? sourceTypes, CancellationToken ct)
    {
        var query = _db.JournalEntries.Where(e => e.EntryDate >= from && e.EntryDate <= to
            && e.Status != JournalEntry.Draft);
        if (sourceTypes is { Length: > 0 })
            query = query.Where(e => sourceTypes.Contains(e.SourceType));
        var entries = await query.OrderBy(e => e.EntryDate).ThenBy(e => e.EntryNumber)
            .ToListAsync(ct);
        var ids = entries.Select(e => e.Id).ToList();
        var lines = await _db.JournalLines.Where(l => ids.Contains(l.JournalEntryId))
            .ToListAsync(ct);
        return entries.Select(e => (e, lines.Where(l => l.JournalEntryId == e.Id).ToList()))
            .ToList();
    }

    private decimal AccountMovement(
        List<(JournalEntry Entry, List<JournalLine> Lines)> entries,
        Dictionary<Guid, GlAccount> accounts, string code, bool creditNormal)
    {
        var account = accounts.Values.FirstOrDefault(a => a.Code == code);
        if (account is null) return 0m;
        var debit = entries.SelectMany(x => x.Lines)
            .Where(l => l.GlAccountId == account.Id).Sum(l => l.Debit);
        var credit = entries.SelectMany(x => x.Lines)
            .Where(l => l.GlAccountId == account.Id).Sum(l => l.Credit);
        return creditNormal ? credit - debit : debit - credit;
    }

    public async Task<BooksSummaryResponse> SummaryAsync(DateOnly from, DateOnly to,
        CancellationToken ct)
    {
        var entries = await EntriesAsync(from, to, null, ct);
        var accounts = await AccountsById(ct);
        var allEntries = await EntriesAsync(DateOnly.MinValue, to, null, ct);
        var payables = await _db.Payables.Where(p => p.Status != Payable.Paid).ToListAsync(ct);
        var receivables = await _db.Receivables.Where(r => r.Status != Receivable.Paid).ToListAsync(ct);
        var payments = await _db.Payments.ToListAsync(ct);
        decimal Outstanding<T>(List<T> docs, Func<T, Guid> id, Func<T, decimal> amount,
            Func<Payment, Guid?> side) => docs.Sum(d => amount(d)
            - payments.Where(p => side(p) == id(d)).Sum(p => p.Amount));
        var loyalty = await _db.LoyaltyLiabilitySnapshots
            .OrderByDescending(s => s.AsOf).FirstOrDefaultAsync(ct);
        return new BooksSummaryResponse(from, to,
            AccountMovement(entries, accounts, TraditionalAccounts.Sales, true)
                - AccountMovement(entries, accounts, TraditionalAccounts.SalesReturns, false),
            AccountMovement(entries, accounts, TraditionalAccounts.Purchase, false),
            AccountMovement(entries, accounts, TraditionalAccounts.Expense, false),
            AccountMovement(entries, accounts, TraditionalAccounts.Cogs, false),
            AccountMovement(allEntries, accounts, TraditionalAccounts.Cash, false),
            AccountMovement(allEntries, accounts, TraditionalAccounts.Bank, false)
                + AccountMovement(allEntries, accounts, TraditionalAccounts.BankClearing, false),
            AccountMovement(entries, accounts, TraditionalAccounts.GstOutput, true),
            AccountMovement(entries, accounts, TraditionalAccounts.GstInput, false),
            Outstanding(payables, p => p.Id, p => p.Amount, p => p.PayableId),
            Outstanding(receivables, r => r.Id, r => r.Amount, p => p.ReceivableId),
            await _db.GiftCards.Where(c => c.Status == GiftCard.Active)
                .SumAsync(c => (decimal?)c.Balance, ct) ?? 0m,
            loyalty?.LiabilityRupees ?? 0m,
            await _db.PostingFailures.CountAsync(f => f.Status == PostingFailure.Open, ct),
            await _db.BankStatementLines.CountAsync(
                s => s.Status == BankStatementLine.Unmatched, ct),
            await _db.Settlements.CountAsync(s => !s.Reconciled
                && s.Status != Settlement.Failed, ct));
    }

    public async Task<IReadOnlyList<DayBookEntryResponse>> DayBookAsync(DateOnly from,
        DateOnly to, string[]? sourceTypes, CancellationToken ct)
    {
        var entries = await EntriesAsync(from, to, sourceTypes, ct);
        var accounts = await AccountsById(ct);
        return entries.Select(x => new DayBookEntryResponse(x.Entry.Id,
            x.Entry.EntryNumber, x.Entry.EntryDate, x.Entry.SourceType, x.Entry.SourceId,
            x.Entry.Status, x.Entry.Narration,
            x.Lines.Select(l => new DayBookLineResponse(
                accounts.TryGetValue(l.GlAccountId, out var a) ? a.Code : "?",
                a?.Name ?? "?", l.Debit, l.Credit)).ToList())).ToList();
    }

    /// <summary>Traditional registers over the day book.</summary>
    public Task<IReadOnlyList<DayBookEntryResponse>> RegisterAsync(string kind,
        DateOnly from, DateOnly to, CancellationToken ct)
    {
        var sources = kind.ToLowerInvariant() switch
        {
            "sales" => new[] { "POS_SALE", "ORDER_INVOICE", "RETURN_REFUND" },
            "purchase" => new[] { "GRN", "SUPPLIER_INVOICE" },
            "receipts" => new[] { "UDHAAR_REPAY", "COURIER_SETTLEMENT", "GIFT_CARD_ISSUE" },
            "payments" => new[] { "SUPPLIER_PAYMENT", "EXPENSE" },
            "expenses" => new[] { "EXPENSE" },
            "cogs" => new[] { "COGS" },
            _ => null,
        };
        return DayBookAsync(from, to, sources, ct);
    }

    // ---- Periods (minimal) ----
    public async Task<IReadOnlyList<PeriodResponse>> ListPeriodsAsync(CancellationToken ct) =>
        (await _db.FinancePeriods.OrderBy(p => p.Period).ToListAsync(ct))
            .Select(p => new PeriodResponse(p.Id, p.Period, p.Status, p.ClosedBy, p.ClosedAt))
            .ToList();

    public async Task<Result<PeriodResponse>> SetPeriodStatusAsync(string period,
        string action, Guid actor, CancellationToken ct)
    {
        if (!FinancePeriod.IsValidPeriod(period))
            return Result<PeriodResponse>.Failure(Errors.Validation("Period must be yyyy-MM."));
        var row = await _db.FinancePeriods.FirstOrDefaultAsync(p => p.Period == period, ct);
        if (row is null)
        {
            row = FinancePeriod.Create(period).Value!;
            _db.FinancePeriods.Add(row);
        }
        var result = action.ToLowerInvariant() switch
        {
            "close" => row.Close(actor),
            "reopen" => row.Reopen(),
            "lock" => row.Lock(actor),
            _ => Result.Failure(Errors.Validation("Action must be close, reopen or lock.")),
        };
        if (result.IsFailure) return Result<PeriodResponse>.Failure(result.Error!);
        await _db.SaveChangesAsync(ct);
        return Result<PeriodResponse>.Success(
            new PeriodResponse(row.Id, row.Period, row.Status, row.ClosedBy, row.ClosedAt));
    }

    /// <summary>Year-end = carry-forward summary (no machinery): balances that
    /// carry into the next year, plus the year's trading summary.</summary>
    public async Task<YearEndSummaryResponse> YearEndAsync(int year, CancellationToken ct)
    {
        var from = new DateOnly(year, 1, 1);
        var to = new DateOnly(year, 12, 31);
        var summary = await SummaryAsync(from, to, ct);
        var entries = await EntriesAsync(DateOnly.MinValue, to, null, ct);
        var accounts = await AccountsById(ct);
        var carry = accounts.Values
            .Where(a => a.AccountType is GlAccount.Asset or GlAccount.Liability or GlAccount.Equity)
            .Select(a =>
            {
                var debit = entries.SelectMany(x => x.Lines)
                    .Where(l => l.GlAccountId == a.Id).Sum(l => l.Debit);
                var credit = entries.SelectMany(x => x.Lines)
                    .Where(l => l.GlAccountId == a.Id).Sum(l => l.Credit);
                return new AccountBalanceResponse(a.Code, a.Name, a.AccountType,
                    debit, credit, debit - credit);
            })
            .Where(b => b.Balance != 0m).OrderBy(b => b.AccountCode).ToList();
        return new YearEndSummaryResponse(year, summary.Sales, summary.Purchases,
            summary.Expenses, summary.Cogs,
            summary.Sales - summary.Cogs - summary.Expenses, carry);
    }

    // ---- Expenses ----
    public async Task<Result<ExpenseResponse>> CreateExpenseAsync(ExpenseRequest request,
        CancellationToken ct)
    {
        var created = Expense.Create(request.Category, request.Amount, request.Method,
            request.ExpenseDate, request.StoreId, request.Note, request.Reference);
        if (created.IsFailure) return Result<ExpenseResponse>.Failure(created.Error!);
        var expense = created.Value!;
        _db.Expenses.Add(expense);
        await _posting.PostOrCaseAsync("EXPENSE", expense.Id, expense.ExpenseDate,
            $"Expense {expense.Category}",
            PostingTemplates.ExpenseEntry(expense.Amount, expense.Method),
            request, ct, _tenant.TenantId);
        await _outbox.AddAsync("Expense", expense.Id, nameof(FinanceExpenseRecorded),
            new FinanceExpenseRecorded(_tenant.TenantId, expense.Id, expense.Category,
                expense.Amount, expense.Method, expense.ExpenseDate, DateTimeOffset.UtcNow), ct);
        await _db.SaveChangesAsync(ct);
        return Result<ExpenseResponse>.Success(ToResponse(expense));
    }

    public async Task<IReadOnlyList<ExpenseResponse>> ListExpensesAsync(DateOnly from,
        DateOnly to, CancellationToken ct) =>
        (await _db.Expenses.Where(e => e.ExpenseDate >= from && e.ExpenseDate <= to)
            .OrderBy(e => e.ExpenseDate).ToListAsync(ct)).Select(ToResponse).ToList();

    private static ExpenseResponse ToResponse(Expense e) => new(e.Id, e.Category, e.Amount,
        e.Method, e.ExpenseDate, e.StoreId, e.Note, e.Reference);

    // ---- Gift cards ----
    public async Task<Result<GiftCardResponse>> IssueGiftCardAsync(
        GiftCardIssueRequest request, CancellationToken ct)
    {
        if (await _db.GiftCards.AnyAsync(c => c.Code == request.Code.Trim().ToUpperInvariant(), ct))
            return Result<GiftCardResponse>.Failure(Errors.Conflict(
                $"Gift card {request.Code} already exists."));
        var created = GiftCard.Issue(request.Code, request.Amount, request.ExpiresOn,
            request.CustomerId);
        if (created.IsFailure) return Result<GiftCardResponse>.Failure(created.Error!);
        var card = created.Value!;
        _db.GiftCards.Add(card);
        _db.GiftCardTransactions.Add(GiftCardTransaction.Create(card.Id, "ISSUE",
            card.IssuedAmount, card.Balance, null, null));
        await _posting.PostOrCaseAsync("GIFT_CARD_ISSUE", card.Id,
            DateOnly.FromDateTime(DateTime.UtcNow), $"Gift card {card.Code} issued",
            PostingTemplates.GiftCardIssue(card.IssuedAmount, request.Method),
            request, ct, _tenant.TenantId);
        await _outbox.AddAsync("GiftCard", card.Id, nameof(GiftCardIssued),
            new GiftCardIssued(_tenant.TenantId, card.Id, card.Code, card.IssuedAmount,
                DateTimeOffset.UtcNow), ct);
        await _db.SaveChangesAsync(ct);
        return Result<GiftCardResponse>.Success(ToResponse(card));
    }

    public async Task<Result<GiftCardResponse>> RedeemGiftCardAsync(string code,
        GiftCardRedeemRequest request, CancellationToken ct)
    {
        var card = await _db.GiftCards.FirstOrDefaultAsync(
            c => c.Code == code.Trim().ToUpperInvariant(), ct);
        if (card is null)
            return Result<GiftCardResponse>.Failure(Errors.NotFound($"Gift card {code} was not found."));
        var redeemed = card.Redeem(request.Amount, DateOnly.FromDateTime(DateTime.UtcNow));
        if (redeemed.IsFailure) return Result<GiftCardResponse>.Failure(redeemed.Error!);
        var tx = GiftCardTransaction.Create(card.Id, "REDEEM", request.Amount,
            card.Balance, request.SaleId, request.Reference);
        _db.GiftCardTransactions.Add(tx);
        // Liability release against sales (till tender leg posts the same
        // release when the sale carries a GIFT_CARD tender; this endpoint is
        // the standalone redemption path — do not use both for one sale).
        await _posting.PostOrCaseAsync("GIFT_CARD_REDEEM", tx.Id,
            DateOnly.FromDateTime(DateTime.UtcNow), $"Gift card {card.Code} redeemed",
            PostingTemplates.Clean(new[]
            {
                new PostingLine(TraditionalAccounts.GiftCardLiability, request.Amount, 0m),
                new PostingLine(TraditionalAccounts.Sales, 0m, request.Amount),
            }), request, ct, _tenant.TenantId);
        await _outbox.AddAsync("GiftCard", card.Id, nameof(GiftCardRedeemed),
            new GiftCardRedeemed(_tenant.TenantId, card.Id, card.Code, request.Amount,
                card.Balance, DateTimeOffset.UtcNow), ct);
        await _db.SaveChangesAsync(ct);
        return Result<GiftCardResponse>.Success(ToResponse(card));
    }

    /// <summary>Slice A: POS gift-card tender validation — read-only
    /// balance/status/expiry check for an amount, no redemption. The
    /// redeem endpoint remains the atomic debit at capture.</summary>
    public async Task<Result<object>> ValidateGiftCardAsync(string code,
        decimal amount, CancellationToken ct)
    {
        var card = await _db.GiftCards.FirstOrDefaultAsync(
            c => c.Code == code.Trim().ToUpperInvariant(), ct);
        if (card is null)
            return Result<object>.Failure(
                Errors.NotFound($"Gift card {code} was not found."));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var expired = card.ExpiresOn.HasValue && today > card.ExpiresOn.Value;
        var valid = card.Status == GiftCard.Active && !expired
            && amount > 0 && amount <= card.Balance;
        var reason = valid ? null
            : card.Status != GiftCard.Active ? $"Gift card is {card.Status}."
            : expired ? "Gift card has expired."
            : amount <= 0 ? "Amount must be positive."
            : $"Amount {amount} exceeds gift card balance {card.Balance}.";
        return Result<object>.Success(new
        {
            card.Code, card.Balance, card.Status, card.ExpiresOn,
            valid, reason,
        });
    }

    public async Task<IReadOnlyList<GiftCardResponse>> ListGiftCardsAsync(CancellationToken ct) =>
        (await _db.GiftCards.OrderByDescending(c => c.CreatedAt).Take(200).ToListAsync(ct))
            .Select(ToResponse).ToList();

    private static GiftCardResponse ToResponse(GiftCard c) => new(c.Id, c.Code,
        c.IssuedAmount, c.Balance, c.Status, c.ExpiresOn, c.CustomerId);

    // ---- Ageing / dunning / statements ----
    public async Task<AgeingResponse> AgeingAsync(string kind, DateOnly asOf,
        CancellationToken ct)
    {
        var payments = await _db.Payments.ToListAsync(ct);
        var rows = new List<AgeingRowResponse>();
        if (kind.Equals("AP", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var p in await _db.Payables.Where(p => p.Status != Payable.Paid)
                         .ToListAsync(ct))
            {
                var paid = payments.Where(x => x.PayableId == p.Id).Sum(x => x.Amount);
                rows.Add(new AgeingRowResponse(p.Id, "AP", p.SupplierId, p.Amount, paid,
                    p.Amount - paid, p.DueDate, Ageing.Bucket(p.DueDate, asOf), p.Status));
            }
        }
        else
        {
            foreach (var r in await _db.Receivables.Where(r => r.Status != Receivable.Paid)
                         .ToListAsync(ct))
            {
                var paid = payments.Where(x => x.ReceivableId == r.Id).Sum(x => x.Amount);
                rows.Add(new AgeingRowResponse(r.Id, r.Kind, r.CustomerId ?? r.B2bCustomerId,
                    r.Amount, paid, r.Amount - paid, r.DueDate,
                    Ageing.Bucket(r.DueDate, asOf), r.Status));
            }
        }
        var buckets = rows.GroupBy(r => r.Bucket)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Outstanding));
        return new AgeingResponse(kind.ToUpperInvariant(), asOf, buckets,
            rows.OrderBy(r => r.DueDate).ToList());
    }

    public async Task<Result<DunningResponse>> CreateDunningAsync(DunningRequest request,
        CancellationToken ct)
    {
        var receivable = await _db.Receivables.FirstOrDefaultAsync(
            r => r.Id == request.ReceivableId, ct);
        if (receivable is null)
            return Result<DunningResponse>.Failure(Errors.NotFound("Receivable was not found."));
        var paid = await _db.Payments.Where(p => p.ReceivableId == receivable.Id)
            .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
        var created = DunningRecord.Create(request.ReceivableId, request.Channel,
            request.Note, receivable.Amount - paid);
        if (created.IsFailure) return Result<DunningResponse>.Failure(created.Error!);
        _db.DunningRecords.Add(created.Value!);
        await _db.SaveChangesAsync(ct);
        var d = created.Value!;
        return Result<DunningResponse>.Success(new DunningResponse(d.Id, d.ReceivableId,
            d.Channel, d.Note, d.AmountDue, d.CreatedAt));
    }

    public async Task<IReadOnlyList<DunningResponse>> ListDunningAsync(CancellationToken ct) =>
        (await _db.DunningRecords.OrderByDescending(d => d.CreatedAt).Take(100).ToListAsync(ct))
            .Select(d => new DunningResponse(d.Id, d.ReceivableId, d.Channel, d.Note,
                d.AmountDue, d.CreatedAt)).ToList();

    // ---- Payment proposals (maker-checker) ----
    public async Task<Result<PaymentProposalResponse>> CreateProposalAsync(
        PaymentProposalRequest request, Guid maker, CancellationToken ct)
    {
        var payable = await _db.Payables.FirstOrDefaultAsync(p => p.Id == request.PayableId, ct);
        if (payable is null)
            return Result<PaymentProposalResponse>.Failure(Errors.NotFound("Payable was not found."));
        var paid = await _db.Payments.Where(p => p.PayableId == payable.Id)
            .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
        if (request.GrossAmount > payable.Amount - paid)
            return Result<PaymentProposalResponse>.Failure(Errors.Validation(
                $"Proposal {request.GrossAmount} exceeds outstanding {payable.Amount - paid}."));
        var created = PaymentProposal.Create(request.PayableId, request.GrossAmount,
            request.TdsAmount, request.Method, maker);
        if (created.IsFailure) return Result<PaymentProposalResponse>.Failure(created.Error!);
        _db.PaymentProposals.Add(created.Value!);
        await _db.SaveChangesAsync(ct);
        return Result<PaymentProposalResponse>.Success(ToResponse(created.Value!));
    }

    public async Task<Result<PaymentProposalResponse>> DecideProposalAsync(Guid id,
        PaymentProposalDecideRequest request, Guid checker, CancellationToken ct)
    {
        var proposal = await _db.PaymentProposals.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (proposal is null)
            return Result<PaymentProposalResponse>.Failure(Errors.NotFound("Proposal was not found."));
        var decided = proposal.Decide(request.Approve, checker, request.Note);
        if (decided.IsFailure) return Result<PaymentProposalResponse>.Failure(decided.Error!);
        await _db.SaveChangesAsync(ct);
        return Result<PaymentProposalResponse>.Success(ToResponse(proposal));
    }

    public async Task<Result<PaymentProposalResponse>> ExecuteProposalAsync(Guid id,
        CancellationToken ct)
    {
        var proposal = await _db.PaymentProposals.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (proposal is null)
            return Result<PaymentProposalResponse>.Failure(Errors.NotFound("Proposal was not found."));
        if (proposal.Status != PaymentProposal.Approved)
            return Result<PaymentProposalResponse>.Failure(Errors.Validation(
                "Only an APPROVED proposal can be executed (maker-checker)."));
        var payable = await _db.Payables.FirstOrDefaultAsync(p => p.Id == proposal.PayableId, ct);
        var payment = Payment.Create(proposal.PayableId, null, proposal.GrossAmount,
            proposal.Method, DateTimeOffset.UtcNow, $"proposal:{proposal.Id}").Value!;
        payment.SetTds(proposal.TdsAmount);
        _db.Payments.Add(payment);
        var executed = proposal.Execute(payment.Id);
        if (executed.IsFailure) return Result<PaymentProposalResponse>.Failure(executed.Error!);
        if (payable is not null)
        {
            var paid = await _db.Payments.Where(p => p.PayableId == payable.Id)
                .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
            payable.ApplyPayment(Math.Min(payable.Amount, paid + proposal.GrossAmount));
        }
        await _posting.PostOrCaseAsync("SUPPLIER_PAYMENT", payment.Id,
            DateOnly.FromDateTime(DateTime.UtcNow), "Supplier payment",
            PostingTemplates.SupplierPayment(proposal.GrossAmount, proposal.TdsAmount,
                proposal.Method), proposal, ct, _tenant.TenantId);
        await _outbox.AddAsync("PaymentProposal", proposal.Id,
            nameof(FinancePaymentRunExecuted),
            new FinancePaymentRunExecuted(_tenant.TenantId, proposal.Id, proposal.PayableId,
                proposal.GrossAmount, proposal.TdsAmount, proposal.NetAmount,
                DateTimeOffset.UtcNow), ct);
        await _db.SaveChangesAsync(ct);
        return Result<PaymentProposalResponse>.Success(ToResponse(proposal));
    }

    public async Task<IReadOnlyList<PaymentProposalResponse>> ListProposalsAsync(
        string? status, CancellationToken ct) =>
        (await _db.PaymentProposals
            .Where(p => status == null || p.Status == status)
            .OrderByDescending(p => p.CreatedAt).Take(200).ToListAsync(ct))
            .Select(ToResponse).ToList();

    private static PaymentProposalResponse ToResponse(PaymentProposal p) => new(p.Id,
        p.PayableId, p.GrossAmount, p.TdsAmount, p.NetAmount, p.Method, p.Status,
        p.ProposedBy, p.DecidedBy, p.PaymentId);

    // ---- Bank/cash reconciliation (simple) ----
    public async Task<StatementImportResult> ImportStatementAsync(
        StatementImportRequest request, CancellationToken ct)
    {
        var imported = 0; var duplicates = 0;
        foreach (var row in request.Rows)
        {
            var key = row.ImportKey ?? $"{row.StatementDate:yyyy-MM-dd}:{row.Amount}:{row.Reference}";
            if (await _db.BankStatementLines.AnyAsync(s => s.ImportKey == key, ct))
            {
                duplicates++;
                continue;
            }
            var created = BankStatementLine.Create(request.BankAccountId, row.StatementDate,
                row.Amount, row.Reference, row.Narration, key);
            if (created.IsFailure) { duplicates++; continue; }
            _db.BankStatementLines.Add(created.Value!);
            imported++;
        }
        await _db.SaveChangesAsync(ct);
        return new StatementImportResult(request.Rows.Count, imported, duplicates);
    }

    /// <summary>Auto-match: exact reference first, else unique amount within
    /// ±3 days of a settlement/payment. Ambiguous stays unmatched (queued).</summary>
    public async Task<AutoMatchResult> AutoMatchStatementAsync(CancellationToken ct)
    {
        var lines = await _db.BankStatementLines
            .Where(s => s.Status == BankStatementLine.Unmatched).ToListAsync(ct);
        var settlements = await _db.Settlements.Where(s => !s.Reconciled).ToListAsync(ct);
        var payments = await _db.Payments.ToListAsync(ct);
        var matched = 0;
        foreach (var line in lines)
        {
            Settlement? settlement = null;
            if (!string.IsNullOrWhiteSpace(line.Reference))
                settlement = settlements.FirstOrDefault(s => !s.Reconciled
                    && s.Reference == line.Reference
                    && Math.Abs(s.Amount - Math.Abs(line.Amount)) < 0.01m);
            settlement ??= settlements.Where(s => !s.Reconciled
                    && Math.Abs(s.Amount - Math.Abs(line.Amount)) < 0.01m
                    && Math.Abs(s.SettlementDate.DayNumber - line.StatementDate.DayNumber) <= 3)
                .Take(2).ToList() is { Count: 1 } single ? single[0] : null;
            if (settlement is not null)
            {
                line.Match(settlement.Id, null, "auto: settlement amount/date");
                if (settlement.Status == Settlement.Draft) settlement.Complete();
                settlement.MarkReconciled();
                matched++;
                continue;
            }
            var payment = payments.Where(p =>
                    Math.Abs(p.NetPaid - Math.Abs(line.Amount)) < 0.01m
                    && Math.Abs(DateOnly.FromDateTime(p.PaidAt.UtcDateTime).DayNumber
                        - line.StatementDate.DayNumber) <= 3)
                .Take(2).ToList() is { Count: 1 } singlePayment ? singlePayment[0] : null;
            if (payment is not null)
            {
                line.Match(null, payment.Id, "auto: payment amount/date");
                matched++;
            }
        }
        await _db.SaveChangesAsync(ct);
        return new AutoMatchResult(matched, lines.Count - matched);
    }

    public async Task<IReadOnlyList<StatementLineResponse>> ListStatementLinesAsync(
        string? status, CancellationToken ct) =>
        (await _db.BankStatementLines
            .Where(s => status == null || s.Status == status)
            .OrderByDescending(s => s.StatementDate).Take(300).ToListAsync(ct))
            .Select(s => new StatementLineResponse(s.Id, s.StatementDate, s.Amount,
                s.Reference, s.Narration, s.Status, s.MatchedSettlementId,
                s.MatchedPaymentId, s.MatchNote)).ToList();

    public async Task<Result<StatementLineResponse>> MatchStatementLineAsync(Guid id,
        StatementMatchRequest request, CancellationToken ct)
    {
        var line = await _db.BankStatementLines.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (line is null)
            return Result<StatementLineResponse>.Failure(Errors.NotFound("Statement line was not found."));
        var result = line.Match(request.SettlementId, request.PaymentId, request.Note);
        if (result.IsFailure) return Result<StatementLineResponse>.Failure(result.Error!);
        if (request.SettlementId.HasValue)
        {
            var settlement = await _db.Settlements.FirstOrDefaultAsync(
                s => s.Id == request.SettlementId.Value, ct);
            if (settlement is { Status: Settlement.Draft }) settlement.Complete();
            settlement?.MarkReconciled();
        }
        await _db.SaveChangesAsync(ct);
        return Result<StatementLineResponse>.Success(new StatementLineResponse(line.Id,
            line.StatementDate, line.Amount, line.Reference, line.Narration, line.Status,
            line.MatchedSettlementId, line.MatchedPaymentId, line.MatchNote));
    }

    // ---- Failed postings ----
    public async Task<IReadOnlyList<PostingFailureResponse>> ListFailuresAsync(
        string? status, CancellationToken ct) =>
        (await _db.PostingFailures.Where(f => status == null || f.Status == status)
            .OrderByDescending(f => f.CreatedAt).Take(200).ToListAsync(ct))
            .Select(f => new PostingFailureResponse(f.Id, f.SourceType, f.SourceId,
                f.Reason, f.Status, f.RetryCount, f.CreatedAt)).ToList();

    public async Task<Result> ResolveFailureAsync(Guid id, ResolveFailureRequest request,
        Guid actor, CancellationToken ct)
    {
        var failure = await _db.PostingFailures.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (failure is null) return Result.Failure(Errors.NotFound("Posting failure was not found."));
        var result = failure.Resolve(actor, request.Note, request.Ignore);
        if (result.IsFailure) return result;
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    // ---- Minimal budget check ----
    public async Task<BudgetCheckResponse> BudgetCheckAsync(BudgetCheckRequest request,
        CancellationToken ct)
    {
        var budget = await _db.Budgets.FirstOrDefaultAsync(b =>
            b.FiscalYear == request.FiscalYear && b.Module == request.Module
            && b.Status == Budget.Approved, ct);
        if (budget is null)
            return new BudgetCheckResponse(true, "NONE", 0m, 0m, request.Amount,
                "No approved budget for this fiscal year/module; check passes with no cap.");
        var spent = await _db.Expenses
            .Where(e => e.Category == request.Module)
            .SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;
        var over = spent + request.Amount > budget.Amount;
        var allowed = !over || budget.CheckMode == Budget.Warn;
        return new BudgetCheckResponse(allowed, budget.CheckMode, budget.Amount, spent,
            request.Amount,
            over
                ? $"Budget {budget.Amount} for {request.Module} would be exceeded " +
                  $"(spent {spent} + {request.Amount}); mode {budget.CheckMode}."
                : "Within budget.");
    }

    public async Task<Result> SetBudgetCheckModeAsync(Guid budgetId, string mode,
        CancellationToken ct)
    {
        var budget = await _db.Budgets.FirstOrDefaultAsync(b => b.Id == budgetId, ct);
        if (budget is null) return Result.Failure(Errors.NotFound("Budget was not found."));
        var result = budget.SetCheckMode(mode);
        if (result.IsFailure) return result;
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    // ---- Account mappings ----
    public async Task<IReadOnlyList<AccountMappingResponse>> ListMappingsAsync(
        CancellationToken ct) =>
        (await _db.AccountMappings.OrderBy(m => m.AnayaCode).ToListAsync(ct))
            .Select(m => new AccountMappingResponse(m.Id, m.AnayaCode, m.ExternalCode,
                m.ExternalName)).ToList();

    public async Task<Result<AccountMappingResponse>> UpsertMappingAsync(
        AccountMappingRequest request, CancellationToken ct)
    {
        var code = request.AnayaCode.Trim().ToUpperInvariant();
        var existing = await _db.AccountMappings.FirstOrDefaultAsync(
            m => m.AnayaCode == code, ct);
        if (existing is not null)
        {
            existing.Update(request.ExternalCode, request.ExternalName);
            await _db.SaveChangesAsync(ct);
            return Result<AccountMappingResponse>.Success(new AccountMappingResponse(
                existing.Id, existing.AnayaCode, existing.ExternalCode, existing.ExternalName));
        }
        var created = AccountMapping.Create(request.AnayaCode, request.ExternalCode,
            request.ExternalName);
        if (created.IsFailure) return Result<AccountMappingResponse>.Failure(created.Error!);
        _db.AccountMappings.Add(created.Value!);
        await _db.SaveChangesAsync(ct);
        var m = created.Value!;
        return Result<AccountMappingResponse>.Success(
            new AccountMappingResponse(m.Id, m.AnayaCode, m.ExternalCode, m.ExternalName));
    }

    // ---- Accounting export (integration point) ----
    /// <summary>Datasets: day-book, sales-register, purchase-register, receipts,
    /// payments, expenses, receivables, payables, gst-summary. Returns rows as
    /// header + string cells; the controller renders CSV or JSON. Account
    /// codes are replaced by mapped external codes where a mapping exists.</summary>
    public async Task<(IReadOnlyList<string> Headers, List<IReadOnlyList<string>> Rows)>
        ExportAsync(string dataset, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var mappings = await _db.AccountMappings.ToDictionaryAsync(
            m => m.AnayaCode, m => m.ExternalCode, ct);
        string Map(string code) => mappings.TryGetValue(code, out var ext) ? ext : code;
        var rows = new List<IReadOnlyList<string>>();

        switch (dataset.ToLowerInvariant())
        {
            case "expenses":
                foreach (var e in await ListExpensesAsync(from, to, ct))
                    rows.Add(new[] { e.ExpenseDate.ToString("yyyy-MM-dd"), e.Category,
                        AccountingExport.Money(e.Amount), e.Method, e.Reference ?? "", e.Note ?? "" });
                return (new[] { "date", "category", "amount", "method", "reference", "note" }, rows);
            case "receivables":
            case "payables":
            {
                var ageing = await AgeingAsync(
                    dataset.Equals("payables", StringComparison.OrdinalIgnoreCase) ? "AP" : "AR",
                    to, ct);
                foreach (var r in ageing.Rows)
                    rows.Add(new[] { r.Id.ToString(), r.Kind, r.PartyId?.ToString() ?? "",
                        AccountingExport.Money(r.Amount), AccountingExport.Money(r.Paid),
                        AccountingExport.Money(r.Outstanding),
                        r.DueDate.ToString("yyyy-MM-dd"), r.Bucket, r.Status });
                return (new[] { "id", "kind", "party_id", "amount", "paid", "outstanding",
                    "due_date", "ageing_bucket", "status" }, rows);
            }
            case "gst-summary":
            {
                var summary = await SummaryAsync(from, to, ct);
                rows.Add(new[] { from.ToString("yyyy-MM-dd"), to.ToString("yyyy-MM-dd"),
                    AccountingExport.Money(summary.Sales),
                    AccountingExport.Money(summary.GstOutput),
                    AccountingExport.Money(summary.GstInput),
                    AccountingExport.Money(summary.GstOutput - summary.GstInput) });
                return (new[] { "from", "to", "sales_taxable_approx", "gst_output",
                    "gst_input_itc", "net_gst" }, rows);
            }
            default:
            {
                var kind = dataset.ToLowerInvariant() switch
                {
                    "sales-register" => "sales",
                    "purchase-register" => "purchase",
                    "receipts" => "receipts",
                    "payments" => "payments",
                    _ => "day-book",
                };
                var entries = kind == "day-book"
                    ? await DayBookAsync(from, to, null, ct)
                    : await RegisterAsync(kind, from, to, ct);
                foreach (var entry in entries)
                    foreach (var line in entry.Lines)
                        rows.Add(new[]
                        {
                            entry.EntryDate.ToString("yyyy-MM-dd"), entry.EntryNumber,
                            entry.SourceType, entry.SourceId.ToString(),
                            Map(line.AccountCode), line.AccountName,
                            AccountingExport.Money(line.Debit),
                            AccountingExport.Money(line.Credit),
                            entry.Narration ?? "",
                        });
                return (new[] { "date", "entry_number", "source_type", "source_id",
                    "account_code", "account_name", "debit", "credit", "narration" }, rows);
            }
        }
    }

    // ---- Accounting import (integration point) ----
    /// <summary>Import types: opening-balances (accountCode, debit, credit, date),
    /// account-mappings (anayaCode, externalCode, externalName),
    /// payment-confirmations (payableId|invoiceId, amount, method, reference),
    /// receipt-confirmations (receivableId|orderId, amount, method, reference).
    /// Per-row validation with reasons; batch idempotency key replays the
    /// original result; payment/receipt references dedupe per row.</summary>
    public async Task<Result<AccountingImportResult>> ImportAsync(string importType,
        AccountingImportRequest request, CancellationToken ct)
    {
        var type = importType.ToLowerInvariant();
        if (type is not ("opening-balances" or "account-mappings"
                or "payment-confirmations" or "receipt-confirmations"))
            return Result<AccountingImportResult>.Failure(Errors.Validation(
                "Import type must be opening-balances, account-mappings, " +
                "payment-confirmations or receipt-confirmations."));
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
            return Result<AccountingImportResult>.Failure(Errors.Validation(
                "IdempotencyKey is required so a re-import cannot double-post."));

        var existingLog = await _db.AccountingImportLogs.FirstOrDefaultAsync(
            l => l.IdempotencyKey == request.IdempotencyKey, ct);
        if (existingLog is not null)
        {
            var prior = existingLog.DetailJson is null
                ? new List<AccountingImportRowResult>()
                : JsonSerializer.Deserialize<List<AccountingImportRowResult>>(
                    existingLog.DetailJson) ?? new();
            return Result<AccountingImportResult>.Success(new AccountingImportResult(
                existingLog.Id, existingLog.ImportType, true, existingLog.RowsReceived,
                existingLog.RowsAccepted, existingLog.RowsRejected, prior));
        }

        var results = new List<AccountingImportRowResult>();
        for (var i = 0; i < request.Rows.Count; i++)
        {
            var fields = request.Rows[i].Fields;
            string? Get(string key) => fields.TryGetValue(key, out var v) ? v : null;
            var (accepted, reason) = type switch
            {
                "opening-balances" => await ImportOpeningBalanceAsync(Get, ct),
                "account-mappings" => await ImportMappingAsync(Get, ct),
                "payment-confirmations" => await ImportConfirmationAsync(Get, true, ct),
                _ => await ImportConfirmationAsync(Get, false, ct),
            };
            results.Add(new AccountingImportRowResult(i + 1, accepted, reason));
        }

        var log = AccountingImportLog.Create(type, request.IdempotencyKey,
            request.Rows.Count, results.Count(r => r.Accepted),
            results.Count(r => !r.Accepted), JsonSerializer.Serialize(results));
        _db.AccountingImportLogs.Add(log);
        await _db.SaveChangesAsync(ct);
        return Result<AccountingImportResult>.Success(new AccountingImportResult(
            log.Id, type, false, log.RowsReceived, log.RowsAccepted, log.RowsRejected,
            results));
    }

    private async Task<(bool, string?)> ImportOpeningBalanceAsync(
        Func<string, string?> get, CancellationToken ct)
    {
        var code = get("accountCode")?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code) || !TraditionalAccounts.IsKnown(code))
            return (false, $"Unknown accountCode '{code}'; use a traditional ledger code.");
        if (!decimal.TryParse(get("debit") ?? "0", NumberStyles.Number,
                CultureInfo.InvariantCulture, out var debit)
            || !decimal.TryParse(get("credit") ?? "0", NumberStyles.Number,
                CultureInfo.InvariantCulture, out var credit)
            || debit < 0 || credit < 0 || (debit == 0 && credit == 0))
            return (false, "debit/credit must be non-negative and one must be positive.");
        var date = DateOnly.TryParse(get("date"), out var parsed)
            ? parsed : DateOnly.FromDateTime(DateTime.UtcNow);
        var sourceId = Guid.NewGuid();
        var posted = await _posting.PostAsync("OPENING_BALANCE", sourceId, date,
            $"Opening balance {code}",
            PostingTemplates.OpeningBalanceEntry(code, debit, credit), ct, _tenant.TenantId);
        return posted.IsSuccess ? (true, null) : (false, posted.Error!.Message);
    }

    private async Task<(bool, string?)> ImportMappingAsync(
        Func<string, string?> get, CancellationToken ct)
    {
        var anaya = get("anayaCode");
        var external = get("externalCode");
        if (string.IsNullOrWhiteSpace(anaya) || string.IsNullOrWhiteSpace(external))
            return (false, "anayaCode and externalCode are required.");
        var result = await UpsertMappingAsync(
            new AccountMappingRequest(anaya, external, get("externalName")), ct);
        return result.IsSuccess ? (true, null) : (false, result.Error!.Message);
    }

    private async Task<(bool, string?)> ImportConfirmationAsync(
        Func<string, string?> get, bool isPayment, CancellationToken ct)
    {
        if (!decimal.TryParse(get("amount"), NumberStyles.Number,
                CultureInfo.InvariantCulture, out var amount) || amount <= 0)
            return (false, "amount must be a positive number.");
        var method = (get("method") ?? "BANK").Trim().ToUpperInvariant();
        if (method is not ("CASH" or "BANK" or "UPI" or "CARD"))
            return (false, "method must be CASH, BANK, UPI or CARD.");
        var reference = get("reference")?.Trim();
        if (!string.IsNullOrWhiteSpace(reference)
            && await _db.Payments.AnyAsync(p => p.Reference == reference, ct))
            return (false, $"Reference {reference} already recorded; row skipped (idempotent).");

        Guid? payableId = null; Guid? receivableId = null;
        if (isPayment)
        {
            Payable? payable = null;
            if (Guid.TryParse(get("payableId"), out var pid))
                payable = await _db.Payables.FirstOrDefaultAsync(p => p.Id == pid, ct);
            else if (Guid.TryParse(get("invoiceId"), out var iid))
                payable = await _db.Payables.FirstOrDefaultAsync(p => p.InvoiceId == iid, ct);
            if (payable is null) return (false, "Payable not found for payableId/invoiceId.");
            var paid = await _db.Payments.Where(p => p.PayableId == payable.Id)
                .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
            if (amount > payable.Amount - paid)
                return (false, $"Amount exceeds outstanding {payable.Amount - paid}.");
            payableId = payable.Id;
            var payment = Payment.Create(payableId, null, amount, method,
                DateTimeOffset.UtcNow, reference).Value!;
            _db.Payments.Add(payment);
            payable.ApplyPayment(paid + amount);
            await _posting.PostOrCaseAsync("SUPPLIER_PAYMENT", payment.Id,
                DateOnly.FromDateTime(DateTime.UtcNow), "Supplier payment (imported)",
                PostingTemplates.SupplierPayment(amount, 0m, method),
                new { reference }, ct, _tenant.TenantId);
        }
        else
        {
            Receivable? receivable = null;
            if (Guid.TryParse(get("receivableId"), out var rid))
                receivable = await _db.Receivables.FirstOrDefaultAsync(r => r.Id == rid, ct);
            else if (Guid.TryParse(get("orderId"), out var oid))
                receivable = await _db.Receivables.FirstOrDefaultAsync(r => r.OrderId == oid, ct);
            if (receivable is null) return (false, "Receivable not found for receivableId/orderId.");
            var paid = await _db.Payments.Where(p => p.ReceivableId == receivable.Id)
                .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
            if (amount > receivable.Amount - paid)
                return (false, $"Amount exceeds outstanding {receivable.Amount - paid}.");
            receivableId = receivable.Id;
            var payment = Payment.Create(null, receivableId, amount, method,
                DateTimeOffset.UtcNow, reference).Value!;
            _db.Payments.Add(payment);
            receivable.ApplyPayment(paid + amount);
            await _posting.PostOrCaseAsync("CUSTOMER_RECEIPT", payment.Id,
                DateOnly.FromDateTime(DateTime.UtcNow), "Customer receipt (imported)",
                PostingTemplates.Clean(new[]
                {
                    new PostingLine(method == "CASH"
                        ? TraditionalAccounts.Cash : TraditionalAccounts.Bank, amount, 0m),
                    new PostingLine(receivable.Kind == Receivable.KindUdhaar
                        ? TraditionalAccounts.UdhaarReceivable
                        : TraditionalAccounts.CustomerReceivable, 0m, amount),
                }), new { reference }, ct, _tenant.TenantId);
        }
        return (true, null);
    }

    public async Task<IReadOnlyList<AccountingImportLogResponse>> ListImportLogsAsync(
        CancellationToken ct) =>
        (await _db.AccountingImportLogs.OrderByDescending(l => l.CreatedAt)
            .Take(100).ToListAsync(ct))
            .Select(l => new AccountingImportLogResponse(l.Id, l.ImportType,
                l.IdempotencyKey, l.RowsReceived, l.RowsAccepted, l.RowsRejected,
                l.CreatedAt)).ToList();
}
