using Anaya.Shared.Kernel;

namespace Anaya.Pos.Domain;

/// <summary>
/// One POS invoice. Lifecycle: DRAFT → COMPLETED, VOIDED from COMPLETED,
/// RETURNED from COMPLETED when the Returns service (5010) receives goods
/// back against it (the ReturnReceived consumer, built 2026-12-19 — the
/// sale is returned whatever the outcome, and a further partial return
/// against an already-RETURNED sale stays RETURNED). The charged price stands even if the master
/// price changes later (R3 OFF-01–OFF-10, server-wins for masters only), so
/// lines carry the price as charged. Totals are derived from the lines, never
/// typed in: Subtotal is the gross line value, DiscountTotal and TaxTotal are
/// the sums of the line discounts and taxes, GrandTotal is the sum of the line
/// totals. A sale belongs to an OPEN day session (enforced by the create
/// handler); the DDL column is nullable only for database-level flexibility.
/// InvoiceNumber and IdempotencyKey are both unique — a repeated idempotency
/// key returns the original sale instead of creating a second one.
/// </summary>
public sealed class Sale : IAuditable
{
    public const string Draft = "DRAFT";
    public const string Completed = "COMPLETED";
    public const string Voided = "VOIDED";
    public const string Returned = "RETURNED";
    public const string Held = "HELD";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string InvoiceNumber { get; private set; } = string.Empty;
    /// <summary>References identity.stores; no FK across services.</summary>
    public Guid StoreId { get; private set; }
    /// <summary>References master.tills; no FK across services.</summary>
    public Guid TillId { get; private set; }
    public Guid? DaySessionId { get; private set; }
    /// <summary>References customer.customers; no FK across services. Null = walk-in sale.</summary>
    public Guid? CustomerId { get; private set; }
    /// <summary>Slice 10 Part B: normalised phone snapshot at attach time
    /// (D-3 phone-first identity) — receipt/return lookup without a
    /// cross-service read. Null for walk-in / pre-Part-B sales.</summary>
    public string? CustomerPhone { get; private set; }
    public DateTimeOffset? CustomerAttachedAt { get; private set; }
    public string Status { get; private set; } = Draft;
    public decimal Subtotal { get; private set; }
    public decimal DiscountTotal { get; private set; }
    public decimal TaxTotal { get; private set; }
    public decimal GrandTotal { get; private set; }
    public bool OfflineCreated { get; private set; }
    public DateTimeOffset? SyncedAt { get; private set; }
    /// <summary>Enrolled device that captured the sale offline (S-E4.2).</summary>
    public Guid? DeviceId { get; private set; }
    public Guid? ClientDocumentId { get; private set; }
    public long? DeviceSequence { get; private set; }
    /// <summary>Server-assigned business date for an ingested offline sale
    /// (S-E4.3); null for online sales (their session carries the date).</summary>
    public DateOnly? BusinessDate { get; private set; }
    public string IdempotencyKey { get; private set; } = string.Empty;
    // Slice 6 lifecycle (S-E5.3/S-E5.4/S-E5.11/S-E2.7).
    public Guid? CashierId { get; private set; }
    public Guid? ShiftId { get; private set; }
    public bool IsTraining { get; private set; }
    public string? HoldReason { get; private set; }
    public string? RecallCode { get; private set; }
    public DateTimeOffset? HeldAt { get; private set; }
    public Guid? HeldBy { get; private set; }
    public DateTimeOffset? HoldExpiresAt { get; private set; }
    public string? InvoiceSeries { get; private set; }
    public long? InvoiceSerial { get; private set; }
    public int ReceiptPrintCount { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Sale()
    {
    }

    private Sale(string invoiceNumber, Guid storeId, Guid tillId, Guid daySessionId,
        Guid? customerId, bool offlineCreated, string idempotencyKey)
    {
        Id = Guid.NewGuid();
        InvoiceNumber = invoiceNumber;
        StoreId = storeId;
        TillId = tillId;
        DaySessionId = daySessionId;
        CustomerId = customerId;
        OfflineCreated = offlineCreated;
        IdempotencyKey = idempotencyKey;
    }

    public static Result<Sale> Create(string invoiceNumber, Guid storeId, Guid tillId,
        Guid daySessionId, Guid? customerId, bool offlineCreated, string idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(invoiceNumber))
        {
            return Result<Sale>.Failure(Errors.Validation("InvoiceNumber is required."));
        }

        if (storeId == Guid.Empty)
        {
            return Result<Sale>.Failure(Errors.Validation("StoreId is required."));
        }

        if (tillId == Guid.Empty)
        {
            return Result<Sale>.Failure(Errors.Validation("TillId is required."));
        }

        if (daySessionId == Guid.Empty)
        {
            return Result<Sale>.Failure(Errors.Validation("DaySessionId is required."));
        }

        if (customerId.HasValue && customerId.Value == Guid.Empty)
        {
            return Result<Sale>.Failure(Errors.Validation(
                "CustomerId must not be empty when given."));
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Result<Sale>.Failure(Errors.Validation("IdempotencyKey is required."));
        }

        return Result<Sale>.Success(new Sale(invoiceNumber.Trim(), storeId, tillId,
            daySessionId, customerId, offlineCreated, idempotencyKey.Trim()));
    }

