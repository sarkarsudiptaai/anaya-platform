using Anaya.Shared.Kernel;

namespace Anaya.Warehouse.Domain;

/// <summary>
/// Stock transfer between stores: the document tracking a physical move of
/// stock from one store to another. Lifecycle: DRAFT → IN_TRANSIT → RECEIVED,
/// CANCELLED from DRAFT only — once a transfer is in transit it must be
/// received (even short), not cancelled; the record is the audit trail of
/// what left and what arrived. The transfer number is globally unique per the
/// DDL (not per tenant). A repeated IdempotencyKey returns the original
/// transfer instead of creating a second one.
///
/// This service owns the transfer document, NOT the stock movement: Inventory
/// owns quantities. Dispatch and receipt here record the physical handover
/// and emit the lines (sent quantities on dispatch, received quantities on
/// receipt — integration pass §8 L12/L13) so Inventory posts the stock out
/// of the source store and into the destination; they do not post ledger
/// rows themselves. Inventory's manual TransferStock API is no longer this
/// document's quantity leg — using both would double-post. Receiving records
/// per-line quantities received — a short receipt (less than sent) is
/// allowed and recorded as-is; the shortfall is an Exceptions-service
/// concern, not a failure here, and stays in neither store's stock until
/// resolved.
/// </summary>
public sealed class StockTransfer : IAuditable
{
    public const string Draft = "DRAFT";
    public const string InTransit = "IN_TRANSIT";
    public const string Received = "RECEIVED";
    public const string Cancelled = "CANCELLED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string TransferNumber { get; private set; } = string.Empty;
    /// <summary>References identity.stores; no FK across services.</summary>
    public Guid FromStoreId { get; private set; }
    /// <summary>References identity.stores; no FK across services.</summary>
    public Guid ToStoreId { get; private set; }
    public string Status { get; private set; } = Draft;
    public string? IdempotencyKey { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private StockTransfer()
    {
    }

    private StockTransfer(string transferNumber, Guid fromStoreId, Guid toStoreId,
        string? idempotencyKey)
    {
        Id = Guid.NewGuid();
        TransferNumber = transferNumber;
        FromStoreId = fromStoreId;
        ToStoreId = toStoreId;
        IdempotencyKey = idempotencyKey;
    }

    public static Result<StockTransfer> Create(string transferNumber, Guid fromStoreId,
        Guid toStoreId, string? idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(transferNumber))
        {
            return Result<StockTransfer>.Failure(Errors.Validation("TransferNumber is required."));
        }

        if (fromStoreId == Guid.Empty)
        {
            return Result<StockTransfer>.Failure(Errors.Validation("FromStoreId is required."));
        }

        if (toStoreId == Guid.Empty)
        {
            return Result<StockTransfer>.Failure(Errors.Validation("ToStoreId is required."));
        }

        if (toStoreId == fromStoreId)
        {
            return Result<StockTransfer>.Failure(Errors.Validation(
                "ToStoreId must differ from FromStoreId."));
        }

        return Result<StockTransfer>.Success(new StockTransfer(transferNumber.Trim(), fromStoreId,
            toStoreId, string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim()));
    }

    public Result Dispatch()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT transfer can be dispatched (current status: {Status})."));
        }

        Status = InTransit;
        return Result.Success();
    }

    public Result Receive()
    {
        if (Status != InTransit)
        {
            return Result.Failure(Errors.Validation(
                $"Only an IN_TRANSIT transfer can be received (current status: {Status})."));
        }

        Status = Received;
        return Result.Success();
    }

    public Result Cancel()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT transfer can be cancelled (current status: {Status})."));
        }

        Status = Cancelled;
        return Result.Success();
    }
}
