using Anaya.Shared.Kernel;

namespace Anaya.Production.Domain;

/// <summary>
/// A quality-check result against a work order, goods receipt or other document.
/// The reference is a plain (type, id) pair, not a foreign key — QC can inspect
/// documents this service does not own. A production receipt requires a PASS
/// inspection with reference type WORK_ORDER on its work order.
/// </summary>
public sealed class QcInspection : IAuditable
{
    public const string Pass = "PASS";
    public const string Fail = "FAIL";
    public const string Hold = "HOLD";

    /// <summary>Reference type of a work order.</summary>
    public const string WorkOrderReference = "WORK_ORDER";
    /// <summary>Reference type of a procurement goods receipt.</summary>
    public const string GoodsReceiptReference = "GOODS_RECEIPT";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string ReferenceType { get; private set; } = string.Empty;
    public Guid ReferenceId { get; private set; }
    public Guid? Inspector { get; private set; }
    public string Result { get; private set; } = string.Empty;
    public string? Remarks { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private QcInspection()
    {
    }

    private QcInspection(string referenceType, Guid referenceId, Guid? inspector,
        string result, string? remarks)
    {
        Id = Guid.NewGuid();
        ReferenceType = referenceType;
        ReferenceId = referenceId;
        Inspector = inspector;
        Result = result;
        Remarks = remarks;
    }

    public static Result<QcInspection> Create(string referenceType, Guid referenceId,
        Guid? inspector, string result, string? remarks)
    {
        if (string.IsNullOrWhiteSpace(referenceType))
        {
            return Result<QcInspection>.Failure(Errors.Validation("ReferenceType is required."));
        }

        if (referenceId == Guid.Empty)
        {
            return Result<QcInspection>.Failure(Errors.Validation("ReferenceId is required."));
        }

        if (result is not (Pass or Fail or Hold))
        {
            return Result<QcInspection>.Failure(Errors.Validation("Result must be PASS, FAIL or HOLD."));
        }

        return Result<QcInspection>.Success(new QcInspection(referenceType.Trim().ToUpperInvariant(),
            referenceId, inspector, result,
            string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim()));
    }
}