    /// <summary>
    /// Re-derives the sale totals from its lines. Only a DRAFT sale's lines
    /// can change, so only a DRAFT sale can be re-derived.
    /// </summary>
    public void StampCashier(Guid cashierId, Guid? shiftId, bool isTraining)
    {
        CashierId = cashierId; ShiftId = shiftId; IsTraining = isTraining;
    }

    /// <summary>Hold/suspend (S-E5.4): distinct from DRAFT, excluded from
    /// X/Z, recallable cross-till with the recall code.</summary>
    public Result Hold(string reason, string recallCode, Guid heldBy,
        DateTimeOffset expiresAt)
    {
        if (Status != Draft)
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT sale can be held (current status: {Status})."));
        if (string.IsNullOrWhiteSpace(reason) || string.IsNullOrWhiteSpace(recallCode))
            return Result.Failure(Errors.Validation(
                "A hold needs a reason and a recall code."));
        Status = Held; HoldReason = reason.Trim();
        RecallCode = recallCode.Trim().ToUpperInvariant();
        HeldBy = heldBy; HeldAt = DateTimeOffset.UtcNow;
        HoldExpiresAt = expiresAt;
        return Result.Success();
    }

    public Result Recall(Guid? targetDaySessionId)
    {
        if (Status != Held)
            return Result.Failure(Errors.Validation(
                $"Only a HELD sale can be recalled (current status: {Status})."));
        Status = Draft;
        if (targetDaySessionId is { } session && session != Guid.Empty)
            DaySessionId = session;
        HoldReason = null; RecallCode = null; HeldAt = null; HeldBy = null;
        HoldExpiresAt = null;
        return Result.Success();
    }

    /// <summary>Server-allocated invoice identity at completion (S-E2.7):
    /// series + serial replace the draft placeholder; an abandoned draft
    /// burns no number.</summary>
    public void AssignInvoice(string series, long serial, string invoiceNumber)
    {
        InvoiceSeries = series; InvoiceSerial = serial;
        InvoiceNumber = invoiceNumber;
    }

    public int RecordReceiptPrint() => ++ReceiptPrintCount;

    /// <summary>
    /// Slice 10 Part B (S-E13.5) till customer linking. Pre-completion
    /// (DRAFT/HELD) the customer may be attached, changed or cleared back
    /// to walk-in (null) freely — no earn has posted yet. After completion
    /// (COMPLETED/RETURNED) only a walk-in sale may gain a customer, and
    /// only via the manager attach-after path (allowAfterCompletion): a
    /// completed sale never moves between customers and never detaches,
    /// because earn/redeem/udhaar legs already posted against the
    /// original customer. VOIDED sales never take a customer.
    /// </summary>
    public Result AttachCustomer(Guid? customerId, string? customerPhone,
        bool allowAfterCompletion)
    {
        if (customerId.HasValue && customerId.Value == Guid.Empty)
            return Result.Failure(Errors.Validation(
                "CustomerId must not be empty when given."));
        if (Status == Voided)
            return Result.Failure(Errors.Validation(
                "A VOIDED sale cannot take a customer."));
        if (Status is Completed or Returned)
        {
            if (!allowAfterCompletion)
                return Result.Failure(Errors.Validation(
                    "This sale is already completed — attaching a customer " +
                    "now needs the manager attach-after action " +
                    "(pos.customer.attach)."));
            if (CustomerId.HasValue)
                return Result.Failure(Errors.Validation(
                    "This completed sale already has a customer; it cannot " +
                    "be moved to another customer or detached."));
            if (!customerId.HasValue)
                return Result.Failure(Errors.Validation(
                    "Attach-after needs an identified customer (walk-in " +
                    "is already the state)."));
        }
        CustomerId = customerId;
        CustomerPhone = customerId.HasValue
            && !string.IsNullOrWhiteSpace(customerPhone)
            ? customerPhone.Trim() : null;
        CustomerAttachedAt = customerId.HasValue ? DateTimeOffset.UtcNow : null;
        return Result.Success();
    }

