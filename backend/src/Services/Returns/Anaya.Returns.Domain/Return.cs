using Anaya.Shared.Kernel;

namespace Anaya.Returns.Domain;

/// <summary>
/// One return document, from receipt through inspection to restock, exchange,
/// refund or disposal (states R-0–R-11, R3). Lifecycle: RECEIVED →
/// UNDER_INSPECTION → one outcome (RESTOCKED, EXCHANGED, REFUNDED or
/// DISPOSED) → CLOSED. The outcome is single by design — the DDL carries one
/// status column, so a return that is partly restocked and partly disposed
/// closes as RESTOCKED with the disposed quantities recorded on its lines
/// (and carried in the ReturnRestocked event). A refund or exchange is created
/// only while UNDER_INSPECTION, and once an outcome is recorded the return
/// cannot take another — a return whose goods were restocked cannot later be
/// refunded through this service; the money side of a restocked return is a
/// Finance matter, not a second outcome here. Returned goods
/// sit in quarantine until inspected — a return is never restocked on receipt
/// alone, and this service never moves stock itself: Inventory posts the
/// stock back when it receives the outcome events. POS marks the original
/// sale RETURNED when it receives ReturnReceived (a later integration step,
/// not this service). There is no delete for returns — a return is a
/// financial document, and blocking/reversal goes through a new return.
/// </summary>
public sealed class Return : IAuditable
{
    public const string Received = "RECEIVED";
    public const string UnderInspection = "UNDER_INSPECTION";
    public const string Restocked = "RESTOCKED";
    public const string Exchanged = "EXCHANGED";
    public const string Refunded = "REFUNDED";
    public const string Disposed = "DISPOSED";
    public const string Closed = "CLOSED";
    // Slice A: cancelled before any outcome (no stock/money moved).
    public const string Cancelled = "CANCELLED";

