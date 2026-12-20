using Anaya.Shared.Kernel;

namespace Anaya.Catalog.Domain;

/// <summary>A tax rate set with the dates it applies from and to.</summary>
public sealed class TaxSlab : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public decimal? CgstRate { get; private set; }
    public decimal? SgstRate { get; private set; }
    public decimal? IgstRate { get; private set; }
    public DateOnly? EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private TaxSlab()
    {
    }

    private TaxSlab(string code, decimal? cgstRate, decimal? sgstRate, decimal? igstRate,
        DateOnly? effectiveFrom, DateOnly? effectiveTo)
    {
        Id = Guid.NewGuid();
        Code = code;
        CgstRate = cgstRate;
        SgstRate = sgstRate;
        IgstRate = igstRate;
        EffectiveFrom = effectiveFrom;
        EffectiveTo = effectiveTo;
    }

    public static Result<TaxSlab> Create(string code, decimal? cgstRate, decimal? sgstRate, decimal? igstRate,
        DateOnly? effectiveFrom, DateOnly? effectiveTo)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<TaxSlab>.Failure(Errors.Validation("Tax slab code is required."));
        }

        if (cgstRate is < 0 || sgstRate is < 0 || igstRate is < 0)
        {
            return Result<TaxSlab>.Failure(Errors.Validation("Tax rates cannot be negative."));
        }

        if (effectiveFrom.HasValue && effectiveTo.HasValue && effectiveTo < effectiveFrom)
        {
            return Result<TaxSlab>.Failure(Errors.Validation("EffectiveTo cannot be before EffectiveFrom."));
        }

        return Result<TaxSlab>.Success(new TaxSlab(code.Trim(), cgstRate, sgstRate, igstRate, effectiveFrom, effectiveTo));
    }

    /// <summary>Slice 11 (S-E9.18): rate update + end-dating, no longer create-only.
    /// Callers preview impact (affected SKUs) before applying a future rate.</summary>
    public Result UpdateRates(decimal? cgstRate, decimal? sgstRate, decimal? igstRate)
    {
        if (cgstRate is < 0 || sgstRate is < 0 || igstRate is < 0)
            return Result.Failure(Errors.Validation("Tax rates cannot be negative."));
        CgstRate = cgstRate; SgstRate = sgstRate; IgstRate = igstRate;
        return Result.Success();
    }

    public Result EndDate(DateOnly effectiveTo)
    {
        if (EffectiveFrom.HasValue && effectiveTo < EffectiveFrom)
            return Result.Failure(Errors.Validation("EffectiveTo cannot be before EffectiveFrom."));
        EffectiveTo = effectiveTo;
        return Result.Success();
    }

    public bool EffectiveOn(DateOnly date) =>
        (EffectiveFrom is null || EffectiveFrom <= date) && (EffectiveTo is null || EffectiveTo >= date);
}
