using Anaya.Shared.Kernel;

namespace Anaya.Finance.Domain;

// Slice 12 (E10) — SIMPLE TRADITIONAL finance, not accounting software.
// D-4 FREEZE (Babi, 2026-12-20): built-in GL in Anaya Finance is the book of
// record. Scope clarification (Babi, 2026-12-20, verbatim): "Rio, I want to
// keep it simple finance module, traditional we are not building accounting
// here." And: "We will keep integration point for accounting data for
// importing and exporting" — export/import is an integration point (see
// AccountMapping / AccountingImportLog below), the book stays here.
//
// So: a flat list of traditional ledger heads (no chart-of-accounts
// hierarchy), simple balanced day-book entries behind the registers, monthly
// period open/close/lock (no year-end machinery beyond a carry-forward
// summary), AP/AR, expenses, cash/bank reconciliation, gift-card and
// loyalty-liability subledgers, settlement queues. No TDS/budget modules
// (minimal fields only where a story names them), no consolidation.

/// <summary>The flat traditional ledger heads. Codes are stable export keys;
/// AccountMapping aligns them to an external system's codes.</summary>
public static class TraditionalAccounts
{
    public const string Cash = "CASH";
    public const string Bank = "BANK";
    public const string BankClearing = "BANK_CLEARING"; // card/UPI awaiting settlement
    public const string Sales = "SALES";
    public const string SalesReturns = "SALES_RETURNS";
    public const string GstOutput = "GST_OUTPUT";
    public const string GstInput = "GST_INPUT";
    public const string Cogs = "COGS";
    public const string Inventory = "INVENTORY";
    public const string Purchase = "PURCHASE";
    public const string SupplierPayable = "SUPPLIER_PAYABLE";
    public const string CustomerReceivable = "CUSTOMER_RECEIVABLE"; // B2B
    public const string UdhaarReceivable = "UDHAAR_RECEIVABLE";
    public const string LoyaltyLiability = "LOYALTY_LIABILITY";
    public const string GiftCardLiability = "GIFT_CARD_LIABILITY";
    public const string CouponDiscount = "COUPON_DISCOUNT";
    public const string CodReceivable = "COD_RECEIVABLE";
    public const string CourierPayable = "COURIER_PAYABLE";
    public const string DeliveryIncome = "DELIVERY_INCOME";
    public const string Expense = "EXPENSE";
    public const string CashVariance = "CASH_VARIANCE";
    public const string OpeningBalance = "OPENING_BALANCE";
    public const string TdsPayable = "TDS_PAYABLE";

    public static readonly IReadOnlyList<(string Code, string Name, string Type)> All = new[]
    {
        (Cash, "Cash in hand", GlAccount.Asset),
        (Bank, "Bank", GlAccount.Asset),
        (BankClearing, "Card/UPI clearing", GlAccount.Asset),
        (Sales, "Sales", GlAccount.Revenue),
        (SalesReturns, "Sales returns", GlAccount.Revenue),
        (GstOutput, "GST output tax", GlAccount.Liability),
        (GstInput, "GST input credit", GlAccount.Asset),
        (Cogs, "Cost of goods sold", GlAccount.Expense),
        (Inventory, "Stock in hand", GlAccount.Asset),
        (Purchase, "Purchases", GlAccount.Expense),
        (SupplierPayable, "Supplier payable", GlAccount.Liability),
        (CustomerReceivable, "Customer receivable (B2B)", GlAccount.Asset),
        (UdhaarReceivable, "Udhaar receivable", GlAccount.Asset),
        (LoyaltyLiability, "Loyalty points liability", GlAccount.Liability),
        (GiftCardLiability, "Gift card liability", GlAccount.Liability),
        (CouponDiscount, "Coupon/points discount", GlAccount.Expense),
        (CodReceivable, "COD receivable", GlAccount.Asset),
        (CourierPayable, "Courier payable", GlAccount.Liability),
        (DeliveryIncome, "Delivery charges", GlAccount.Revenue),
        (Expense, "Expenses", GlAccount.Expense),
        (CashVariance, "Cash variance", GlAccount.Expense),
        (OpeningBalance, "Opening balance", GlAccount.Equity),
        (TdsPayable, "TDS payable", GlAccount.Liability),
    };

