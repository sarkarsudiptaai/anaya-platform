using Anaya.Shared.Kernel;

namespace Anaya.Procurement.Domain;

/// <summary>
/// The result of matching a purchase order, a posted goods receipt and a
/// supplier invoice. A mismatch blocks payment until a person resolves it:
/// resolution records who decided, it never rewrites the variance.
/// </summary>
public sealed class ThreeWayMatch : IAuditable
{
    public const string Matched = "MATCHED";
    public const string Mismatch = "MISMATCH";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid PoId { get; private set; }
    public Guid GrnId { get; private set; }
    public Guid InvoiceId { get; private set; }
    public string Status { get; private set; } = Matched;
    /// <summary>Invoice amount minus the expected amount (accepted quantities × PO unit costs). Zero means matched.</summary>
    public decimal VarianceAmount { get; private set; }
    public Guid? ResolvedBy { get; private set; }
    /// <summary>Slice 12: matched automatically within configured tolerance
    /// (variance kept on the record, not rewritten to zero).</summary>
    public bool AutoMatched { get; private set; }
    public decimal? ToleranceApplied { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    public bool IsResolved => ResolvedBy is not null;

    // EF Core.
    private ThreeWayMatch()
    {
    }

    private ThreeWayMatch(Guid poId, Guid grnId, Guid invoiceId, decimal varianceAmount)
    {
        Id = Guid.NewGuid();
        PoId = poId;
        GrnId = grnId;
        InvoiceId = invoiceId;
        VarianceAmount = varianceAmount;
        Status = varianceAmount == 0 ? Matched : Mismatch;
    }

    public static Result<ThreeWayMatch> Create(Guid poId, Guid grnId, Guid invoiceId,
        decimal varianceAmount, bool withinTolerance = false, decimal? toleranceApplied = null)
    {
        if (poId == Guid.Empty)
        {
            return Result<ThreeWayMatch>.Failure(Errors.Validation("PoId is required."));
        }

        if (grnId == Guid.Empty)
        {
            return Result<ThreeWayMatch>.Failure(Errors.Validation("GrnId is required."));
        }

        if (invoiceId == Guid.Empty)
        {
            return Result<ThreeWayMatch>.Failure(Errors.Validation("InvoiceId is required."));
        }

        var match = new ThreeWayMatch(poId, grnId, invoiceId, varianceAmount);
        if (withinTolerance && varianceAmount != 0)
        {
            match.Status = Matched;
            match.AutoMatched = true;
            match.ToleranceApplied = toleranceApplied;
        }
        return Result<ThreeWayMatch>.Success(match);
    }

    /// <summary>A person accepts the variance (for example a rounding or freight difference). The record keeps the mismatch status; resolution only unblocks approval.</summary>
    public Result Resolve(Guid resolvedBy)
    {
        if (Status != Mismatch)
        {
            return Result.Failure(Errors.Validation("Only a MISMATCH can be resolved."));
        }

        if (IsResolved)
        {
            return Result.Failure(Errors.Validation("This mismatch has already been resolved."));
        }

        if (resolvedBy == Guid.Empty)
        {
            return Result.Failure(Errors.Validation("ResolvedBy is required."));
        }

        ResolvedBy = resolvedBy;
        return Result.Success();
    }
}
