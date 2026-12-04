using Anaya.Shared.Kernel;

namespace Anaya.Production.Domain;

/// <summary>
/// A supplier who makes goods on our behalf. A subcontractor must first exist
/// as a supplier (procurement.suppliers, plain uuid — no FK across services).
/// One row per (tenant, supplier): a supplier is either a subcontractor or not.
/// </summary>
public sealed class Subcontractor : IAuditable
{
    public const string Active = "ACTIVE";
    public const string Inactive = "INACTIVE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References procurement.suppliers; no FK across services.</summary>
    public Guid SupplierId { get; private set; }
    public string? Capability { get; private set; }
    public string Status { get; private set; } = Active;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Subcontractor()
    {
    }

    private Subcontractor(Guid supplierId, string? capability)
    {
        Id = Guid.NewGuid();
        SupplierId = supplierId;
        Capability = capability;
    }

    public static Result<Subcontractor> Create(Guid supplierId, string? capability)
    {
        if (supplierId == Guid.Empty)
        {
            return Result<Subcontractor>.Failure(Errors.Validation("SupplierId is required."));
        }

        return Result<Subcontractor>.Success(new Subcontractor(supplierId,
            string.IsNullOrWhiteSpace(capability) ? null : capability.Trim()));
    }

    public Result Activate()
    {
        if (Status == Active)
        {
            return Result.Failure(Errors.Validation("Subcontractor is already ACTIVE."));
        }

        Status = Active;
        return Result.Success();
    }

    public Result Deactivate()
    {
        if (Status == Inactive)
        {
            return Result.Failure(Errors.Validation("Subcontractor is already INACTIVE."));
        }

        Status = Inactive;
        return Result.Success();
    }
}