    public static bool IsKnown(string code) => All.Any(a => a.Code == code);
}

/// <summary>One line of a simple balanced day-book entry, by ledger code.</summary>
public sealed record PostingLine(string AccountCode, decimal Debit, decimal Credit);

/// <summary>
/// The simple traditional posting templates (S-E10.1, descoped from an
/// elaborate posting-rule engine per Babi's correction): each business cycle
/// maps to a fixed, readable set of debit/credit legs. Every template
/// balances by construction; the caller still checks before posting.
/// </summary>
public static class PostingTemplates
{
    private static PostingLine Dr(string code, decimal amount) => new(code, Round(amount), 0m);
    private static PostingLine Cr(string code, decimal amount) => new(code, 0m, Round(amount));
    public static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    /// <summary>Drops zero legs; a template that ends empty posts nothing.</summary>
    public static List<PostingLine> Clean(IEnumerable<PostingLine> lines) =>
        lines.Where(l => l.Debit != 0m || l.Credit != 0m).ToList();

    public static bool Balances(IReadOnlyList<PostingLine> lines) =>
        lines.Count >= 2 && Round(lines.Sum(l => l.Debit)) == Round(lines.Sum(l => l.Credit))
        && lines.Sum(l => l.Debit) > 0m;

    /// <summary>Sale: tenders in (cash / clearing / udhaar / points / coupon /
    /// gift card), sales + GST output out. Taxable is derived as
    /// grandTotal − tax when the snapshot taxable is absent, never invented:
    /// callers pass the snapshot values they have.</summary>
    public static List<PostingLine> Sale(decimal grandTotal, decimal taxTotal,
        IReadOnlyList<(string Method, decimal Amount)> tenders)
    {
        var lines = new List<PostingLine>();
        foreach (var (method, amount) in tenders)
        {
            lines.Add(Dr(method switch
            {
                "CASH" => TraditionalAccounts.Cash,
                "CREDIT" => TraditionalAccounts.UdhaarReceivable,
                "POINTS" => TraditionalAccounts.LoyaltyLiability,
                "COUPON" => TraditionalAccounts.CouponDiscount,
                "GIFT_CARD" or "VOUCHER" => TraditionalAccounts.GiftCardLiability,
                _ => TraditionalAccounts.BankClearing, // CARD/UPI/BANK/wallet
            }, amount));
        }
        var tenderTotal = Round(tenders.Sum(t => t.Amount));
        if (lines.Count == 0 || tenderTotal != Round(grandTotal))
        {
            // No tender snapshot (older payload): whole amount to clearing is
            // a guess — refuse by returning unbalanced; caller cases it.
            return new List<PostingLine> { Dr(TraditionalAccounts.BankClearing, grandTotal) };
        }
        lines.Add(Cr(TraditionalAccounts.Sales, grandTotal - taxTotal));
        lines.Add(Cr(TraditionalAccounts.GstOutput, taxTotal));
        return Clean(lines);
    }

    public static List<PostingLine> OrderInvoice(decimal grandTotal, decimal taxTotal,
        decimal deliveryCharge, string paymentMode)
    {
        var debitCode = paymentMode switch
        {
            "COD" => TraditionalAccounts.CodReceivable,
            "CREDIT" => TraditionalAccounts.CustomerReceivable,
            "CASH" => TraditionalAccounts.Cash,
            _ => TraditionalAccounts.BankClearing,
        };
        return Clean(new[]
        {
            Dr(debitCode, grandTotal),
            Cr(TraditionalAccounts.Sales, grandTotal - taxTotal - deliveryCharge),
            Cr(TraditionalAccounts.DeliveryIncome, deliveryCharge),
            Cr(TraditionalAccounts.GstOutput, taxTotal),
        });
    }