    public Result Recalculate(IReadOnlyList<SaleLine> lines)
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT sale's totals can be recalculated (current status: {Status})."));
        }

        Subtotal = lines.Sum(l => l.Qty * l.UnitPrice);
        DiscountTotal = lines.Sum(l => l.Discount);
        TaxTotal = lines.Sum(l => l.TaxAmount);
        GrandTotal = lines.Sum(l => l.LineTotal);
        return Result.Success();
    }

    /// <summary>Completes a DRAFT sale. The handler checks the line and payment rules first.</summary>
    public Result Complete()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT sale can be completed (current status: {Status})."));
        }

        Status = Completed;
        return Result.Success();
    }

    /// <summary>Voids a COMPLETED sale. The handler creates the Void record first.</summary>
    public Result Void()
    {
        if (Status != Completed)
        {
            return Result.Failure(Errors.Validation(
                $"Only a COMPLETED sale can be voided (current status: {Status})."));
        }

        Status = Voided;
        return Result.Success();
    }

    /// <summary>
    /// Marks a COMPLETED sale RETURNED (a return was received against it).
    /// Already RETURNED stays RETURNED — a second partial return is still a
    /// return against the same bill. DRAFT (nothing was sold) and VOIDED
    /// (the sale was reversed; its stock already came back through the void
    /// leg) cannot be returned — the consumer fails and nacks rather than
    /// resurrecting them.
    /// </summary>
    public Result MarkReturned()
    {
        if (Status == Returned)
        {
            return Result.Success();
        }

        if (Status != Completed)
        {
            return Result.Failure(Errors.Validation(
                $"Only a COMPLETED sale can be marked RETURNED (current status: {Status})."));
        }

        Status = Returned;
        return Result.Success();
    }

    /// <summary>
    /// Creates an ingested offline sale (S-E4.2/S-E4.3): already COMPLETED
    /// by the cashier on the device, bound to the enrolled device identity,
    /// with the server-assigned business date. DaySessionId may be null for
    /// a late sale whose day already closed — it must never silently
    /// rewrite the closed day/Z; a manager reposts it explicitly.
    /// </summary>
    public static Result<Sale> CreateIngested(string invoiceNumber, Guid storeId,
        Guid tillId, Guid? daySessionId, Guid? customerId, string idempotencyKey,
        Guid deviceId, Guid clientDocumentId, long deviceSequence,
        DateOnly businessDate, DateTimeOffset ingestedAt)
    {
        if (string.IsNullOrWhiteSpace(invoiceNumber))
            return Result<Sale>.Failure(Errors.Validation("InvoiceNumber is required."));
        if (storeId == Guid.Empty || tillId == Guid.Empty || deviceId == Guid.Empty
            || clientDocumentId == Guid.Empty)
            return Result<Sale>.Failure(Errors.Validation(
                "StoreId, TillId, DeviceId and ClientDocumentId are required."));
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            return Result<Sale>.Failure(Errors.Validation("IdempotencyKey is required."));
        return Result<Sale>.Success(new Sale(invoiceNumber.Trim(), storeId, tillId,
            daySessionId ?? Guid.Empty, customerId, offlineCreated: true,
            idempotencyKey.Trim())
        {
            DaySessionId = daySessionId,
            DeviceId = deviceId,
            ClientDocumentId = clientDocumentId,
            DeviceSequence = deviceSequence,
            BusinessDate = businessDate,
            SyncedAt = ingestedAt,
        });
    }

    /// <summary>Re-derives totals for an ingested sale before completion
    /// (the DRAFT-only Recalculate guard does not apply mid-ingestion).</summary>
    public void RecalculateIngested(IReadOnlyList<SaleLine> lines)
    {
        Subtotal = lines.Sum(l => l.Qty * l.UnitPrice);
        DiscountTotal = lines.Sum(l => l.Discount);
        TaxTotal = lines.Sum(l => l.TaxAmount);
        GrandTotal = lines.Sum(l => l.LineTotal);
    }

    /// <summary>Manager repost of a late offline sale into an open session
    /// (S-E4.3 executed resolution). Only an unattached sale can move.</summary>
    public Result AttachToSession(Guid daySessionId)
    {
        if (DaySessionId.HasValue)
            return Result.Failure(Errors.Validation(
                "This sale already belongs to a day session and cannot be reposted."));
        if (daySessionId == Guid.Empty)
            return Result.Failure(Errors.Validation("DaySessionId is required."));
        DaySessionId = daySessionId;
        return Result.Success();
    }

    /// <summary>
    /// Marks an offline-created sale as synced. Only an offline sale that has
    /// not been synced yet can be marked — an online sale has nothing to sync.
    /// </summary>
    public Result MarkSynced()
    {
        if (!OfflineCreated)
        {
            return Result.Failure(Errors.Validation(
                "Only an offline-created sale can be marked synced."));
        }

        if (SyncedAt.HasValue)
        {
            return Result.Failure(Errors.Validation("Sale has already been synced."));
        }

        SyncedAt = DateTimeOffset.UtcNow;
        return Result.Success();
    }
}
