using Anaya.Shared.Kernel;

namespace Anaya.Procurement.Domain;

// Slice 12 (S-E10.14): supplier terms masters beyond the contact JSON —
// price terms per SKU, lead time/MOQ/rating on the supplier, and a
// configurable 3-way match tolerance. Portal/EDI stays a placeholder
// contract (no vendor named); terms feed PO price suggestion + planning
// lead time through the API.

/// <summary>One supplier price term for a SKU (price list line).</summary>
public sealed class SupplierPriceTerm : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SupplierId { get; private set; }
    public Guid SkuId { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal? Moq { get; private set; }
    public int? LeadTimeDays { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private SupplierPriceTerm() { }
    public static Result<SupplierPriceTerm> Create(Guid supplierId, Guid skuId,
        decimal unitPrice, decimal? moq, int? leadTimeDays, DateOnly effectiveFrom,
        DateOnly? effectiveTo)
    {
        if (supplierId == Guid.Empty || skuId == Guid.Empty)
            return Result<SupplierPriceTerm>.Failure(Errors.Validation(
                "SupplierId and SkuId are required."));
        if (unitPrice < 0)
            return Result<SupplierPriceTerm>.Failure(Errors.Validation(
                "UnitPrice cannot be negative."));
        if (moq is < 0 || leadTimeDays is < 0)
            return Result<SupplierPriceTerm>.Failure(Errors.Validation(
                "Moq and LeadTimeDays cannot be negative."));
        if (effectiveFrom == default)
            return Result<SupplierPriceTerm>.Failure(Errors.Validation(
                "EffectiveFrom is required."));
        if (effectiveTo.HasValue && effectiveTo.Value < effectiveFrom)
            return Result<SupplierPriceTerm>.Failure(Errors.Validation(
                "EffectiveTo cannot precede EffectiveFrom."));
        return Result<SupplierPriceTerm>.Success(new SupplierPriceTerm
        {
            Id = Guid.NewGuid(), SupplierId = supplierId, SkuId = skuId,
            UnitPrice = unitPrice, Moq = moq, LeadTimeDays = leadTimeDays,
            EffectiveFrom = effectiveFrom, EffectiveTo = effectiveTo,
        });
    }

    public bool IsEffectiveOn(DateOnly date) =>
        date >= EffectiveFrom && (EffectiveTo is null || date <= EffectiveTo.Value);
}

/// <summary>Configurable 3-way match tolerances (one row per tenant).
/// Auto-match when |variance| within amount OR percent tolerance; tax
/// variance tolerance is recorded for the exception note. Outside tolerance
/// the match cases as MISMATCH (exception routing), never waves through.</summary>
public sealed class MatchToleranceConfig : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public decimal AmountTolerance { get; private set; }
    public decimal PercentTolerance { get; private set; }
    public decimal TaxTolerance { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private MatchToleranceConfig() { }

    public static Result<MatchToleranceConfig> Create(decimal amountTolerance,
        decimal percentTolerance, decimal taxTolerance)
    {
        if (amountTolerance < 0 || percentTolerance < 0 || taxTolerance < 0)
            return Result<MatchToleranceConfig>.Failure(Errors.Validation(
                "Tolerances cannot be negative."));
        if (percentTolerance > 100)
            return Result<MatchToleranceConfig>.Failure(Errors.Validation(
                "PercentTolerance cannot exceed 100."));
        return Result<MatchToleranceConfig>.Success(new MatchToleranceConfig
        {
            Id = Guid.NewGuid(), AmountTolerance = amountTolerance,
            PercentTolerance = percentTolerance, TaxTolerance = taxTolerance,
        });
    }

    public void Update(decimal amountTolerance, decimal percentTolerance,
        decimal taxTolerance)
    {
        AmountTolerance = amountTolerance;
        PercentTolerance = percentTolerance;
        TaxTolerance = taxTolerance;
    }

    /// <summary>True when the variance auto-matches under this config.</summary>
    public bool WithinTolerance(decimal variance, decimal expected) =>
        Math.Abs(variance) <= AmountTolerance
        || (expected > 0 && Math.Abs(variance) <= expected * PercentTolerance / 100m);
}