    /// <summary>Supplier invoice approved: purchase + input GST against payable.</summary>
    public static List<PostingLine> SupplierInvoice(decimal total, decimal taxAmount) =>
        Clean(new[]
        {
            Dr(TraditionalAccounts.Purchase, total - taxAmount),
            Dr(TraditionalAccounts.GstInput, taxAmount),
            Cr(TraditionalAccounts.SupplierPayable, total),
        });

    /// <summary>Goods received (GRN): stock in against purchases clearing —
    /// kept simple: stock against purchase so the purchase register and stock
    /// value move together; the supplier invoice then books the payable.</summary>
    public static List<PostingLine> GoodsReceived(decimal value) =>
        Clean(new[] { Dr(TraditionalAccounts.Inventory, value), Cr(TraditionalAccounts.Purchase, value) });

    public static List<PostingLine> Cogs(decimal amount) =>
        Clean(new[] { Dr(TraditionalAccounts.Cogs, amount), Cr(TraditionalAccounts.Inventory, amount) });

    /// <summary>Refund: sales returns + GST reversal against the refund tender.</summary>
    public static List<PostingLine> Refund(decimal amount, decimal taxReversal, string method) =>
        Clean(new[]
        {
            Dr(TraditionalAccounts.SalesReturns, amount - taxReversal),
            Dr(TraditionalAccounts.GstOutput, taxReversal),
            Cr(method switch
            {
                "CASH" => TraditionalAccounts.Cash,
                "UDHAAR" => TraditionalAccounts.UdhaarReceivable,
                "POINTS" => TraditionalAccounts.LoyaltyLiability,
                _ => TraditionalAccounts.BankClearing,
            }, amount),
        });

    public static List<PostingLine> ExpenseEntry(decimal amount, string method) =>
        Clean(new[]
        {
            Dr(TraditionalAccounts.Expense, amount),
            Cr(method == "CASH" ? TraditionalAccounts.Cash : TraditionalAccounts.Bank, amount),
        });

    public static List<PostingLine> GiftCardIssue(decimal amount, string method) =>
        Clean(new[]
        {
            Dr(method == "CASH" ? TraditionalAccounts.Cash : TraditionalAccounts.BankClearing, amount),
            Cr(TraditionalAccounts.GiftCardLiability, amount),
        });

    public static List<PostingLine> UdhaarDebit(decimal amount) =>
        Clean(new[] { Dr(TraditionalAccounts.UdhaarReceivable, amount), Cr(TraditionalAccounts.Sales, amount) });

    public static List<PostingLine> UdhaarRepay(decimal amount, string method) =>
        Clean(new[]
        {
            Dr(method == "CASH" ? TraditionalAccounts.Cash : TraditionalAccounts.Bank, amount),
            Cr(TraditionalAccounts.UdhaarReceivable, amount),
        });

    /// <summary>Loyalty liability movement: increase charges discount expense,
    /// decrease releases it. Delta may be negative.</summary>
    public static List<PostingLine> LoyaltyLiabilityDelta(decimal delta) =>
        delta >= 0
            ? Clean(new[] { Dr(TraditionalAccounts.CouponDiscount, delta), Cr(TraditionalAccounts.LoyaltyLiability, delta) })
            : Clean(new[] { Dr(TraditionalAccounts.LoyaltyLiability, -delta), Cr(TraditionalAccounts.CouponDiscount, -delta) });

    public static List<PostingLine> CodCollected(decimal amount) =>
        Clean(new[] { Dr(TraditionalAccounts.CodReceivable, amount), Cr(TraditionalAccounts.Sales, amount) });

