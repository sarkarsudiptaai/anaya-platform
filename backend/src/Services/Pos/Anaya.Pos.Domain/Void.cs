using Anaya.Shared.Kernel;

namespace Anaya.Pos.Domain;

/// <summary>
/// Record of a voided sale — a voided sale is recorded, never deleted.
/// A02 void/discount abuse: a void needs approval, and a person cannot
/// approve their own void (ApprovedBy must differ from VoidedBy). The void
/// row and the sale's move to VOIDED commit in one transaction.
/// </summary>
public sealed class Void : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SaleId { get; private set; }
    public string ReasonCode { get; private set; } = string.Empty;
    public Guid VoidedBy { get; private set; }
    public Guid ApprovedBy { get; private set; }
    public DateTimeOffset VoidedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Void()
    {
    }

    private Void(Guid saleId, string reasonCode, Guid voidedBy, Guid approvedBy)
    {
        Id = Guid.NewGuid();
        SaleId = saleId;
        ReasonCode = reasonCode;
        VoidedBy = voidedBy;
        ApprovedBy = approvedBy;
        VoidedAt = DateTimeOffset.UtcNow;
    }

    public static Result<Void> Create(Guid saleId, string reasonCode, Guid voidedBy,
        Guid approvedBy)
    {
        if (saleId == Guid.Empty)
        {
            return Result<Void>.Failure(Errors.Validation("SaleId is required."));
        }

        if (string.IsNullOrWhiteSpace(reasonCode))
        {
            return Result<Void>.Failure(Errors.Validation("ReasonCode is required."));
        }

        if (voidedBy == Guid.Empty)
        {
            return Result<Void>.Failure(Errors.Validation("VoidedBy is required."));
        }

        if (approvedBy == Guid.Empty)
        {
            return Result<Void>.Failure(Errors.Validation("ApprovedBy is required."));
        }

        if (approvedBy == voidedBy)
        {
            return Result<Void>.Failure(Errors.Validation(
                "ApprovedBy must differ from VoidedBy: a person cannot approve their own void."));
        }

        return Result<Void>.Success(new Void(saleId, reasonCode.Trim(), voidedBy, approvedBy));
    }
}
