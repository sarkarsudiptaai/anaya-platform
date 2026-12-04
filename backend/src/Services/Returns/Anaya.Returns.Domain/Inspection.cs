using Anaya.Shared.Kernel;

namespace Anaya.Returns.Domain;

/// <summary>
/// The inspection decision on returned goods: restock, refurbish or dispose.
/// No restock happens without an inspection row. An inspection belongs to the
/// return as a whole (the DDL carries no line reference) — one inspection per
/// decision, and a return may carry several (for example a RESTOCK for the
/// saleable items and a DISPOSE for the damaged ones). REFURBISH sends the
/// goods for refurbishment and does not by itself move the return: the goods
/// come back and are inspected again (RESTOCK or DISPOSE) before the return
/// takes its outcome. Inspections are audit records — never updated or
/// deleted.
/// </summary>
public sealed class Inspection : IAuditable
{
    public const string Restock = "RESTOCK";
    public const string Refurbish = "REFURBISH";
    public const string Dispose = "DISPOSE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References returns; in-service FK.</summary>
    public Guid ReturnId { get; private set; }
    /// <summary>The person who inspected the goods (identity.users id).</summary>
    public Guid Inspector { get; private set; }
    public string Result { get; private set; } = Restock;
    public string? Remarks { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Inspection()
    {
    }

    private Inspection(Guid returnId, Guid inspector, string result, string? remarks)
    {
        Id = Guid.NewGuid();
        ReturnId = returnId;
        Inspector = inspector;
        Result = result;
        Remarks = remarks;
    }

    public static Result<Inspection> Create(Guid returnId, Guid inspector, string result,
        string? remarks)
    {
        if (returnId == Guid.Empty)
        {
            return Result<Inspection>.Failure(Errors.Validation("ReturnId is required."));
        }

        if (inspector == Guid.Empty)
        {
            return Result<Inspection>.Failure(Errors.Validation("Inspector is required."));
        }

        if (result is not (Restock or Refurbish or Dispose))
        {
            return Result<Inspection>.Failure(Errors.Validation(
                "Result must be RESTOCK, REFURBISH or DISPOSE."));
        }

        return Result<Inspection>.Success(new Inspection(returnId, inspector, result, remarks));
    }
}