    /// <summary>Courier remittance: bank in, shortage to variance, courier
    /// charge to payable, COD receivable cleared.</summary>
    public static List<PostingLine> CourierSettlement(decimal expected, decimal remitted,
        decimal shortage, decimal courierCharge) =>
        Clean(new[]
        {
            Dr(TraditionalAccounts.Bank, remitted),
            Dr(TraditionalAccounts.CashVariance, shortage),
            Dr(TraditionalAccounts.Expense, courierCharge),
            Cr(TraditionalAccounts.CodReceivable, expected),
            Cr(TraditionalAccounts.CourierPayable, courierCharge),
        });

    public static List<PostingLine> CashVarianceEntry(decimal variance) =>
        variance >= 0
            ? Clean(new[] { Dr(TraditionalAccounts.Cash, variance), Cr(TraditionalAccounts.CashVariance, variance) })
            : Clean(new[] { Dr(TraditionalAccounts.CashVariance, -variance), Cr(TraditionalAccounts.Cash, -variance) });

    public static List<PostingLine> SupplierPayment(decimal gross, decimal tds, string method) =>
        Clean(new[]
        {
            Dr(TraditionalAccounts.SupplierPayable, gross),
            Cr(method == "CASH" ? TraditionalAccounts.Cash : TraditionalAccounts.Bank, gross - tds),
            Cr(TraditionalAccounts.TdsPayable, tds),
        });

    public static List<PostingLine> OpeningBalanceEntry(string accountCode, decimal debit, decimal credit) =>
        Clean(new[]
        {
            Dr(accountCode, debit), Cr(accountCode, credit),
            debit >= credit
                ? Cr(TraditionalAccounts.OpeningBalance, debit - credit)
                : Dr(TraditionalAccounts.OpeningBalance, credit - debit),
        });
}

/// <summary>AP/AR ageing buckets (traditional: current, 1–30, 31–60, 61–90, 90+).</summary>
public static class Ageing
{
    public static string Bucket(DateOnly dueDate, DateOnly asOf)
    {
        var days = asOf.DayNumber - dueDate.DayNumber;
        return days <= 0 ? "CURRENT" : days <= 30 ? "1-30" : days <= 60 ? "31-60"
            : days <= 90 ? "61-90" : "90+";
    }
}

