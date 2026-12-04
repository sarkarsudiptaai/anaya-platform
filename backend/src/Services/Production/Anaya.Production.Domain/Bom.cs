using Anaya.Shared.Kernel;

namespace Anaya.Production.Domain;

/// <summary>
/// Bill of materials for a finished product, versioned: a new bill version is a
/// NEW row (same FG SKU, higher version), never an edit of the old row.
/// IMPORTANT: the `version` column IS the bill version (see sql/05_production.sql
/// — "there is no separate row version column"). This entity deliberately does
/// NOT implement IAuditable: the DbContext stamps IAuditable.Version = 1 on
/// insert and increments it on every update, which would corrupt the bill
/// version (creating version 2 would be stamped back to 1; activating would
/// bump it). The DbContext must configure Bom explicitly — same columns, tenant
/// filter and key, but WITHOUT ConfigureAuditable — and stamp UpdatedAt only,
/// never touch Version. Only one ACTIVE BOM per FG SKU (enforced in the handler).
/// </summary>
public sealed class Bom : IHasTenant, IHasCreatedAt
{
    public const string Draft = "DRAFT";
    public const string Active = "ACTIVE";
    public const string Archived = "ARCHIVED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid FgSkuId { get; private set; }
    /// <summary>Bill version (1, 2, 3…). Business meaning — never auto-incremented.</summary>
    public int Version { get; private set; }
    public string Status { get; private set; } = Draft;
    public DateOnly? EffectiveFrom { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }

    // EF Core.
    private Bom()
    {
    }

    private Bom(Guid fgSkuId, int version, DateOnly? effectiveFrom)
    {
        Id = Guid.NewGuid();
        FgSkuId = fgSkuId;
        Version = version;
        EffectiveFrom = effectiveFrom;
    }

    public static Result<Bom> Create(Guid fgSkuId, int version, DateOnly? effectiveFrom)
    {
        if (fgSkuId == Guid.Empty)
        {
            return Result<Bom>.Failure(Errors.Validation("FgSkuId is required."));
        }

        if (version < 1)
        {
            return Result<Bom>.Failure(Errors.Validation("Version must be at least 1."));
        }

        return Result<Bom>.Success(new Bom(fgSkuId, version, effectiveFrom));
    }

    public Result Activate()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation($"Only a DRAFT BOM can be activated (current status: {Status})."));
        }

        Status = Active;
        return Result.Success();
    }

    public Result Archive()
    {
        if (Status != Active)
        {
            return Result.Failure(Errors.Validation($"Only an ACTIVE BOM can be archived (current status: {Status})."));
        }

        Status = Archived;
        return Result.Success();
    }
}
