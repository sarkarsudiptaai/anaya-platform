using Anaya.Shared.Kernel;

namespace Anaya.Returns.Domain;

/// <summary>
/// One SKU on a return. The condition is the condition recorded at receipt
/// and re-assessed at inspection; the restocked/disposed quantities are
/// written by the inspector — nothing is restocked before inspection, and a
/// line is fully accounted when restocked + disposed equals returned.
/// <see cref="ReturnedValue"/> is the price snapshot of the returned goods
/// on this line, taken from the source sale/order at receipt and stored
/// once (adopted decision D-A9, 2026-12-19): the refund cap is enforced
/// against the sum of the lines' stored values, cumulatively across
/// non-FAILED refunds, instead of a value the refund caller declares. It
/// is the line total for QtyReturned (tax-inclusive as charged), never
/// re-priced afterwards; zero means no value was recorded, and a return
/// whose lines total zero cannot be refunded at all.
/// </summary>
public sealed class ReturnLine : IAuditable
{
    public const string Good = "GOOD";
    public const string Damaged = "DAMAGED";
    public const string Expired = "EXPIRED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References returns; in-service FK.</summary>
    public Guid ReturnId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    public decimal QtyReturned { get; private set; }
    public decimal QtyRestocked { get; private set; }
    public decimal QtyDisposed { get; private set; }
    /// <summary>Stored price snapshot for this line's returned goods (line total).</summary>
    public decimal ReturnedValue { get; private set; }
    /// <summary>Slice 12 tax snapshot from the source document at receipt
    /// (tax included in ReturnedValue, split as charged). Refund tax reversal
    /// is computed from this snapshot, pro-rated — never caller-declared.</summary>
    public decimal TaxAmount { get; private set; }
    public decimal CgstAmount { get; private set; }
    public decimal SgstAmount { get; private set; }
    public decimal IgstAmount { get; private set; }
    public decimal CessAmount { get; private set; }
    public string Condition { get; private set; } = Good;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private ReturnLine()
    {
    }

    private ReturnLine(Guid returnId, Guid skuId, decimal qtyReturned, string condition,
        decimal returnedValue, decimal taxAmount, decimal cgst, decimal sgst,
        decimal igst, decimal cess)
    {
        Id = Guid.NewGuid();
        ReturnId = returnId;
        SkuId = skuId;
        QtyReturned = qtyReturned;
        Condition = condition;
        ReturnedValue = returnedValue;
        TaxAmount = taxAmount; CgstAmount = cgst; SgstAmount = sgst;
        IgstAmount = igst; CessAmount = cess;
    }

    public static Result<ReturnLine> Create(Guid returnId, Guid skuId, decimal qtyReturned,
        string condition, decimal returnedValue = 0m, decimal taxAmount = 0m,
        decimal cgstAmount = 0m, decimal sgstAmount = 0m, decimal igstAmount = 0m,
        decimal cessAmount = 0m)
    {
        if (returnId == Guid.Empty)
        {
            return Result<ReturnLine>.Failure(Errors.Validation("ReturnId is required."));
        }

        if (skuId == Guid.Empty)
        {
            return Result<ReturnLine>.Failure(Errors.Validation("SkuId is required."));
        }

        if (qtyReturned <= 0)
        {
            return Result<ReturnLine>.Failure(Errors.Validation(
                "QtyReturned must be greater than zero."));
        }

        if (condition is not (Good or Damaged or Expired))
        {
            return Result<ReturnLine>.Failure(Errors.Validation(
                "Condition must be GOOD, DAMAGED or EXPIRED."));
        }

        if (returnedValue < 0)
        {
            return Result<ReturnLine>.Failure(Errors.Validation(
                "ReturnedValue cannot be negative."));
        }

        if (taxAmount < 0 || cgstAmount < 0 || sgstAmount < 0 || igstAmount < 0 || cessAmount < 0)
            return Result<ReturnLine>.Failure(Errors.Validation("Tax snapshot amounts cannot be negative."));
        if (taxAmount > returnedValue && returnedValue > 0)
            return Result<ReturnLine>.Failure(Errors.Validation(
                "Tax snapshot cannot exceed the returned value it was charged in."));
        return Result<ReturnLine>.Success(new ReturnLine(returnId, skuId, qtyReturned,
            condition, returnedValue, taxAmount, cgstAmount, sgstAmount, igstAmount, cessAmount));
    }

    /// <summary>
    /// Records the inspector's decision for this line. Restocked + disposed
    /// can never exceed what was returned; the remainder is still in
    /// quarantine until it is accounted for.
    /// </summary>
    public Result UpdateInspection(string condition, decimal qtyRestocked, decimal qtyDisposed)
    {
        if (condition is not (Good or Damaged or Expired))
        {
            return Result.Failure(Errors.Validation(
                "Condition must be GOOD, DAMAGED or EXPIRED."));
        }

        if (qtyRestocked < 0)
        {
            return Result.Failure(Errors.Validation("QtyRestocked cannot be negative."));
        }

        if (qtyDisposed < 0)
        {
            return Result.Failure(Errors.Validation("QtyDisposed cannot be negative."));
        }

        if (qtyRestocked + qtyDisposed > QtyReturned)
        {
            return Result.Failure(Errors.Validation(
                $"QtyRestocked ({qtyRestocked}) + QtyDisposed ({qtyDisposed}) cannot exceed " +
                $"QtyReturned ({QtyReturned})."));
        }

        Condition = condition;
        QtyRestocked = qtyRestocked;
        QtyDisposed = qtyDisposed;
        return Result.Success();
    }
}