/// <summary>Minimal monthly period (S-E10.2 descoped): OPEN → CLOSED → LOCKED
/// (locked terminal). Posting into a non-OPEN period is refused and cased.
/// No year-end machinery: a carry-forward summary query is the year-end.</summary>
public sealed class FinancePeriod : IAuditable
{
    public const string Open = "OPEN";
    public const string Closed = "CLOSED";
    public const string Locked = "LOCKED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>yyyy-MM.</summary>
    public string Period { get; private set; } = string.Empty;
    public string Status { get; private set; } = Open;
    public Guid? ClosedBy { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private FinancePeriod() { }
    private FinancePeriod(string period) { Id = Guid.NewGuid(); Period = period; }

    public static string PeriodOf(DateOnly date) => $"{date.Year:D4}-{date.Month:D2}";

    public static Result<FinancePeriod> Create(string period)
    {
        if (!IsValidPeriod(period))
            return Result<FinancePeriod>.Failure(Errors.Validation("Period must be yyyy-MM."));
        return Result<FinancePeriod>.Success(new FinancePeriod(period));
    }

    public static bool IsValidPeriod(string? period) =>
        period is { Length: 7 } && period[4] == '-'
        && int.TryParse(period[..4], out var y) && y is >= 2000 and <= 2100
        && int.TryParse(period[5..], out var m) && m is >= 1 and <= 12;

    public bool AllowsPosting => Status == Open;

    public Result Close(Guid actor)
    {
        if (Status != Open)
            return Result.Failure(Errors.Validation($"Only an OPEN period can close (current: {Status})."));
        Status = Closed; ClosedBy = actor; ClosedAt = DateTimeOffset.UtcNow;
        return Result.Success();
    }

    public Result Reopen()
    {
        if (Status != Closed)
            return Result.Failure(Errors.Validation("Only a CLOSED period can reopen; LOCKED is terminal."));
        Status = Open; ClosedBy = null; ClosedAt = null;
        return Result.Success();
    }

    public Result Lock(Guid actor)
    {
        if (Status != Closed)
            return Result.Failure(Errors.Validation("Close the period before locking it."));
        Status = Locked; ClosedBy = actor; ClosedAt = DateTimeOffset.UtcNow;
        return Result.Success();
    }
}

/// <summary>Simple expense entry (traditional): category, amount, paid-by.</summary>
public sealed class Expense : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Category { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }
    public string Method { get; private set; } = "CASH";
    public DateOnly ExpenseDate { get; private set; }
    public Guid? StoreId { get; private set; }
    public string? Note { get; private set; }
    public string? Reference { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private Expense() { }
    private Expense(string category, decimal amount, string method, DateOnly date,
        Guid? storeId, string? note, string? reference)
    {
        Id = Guid.NewGuid(); Category = category; Amount = amount; Method = method;
        ExpenseDate = date; StoreId = storeId; Note = note; Reference = reference;
    }

    public static Result<Expense> Create(string category, decimal amount, string method,
        DateOnly date, Guid? storeId, string? note, string? reference)
    {
        if (string.IsNullOrWhiteSpace(category))
            return Result<Expense>.Failure(Errors.Validation("Category is required."));
        if (amount <= 0)
            return Result<Expense>.Failure(Errors.Validation("Amount must be positive."));
        if (method is not ("CASH" or "BANK" or "UPI" or "CARD"))
            return Result<Expense>.Failure(Errors.Validation("Method must be CASH, BANK, UPI or CARD."));
        if (date == default)
            return Result<Expense>.Failure(Errors.Validation("ExpenseDate is required."));
        return Result<Expense>.Success(new Expense(category.Trim(), amount, method,
            date, storeId, note?.Trim(), reference?.Trim()));
    }
}

/// <summary>Gift-card subledger (deferred from Slice 10): issue → redeem in
/// parts → exhausted/expired/cancelled. Balance never negative; double-spend
/// is guarded by the balance check under the row's version token.</summary>
public sealed class GiftCard : IAuditable
{
    public const string Active = "ACTIVE";
    public const string Exhausted = "EXHAUSTED";
    public const string Expired = "EXPIRED";
    public const string Cancelled = "CANCELLED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public decimal IssuedAmount { get; private set; }
    public decimal Balance { get; private set; }
    public string Status { get; private set; } = Active;
    public DateOnly? ExpiresOn { get; private set; }
    public Guid? CustomerId { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private GiftCard() { }
    private GiftCard(string code, decimal amount, DateOnly? expiresOn, Guid? customerId)
    {
        Id = Guid.NewGuid(); Code = code; IssuedAmount = amount; Balance = amount;
        ExpiresOn = expiresOn; CustomerId = customerId;
    }

    public static Result<GiftCard> Issue(string code, decimal amount, DateOnly? expiresOn,
        Guid? customerId)
    {
        if (string.IsNullOrWhiteSpace(code))
            return Result<GiftCard>.Failure(Errors.Validation("Gift card code is required."));
        if (amount <= 0)
            return Result<GiftCard>.Failure(Errors.Validation("Amount must be positive."));
        return Result<GiftCard>.Success(new GiftCard(code.Trim().ToUpperInvariant(),
            amount, expiresOn, customerId));
    }

    public Result Redeem(decimal amount, DateOnly today)
    {
        if (Status != Active)
            return Result.Failure(Errors.Validation($"Gift card is {Status} and cannot be redeemed."));
        if (ExpiresOn.HasValue && today > ExpiresOn.Value)
        {
            Status = Expired;
            return Result.Failure(Errors.Validation("Gift card has expired."));
        }
        if (amount <= 0)
            return Result.Failure(Errors.Validation("Amount must be positive."));
        if (amount > Balance)
            return Result.Failure(Errors.Validation(
                $"Redeem amount {amount} exceeds gift card balance {Balance}."));
        Balance -= amount;
        if (Balance == 0m) Status = Exhausted;
        return Result.Success();
    }

    public Result Cancel()
    {
        if (Status is Exhausted or Cancelled)
            return Result.Failure(Errors.Validation($"Gift card is already {Status}."));
        Status = Cancelled;
        return Result.Success();
    }
}

/// <summary>Append-only gift-card movement.</summary>
public sealed class GiftCardTransaction : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid GiftCardId { get; private set; }
    public string Kind { get; private set; } = string.Empty; // ISSUE/REDEEM/CANCEL
    public decimal Amount { get; private set; }
    public decimal BalanceAfter { get; private set; }
    public Guid? SaleId { get; private set; }
    public string? Reference { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private GiftCardTransaction() { }
    public static GiftCardTransaction Create(Guid giftCardId, string kind, decimal amount,
        decimal balanceAfter, Guid? saleId, string? reference) => new()
    {
        Id = Guid.NewGuid(), GiftCardId = giftCardId, Kind = kind, Amount = amount,
        BalanceAfter = balanceAfter, SaleId = saleId, Reference = reference,
    };
}

/// <summary>One imported bank/card/UPI statement line (S-E10.3). Import is a
/// placeholder point: rows arrive by API/CSV, no bank vendor is named.
/// Auto-match by reference, else amount+date window; unmatched stay queued.</summary>
public sealed class BankStatementLine : IAuditable
{
    public const string Unmatched = "UNMATCHED";
    public const string Matched = "MATCHED";
    public const string Ignored = "IGNORED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid? BankAccountId { get; private set; }
    public DateOnly StatementDate { get; private set; }
    public decimal Amount { get; private set; } // + credit, − debit
    public string? Reference { get; private set; }
    public string? Narration { get; private set; }
    public string Status { get; private set; } = Unmatched;
    public Guid? MatchedSettlementId { get; private set; }
    public Guid? MatchedPaymentId { get; private set; }
    public string? MatchNote { get; private set; }
    /// <summary>Idempotency: same import file/row re-imported is a no-op.</summary>
    public string? ImportKey { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private BankStatementLine() { }
    private BankStatementLine(Guid? bankAccountId, DateOnly date, decimal amount,
        string? reference, string? narration, string? importKey)
    {
        Id = Guid.NewGuid(); BankAccountId = bankAccountId; StatementDate = date;
        Amount = amount; Reference = reference; Narration = narration; ImportKey = importKey;
    }

    public static Result<BankStatementLine> Create(Guid? bankAccountId, DateOnly date,
        decimal amount, string? reference, string? narration, string? importKey)
    {
        if (date == default)
            return Result<BankStatementLine>.Failure(Errors.Validation("StatementDate is required."));
        if (amount == 0m)
            return Result<BankStatementLine>.Failure(Errors.Validation("Amount cannot be zero."));
        return Result<BankStatementLine>.Success(new BankStatementLine(bankAccountId,
            date, amount, reference?.Trim(), narration?.Trim(), importKey?.Trim()));
    }

    public Result Match(Guid? settlementId, Guid? paymentId, string? note)
    {
        if (Status == Matched)
            return Result.Failure(Errors.Validation("Statement line is already matched."));
        if (settlementId is null && paymentId is null)
            return Result.Failure(Errors.Validation("Match needs a settlement or a payment."));
        Status = Matched; MatchedSettlementId = settlementId;
        MatchedPaymentId = paymentId; MatchNote = note?.Trim();
        return Result.Success();
    }

    public Result Unmatch()
    {
        if (Status != Matched)
            return Result.Failure(Errors.Validation("Only a matched line can be unmatched."));
        Status = Unmatched; MatchedSettlementId = null; MatchedPaymentId = null;
        return Result.Success();
    }

    public Result Ignore(string? note)
    {
        if (Status == Matched)
            return Result.Failure(Errors.Validation("Unmatch before ignoring."));
        Status = Ignored; MatchNote = note?.Trim();
        return Result.Success();
    }
}

/// <summary>Supplier payment proposal/run line (S-E10.4): maker proposes,
/// a different checker approves, then execution records the payment.
/// TDS is a minimal deduction field only (descoped module, per correction).</summary>
public sealed class PaymentProposal : IAuditable
{
    public const string Proposed = "PROPOSED";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Executed = "EXECUTED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid PayableId { get; private set; }
    public decimal GrossAmount { get; private set; }
    public decimal TdsAmount { get; private set; }
    public decimal NetAmount => GrossAmount - TdsAmount;
    public string Method { get; private set; } = "BANK";
    public string Status { get; private set; } = Proposed;
    public Guid ProposedBy { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public string? DecisionNote { get; private set; }
    public Guid? PaymentId { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private PaymentProposal() { }
    private PaymentProposal(Guid payableId, decimal gross, decimal tds, string method, Guid maker)
    {
        Id = Guid.NewGuid(); PayableId = payableId; GrossAmount = gross;
        TdsAmount = tds; Method = method; ProposedBy = maker;
    }

    public static Result<PaymentProposal> Create(Guid payableId, decimal gross, decimal tds,
        string method, Guid maker)
    {
        if (payableId == Guid.Empty || maker == Guid.Empty)
            return Result<PaymentProposal>.Failure(Errors.Validation("PayableId and maker are required."));
        if (gross <= 0)
            return Result<PaymentProposal>.Failure(Errors.Validation("GrossAmount must be positive."));
        if (tds < 0 || tds >= gross)
            return Result<PaymentProposal>.Failure(Errors.Validation("TdsAmount must be >= 0 and less than gross."));
        if (method is not ("CASH" or "BANK" or "UPI" or "CARD"))
            return Result<PaymentProposal>.Failure(Errors.Validation("Method must be CASH, BANK, UPI or CARD."));
        return Result<PaymentProposal>.Success(new PaymentProposal(payableId, gross, tds, method, maker));
    }

    public Result Decide(bool approve, Guid checker, string? note)
    {
        if (Status != Proposed)
            return Result.Failure(Errors.Validation($"Proposal is already {Status}."));
        if (checker == ProposedBy)
            return Result.Failure(Errors.Validation(
                "Maker-checker: the proposer cannot approve their own payment proposal."));
        Status = approve ? Approved : Rejected;
        DecidedBy = checker; DecisionNote = note?.Trim();
        return Result.Success();
    }

    public Result Execute(Guid paymentId)
    {
        if (Status != Approved)
            return Result.Failure(Errors.Validation("Only an APPROVED proposal can be executed."));
        Status = Executed; PaymentId = paymentId;
        return Result.Success();
    }
}

/// <summary>Simple dunning/reminder log (no message is sent — sending needs a
/// messaging vendor freeze; this records that a reminder is due/made).</summary>
public sealed class DunningRecord : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid ReceivableId { get; private set; }
    public string Channel { get; private set; } = "MANUAL";
    public string Note { get; private set; } = string.Empty;
    public decimal AmountDue { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private DunningRecord() { }
    public static Result<DunningRecord> Create(Guid receivableId, string channel,
        string note, decimal amountDue)
    {
        if (receivableId == Guid.Empty || string.IsNullOrWhiteSpace(note))
            return Result<DunningRecord>.Failure(Errors.Validation("ReceivableId and note are required."));
        return Result<DunningRecord>.Success(new DunningRecord
        {
            Id = Guid.NewGuid(), ReceivableId = receivableId,
            Channel = string.IsNullOrWhiteSpace(channel) ? "MANUAL" : channel.Trim().ToUpperInvariant(),
            Note = note.Trim(), AmountDue = amountDue,
        });
    }
}

/// <summary>Failed-posting queue (S-E10.1): a cycle that could not post
/// (closed period, unknown cost, missing snapshot) is cased here with the
/// reason and payload, visible and retryable — never silently dropped.</summary>
public sealed class PostingFailure : IAuditable
{
    public const string Open = "OPEN";
    public const string Resolved = "RESOLVED";
    public const string Ignored = "IGNORED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string SourceType { get; private set; } = string.Empty;
    public Guid SourceId { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public string? PayloadJson { get; private set; }
    public string Status { get; private set; } = Open;
    public int RetryCount { get; private set; }
    public Guid? ResolvedBy { get; private set; }
    public string? ResolutionNote { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private PostingFailure() { }
    public static PostingFailure Create(string sourceType, Guid sourceId, string reason,
        string? payloadJson) => new()
    {
        Id = Guid.NewGuid(), SourceType = sourceType, SourceId = sourceId,
        Reason = reason, PayloadJson = payloadJson,
    };

    public void RecordRetry(string reason) { RetryCount++; Reason = reason; }

    public Result Resolve(Guid actor, string? note, bool ignore = false)
    {
        if (Status != Open)
            return Result.Failure(Errors.Validation($"Posting failure is already {Status}."));
        Status = ignore ? Ignored : Resolved;
        ResolvedBy = actor; ResolutionNote = note?.Trim();
        return Result.Success();
    }
}

/// <summary>Accounting integration point — mapping config (Babi: "We will
/// keep integration point for accounting data for importing and exporting").
/// Maps an Anaya ledger code to the external system's code/name. The external
/// package is never named; this is config only.</summary>
public sealed class AccountMapping : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string AnayaCode { get; private set; } = string.Empty;
    public string ExternalCode { get; private set; } = string.Empty;
    public string? ExternalName { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private AccountMapping() { }
    public static Result<AccountMapping> Create(string anayaCode, string externalCode,
        string? externalName)
    {
        if (string.IsNullOrWhiteSpace(anayaCode) || string.IsNullOrWhiteSpace(externalCode))
            return Result<AccountMapping>.Failure(Errors.Validation(
                "AnayaCode and ExternalCode are required."));
        return Result<AccountMapping>.Success(new AccountMapping
        {
            Id = Guid.NewGuid(), AnayaCode = anayaCode.Trim().ToUpperInvariant(),
            ExternalCode = externalCode.Trim(), ExternalName = externalName?.Trim(),
        });
    }

    public void Update(string externalCode, string? externalName)
    {
        ExternalCode = externalCode.Trim(); ExternalName = externalName?.Trim();
    }
}

/// <summary>Accounting import log: one row per import batch, with per-row
/// accept/reject detail kept as JSON. Idempotency key makes a re-import of
/// the same file a no-op replay of the original result.</summary>
public sealed class AccountingImportLog : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string ImportType { get; private set; } = string.Empty;
    public string IdempotencyKey { get; private set; } = string.Empty;
    public int RowsReceived { get; private set; }
    public int RowsAccepted { get; private set; }
    public int RowsRejected { get; private set; }
    public string? DetailJson { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private AccountingImportLog() { }
    public static AccountingImportLog Create(string importType, string idempotencyKey,
        int received, int accepted, int rejected, string? detailJson) => new()
    {
        Id = Guid.NewGuid(), ImportType = importType, IdempotencyKey = idempotencyKey,
        RowsReceived = received, RowsAccepted = accepted, RowsRejected = rejected,
        DetailJson = detailJson,
    };
}

/// <summary>Loyalty liability subledger snapshot (latest reported liability;
/// the journal carries the delta).</summary>
public sealed class LoyaltyLiabilitySnapshot : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public long OutstandingPoints { get; private set; }
    public decimal PointValueRupees { get; private set; }
    public decimal LiabilityRupees { get; private set; }
    public DateTimeOffset AsOf { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private LoyaltyLiabilitySnapshot() { }
    public static LoyaltyLiabilitySnapshot Create(long points, decimal pointValue,
        decimal liability, DateTimeOffset asOf) => new()
    {
        Id = Guid.NewGuid(), OutstandingPoints = points,
        PointValueRupees = pointValue, LiabilityRupees = liability, AsOf = asOf,
    };
}
