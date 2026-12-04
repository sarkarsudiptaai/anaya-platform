using Anaya.Shared.Kernel;

namespace Anaya.GST.Domain;

/// <summary>
/// One reconciliation run for a period: BANK, GST or STOCK. A run is a
/// recorded decision, not a computed proof — the DDL gives it no line
/// items and no matching rule, so no matching algorithm is invented here:
/// the operator records the outcome. OPEN → MATCHED (no difference) or
/// OPEN → DIFFERENCE (a difference amount is recorded) → MATCHED (a
/// person resolves it, recorded in ResolvedBy). The difference amount is
/// zero while OPEN or MATCHED.
/// </summary>
public sealed class Reconciliation : IAuditable
{
    public const string Bank = "BANK";
    public const string Gst = "GST";
    public const string Stock = "STOCK";

    public const string Open = "OPEN";
    public const string Matched = "MATCHED";
    public const string Difference = "DIFFERENCE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string ReconType { get; private set; } = string.Empty;
    public string Period { get; private set; } = string.Empty;
    public string Status { get; private set; } = Open;
    public decimal DifferenceAmount { get; private set; }
    public Guid? ResolvedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Reconciliation()
    {
    }

    private Reconciliation(string reconType, string period)
    {
        Id = Guid.NewGuid();
        ReconType = reconType;
        Period = period;
    }

    public static Result<Reconciliation> Create(string reconType, string period)
    {
        if (reconType is not Bank and not Gst and not Stock)
        {
            return Result<Reconciliation>.Failure(Errors.Validation(
                "ReconType must be BANK, GST or STOCK."));
        }

        if (string.IsNullOrWhiteSpace(period))
        {
            return Result<Reconciliation>.Failure(Errors.Validation("Period is required."));
        }

        return Result<Reconciliation>.Success(new Reconciliation(reconType, period.Trim()));
    }

    /// <summary>Records a clean run: no difference.</summary>
    public Result MarkMatched()
    {
        if (Status != Open)
        {
            return Result.Failure(Errors.Validation(
                "Only an OPEN reconciliation can be marked matched."));
        }

        Status = Matched;
        DifferenceAmount = 0;
        return Result.Success();
    }

    /// <summary>Records a run with a difference. A zero difference is a match, not a difference.</summary>
    public Result MarkDifference(decimal differenceAmount)
    {
        if (Status != Open)
        {
            return Result.Failure(Errors.Validation(
                "Only an OPEN reconciliation can be marked as having a difference."));
        }

        if (differenceAmount == 0)
        {
            return Result.Failure(Errors.Validation(
                "DifferenceAmount must not be zero — a zero difference is a match."));
        }

        Status = Difference;
        DifferenceAmount = differenceAmount;
        return Result.Success();
    }

    /// <summary>Resolves a run that had a difference. A person decides — recorded in ResolvedBy.</summary>
    public Result Resolve(Guid resolvedBy)
    {
        if (Status != Difference)
        {
            return Result.Failure(Errors.Validation(
                "Only a reconciliation with a DIFFERENCE can be resolved."));
        }

        if (resolvedBy == Guid.Empty)
        {
            return Result.Failure(Errors.Validation("ResolvedBy is required."));
        }

        Status = Matched;
        DifferenceAmount = 0;
        ResolvedBy = resolvedBy;
        return Result.Success();
    }
}