    public const string SourcePosSale = "POS_SALE";
    public const string SourceOrder = "ORDER";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string ReturnNumber { get; private set; } = string.Empty;
    /// <summary>POS_SALE or ORDER — which document the goods came back from.</summary>
    public string SourceType { get; private set; } = string.Empty;
    /// <summary>References pos.sales or orders.orders; no FK across services.</summary>
    public Guid SourceId { get; private set; }
    /// <summary>
    /// The receiving store (references identity.stores; no FK across
    /// services). Required at receipt since 2026-12-19; nullable only so
    /// pre-rule rows still load.
    /// </summary>
    public Guid? StoreId { get; private set; }
    /// <summary>References customer.customers; no FK across services.</summary>
    public Guid? CustomerId { get; private set; }
    /// <summary>Slice 10 Part B: normalised phone captured at receipt
    /// (D-3 identity) when the customer is identified by phone.</summary>
    public string? CustomerPhone { get; private set; }
    public string Status { get; private set; } = Received;
    /// <summary>Return reason code (M01 ORG-12–14: the reason-code set is still to confirm).</summary>
    public string ReasonCode { get; private set; } = string.Empty;
    public DateOnly ReturnDate { get; private set; }
    public string IdempotencyKey { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Return()
    {
    }

    private Return(string returnNumber, string sourceType, Guid sourceId, Guid? storeId,
        Guid? customerId, string reasonCode, DateOnly returnDate, string idempotencyKey,
        string? customerPhone = null)
    {
        Id = Guid.NewGuid();
        ReturnNumber = returnNumber;
        SourceType = sourceType;
        SourceId = sourceId;
        StoreId = storeId;
        CustomerId = customerId;
        CustomerPhone = string.IsNullOrWhiteSpace(customerPhone)
            ? null : customerPhone.Trim();
        ReasonCode = reasonCode;
        ReturnDate = returnDate;
        IdempotencyKey = idempotencyKey;
    }

    public static Result<Return> Create(string returnNumber, string sourceType, Guid sourceId,
        Guid? storeId, Guid? customerId, string reasonCode, DateOnly returnDate,
        string idempotencyKey, string? customerPhone = null)
    {
        if (string.IsNullOrWhiteSpace(returnNumber))
        {
            return Result<Return>.Failure(Errors.Validation("ReturnNumber is required."));
        }

        if (sourceType is not (SourcePosSale or SourceOrder))
        {
            return Result<Return>.Failure(Errors.Validation(
                "SourceType must be POS_SALE or ORDER."));
        }

        if (sourceId == Guid.Empty)
        {
            return Result<Return>.Failure(Errors.Validation("SourceId is required."));
        }

        if (!storeId.HasValue || storeId.Value == Guid.Empty)
        {
            return Result<Return>.Failure(Errors.Validation(
                "StoreId is required: a return is received into exactly one store."));
        }

        if (customerId.HasValue && customerId.Value == Guid.Empty)
        {
            return Result<Return>.Failure(Errors.Validation(
                "CustomerId must not be empty when given."));
        }

        if (string.IsNullOrWhiteSpace(reasonCode))
        {
            return Result<Return>.Failure(Errors.Validation("ReasonCode is required."));
        }

        if (returnDate == default)
        {
            return Result<Return>.Failure(Errors.Validation("ReturnDate is required."));
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Result<Return>.Failure(Errors.Validation("IdempotencyKey is required."));
        }

        return Result<Return>.Success(new Return(returnNumber.Trim(), sourceType, sourceId,
            storeId, customerId, reasonCode.Trim(), returnDate, idempotencyKey.Trim(),
            customerPhone));
    }

    /// <summary>Moves a RECEIVED return into inspection.</summary>
    public Result StartInspection()
    {
        if (Status != Received)
        {
            return Result.Failure(Errors.Validation(
                $"Only a RECEIVED return can move to inspection (current status: {Status})."));
        }

        Status = UnderInspection;
        return Result.Success();
    }

    /// <summary>
    /// Records the restock outcome. The handler checks the preconditions
    /// first (a RESTOCK inspection exists, every line is fully accounted,
    /// something was actually restocked, no refund outstanding); this method
    /// only moves the state.
    /// </summary>
    public Result MarkRestocked()
    {
        if (Status != UnderInspection)
        {
            return Result.Failure(Errors.Validation(
                $"Only an UNDER_INSPECTION return can be marked restocked " +
                $"(current status: {Status})."));
        }

        Status = Restocked;
        return Result.Success();
    }

    /// <summary>
    /// Records the disposal outcome. The handler checks the preconditions
    /// first (a DISPOSE inspection exists, every line is fully accounted,
    /// nothing was restocked, something was disposed, no refund outstanding);
    /// this method only moves the state.
    /// </summary>
    public Result MarkDisposed()
    {
        if (Status != UnderInspection)
        {
            return Result.Failure(Errors.Validation(
                $"Only an UNDER_INSPECTION return can be marked disposed " +
                $"(current status: {Status})."));
        }

        Status = Disposed;
        return Result.Success();
    }

    /// <summary>
    /// Records the exchange outcome. The handler creates the exchange row
    /// first (return must be UNDER_INSPECTION with an inspection recorded);
    /// this method only moves the state.
    /// </summary>
    public Result MarkExchanged()
    {
        if (Status != UnderInspection)
        {
            return Result.Failure(Errors.Validation(
                $"Only an UNDER_INSPECTION return can be marked exchanged " +
                $"(current status: {Status})."));
        }

        Status = Exchanged;
        return Result.Success();
    }

    /// <summary>
    /// Records the refund outcome. The handler processes the refund first
    /// (return must be UNDER_INSPECTION); this method only moves the state.
    /// </summary>
    public Result MarkRefunded()
    {
        if (Status != UnderInspection)
        {
            return Result.Failure(Errors.Validation(
                $"Only an UNDER_INSPECTION return can be marked refunded " +
                $"(current status: {Status})."));
        }

        Status = Refunded;
        return Result.Success();
    }

    /// <summary>Slice A: cancels a return that has not reached an outcome
    /// (RECEIVED/UNDER_INSPECTION only). Once restocked/exchanged/refunded/
    /// disposed, reversal is a new document, never a cancel. Goods in
    /// quarantine are released by Inventory on the ReturnCancelled event.</summary>
    public Result Cancel()
    {
        if (Status is not (Received or UnderInspection))
            return Result.Failure(Errors.Validation(
                $"Only a RECEIVED or UNDER_INSPECTION return can be cancelled " +
                $"(current status: {Status})."));
        Status = Cancelled;
        return Result.Success();
    }

    /// <summary>Closes a return that has reached one of its four outcomes.</summary>
    public Result Close()
    {
        if (Status is not (Restocked or Exchanged or Refunded or Disposed))
        {
            return Result.Failure(Errors.Validation(
                $"Only a RESTOCKED, EXCHANGED, REFUNDED or DISPOSED return can be closed " +
                $"(current status: {Status})."));
        }

        Status = Closed;
        return Result.Success();
    }
}
