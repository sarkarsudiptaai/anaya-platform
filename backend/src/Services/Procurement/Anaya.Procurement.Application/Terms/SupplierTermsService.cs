using Anaya.Procurement.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Procurement.Application.Terms;

// Slice 12 (S-E10.14): supplier terms + price suggestion + match tolerance
// config. Portal/EDI is a placeholder contract only — no vendor named.

public sealed record SupplierTermsRequest(int? LeadTimeDays, decimal? Moq,
    decimal? Rating, int? PaymentTermsDays);
public sealed record PriceTermRequest(Guid SupplierId, Guid SkuId, decimal UnitPrice,
    decimal? Moq, int? LeadTimeDays, DateOnly EffectiveFrom, DateOnly? EffectiveTo);
public sealed record PriceTermResponse(Guid Id, Guid SupplierId, Guid SkuId,
    decimal UnitPrice, decimal? Moq, int? LeadTimeDays, DateOnly EffectiveFrom,
    DateOnly? EffectiveTo);
public sealed record PriceSuggestionResponse(Guid SupplierId, Guid SkuId,
    decimal? SuggestedUnitPrice, decimal? Moq, int? LeadTimeDays, string Source);
public sealed record ToleranceRequest(decimal AmountTolerance, decimal PercentTolerance,
    decimal TaxTolerance);
public sealed record ToleranceResponse(decimal AmountTolerance, decimal PercentTolerance,
    decimal TaxTolerance);

public sealed class SupplierTermsService
{
    private readonly IProcurementDbContext _db;

    public SupplierTermsService(IProcurementDbContext db) => _db = db;

    public async Task<Result<SupplierResponse>> SetTermsAsync(Guid supplierId,
        SupplierTermsRequest request, CancellationToken ct)
    {
        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId, ct);
        if (supplier is null)
            return Result<SupplierResponse>.Failure(Errors.NotFound("Supplier was not found."));
        var set = supplier.SetTerms(request.LeadTimeDays, request.Moq, request.Rating,
            request.PaymentTermsDays);
        if (set.IsFailure) return Result<SupplierResponse>.Failure(set.Error!);
        await _db.SaveChangesAsync(ct);
        return Result<SupplierResponse>.Success(SupplierResponse.From(supplier));
    }

    public async Task<Result<PriceTermResponse>> CreatePriceTermAsync(
        PriceTermRequest request, CancellationToken ct)
    {
        if (!await _db.Suppliers.AnyAsync(s => s.Id == request.SupplierId, ct))
            return Result<PriceTermResponse>.Failure(Errors.Validation("Supplier does not exist."));
        var created = SupplierPriceTerm.Create(request.SupplierId, request.SkuId,
            request.UnitPrice, request.Moq, request.LeadTimeDays, request.EffectiveFrom,
            request.EffectiveTo);
        if (created.IsFailure) return Result<PriceTermResponse>.Failure(created.Error!);
        _db.SupplierPriceTerms.Add(created.Value!);
        await _db.SaveChangesAsync(ct);
        return Result<PriceTermResponse>.Success(ToResponse(created.Value!));
    }

    public async Task<IReadOnlyList<PriceTermResponse>> ListPriceTermsAsync(
        Guid? supplierId, Guid? skuId, CancellationToken ct) =>
        (await _db.SupplierPriceTerms
            .Where(t => (supplierId == null || t.SupplierId == supplierId)
                        && (skuId == null || t.SkuId == skuId))
            .OrderByDescending(t => t.EffectiveFrom).Take(300).ToListAsync(ct))
            .Select(ToResponse).ToList();

    /// <summary>PO price/lead-time suggestion from terms: latest effective
    /// price term wins; supplier defaults fill MOQ/lead time.</summary>
    public async Task<PriceSuggestionResponse> SuggestAsync(Guid supplierId, Guid skuId,
        CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var terms = await _db.SupplierPriceTerms
            .Where(t => t.SupplierId == supplierId && t.SkuId == skuId)
            .OrderByDescending(t => t.EffectiveFrom).ToListAsync(ct);
        var term = terms.FirstOrDefault(t => t.IsEffectiveOn(today));
        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId, ct);
        return new PriceSuggestionResponse(supplierId, skuId, term?.UnitPrice,
            term?.Moq ?? supplier?.Moq, term?.LeadTimeDays ?? supplier?.LeadTimeDays,
            term is null ? "SUPPLIER_DEFAULTS" : "PRICE_TERM");
    }

    public async Task<ToleranceResponse> GetToleranceAsync(CancellationToken ct)
    {
        var config = await _db.MatchToleranceConfigs.FirstOrDefaultAsync(ct);
        return config is null
            ? new ToleranceResponse(0m, 0m, 0m)
            : new ToleranceResponse(config.AmountTolerance, config.PercentTolerance,
                config.TaxTolerance);
    }

    public async Task<Result<ToleranceResponse>> SetToleranceAsync(
        ToleranceRequest request, CancellationToken ct)
    {
        var config = await _db.MatchToleranceConfigs.FirstOrDefaultAsync(ct);
        if (config is null)
        {
            var created = MatchToleranceConfig.Create(request.AmountTolerance,
                request.PercentTolerance, request.TaxTolerance);
            if (created.IsFailure) return Result<ToleranceResponse>.Failure(created.Error!);
            config = created.Value!;
            _db.MatchToleranceConfigs.Add(config);
        }
        else
        {
            if (request.AmountTolerance < 0 || request.PercentTolerance < 0
                || request.PercentTolerance > 100 || request.TaxTolerance < 0)
                return Result<ToleranceResponse>.Failure(Errors.Validation(
                    "Tolerances must be non-negative and percent <= 100."));
            config.Update(request.AmountTolerance, request.PercentTolerance,
                request.TaxTolerance);
        }
        await _db.SaveChangesAsync(ct);
        return Result<ToleranceResponse>.Success(new ToleranceResponse(
            config.AmountTolerance, config.PercentTolerance, config.TaxTolerance));
    }

    private static PriceTermResponse ToResponse(SupplierPriceTerm t) => new(t.Id,
        t.SupplierId, t.SkuId, t.UnitPrice, t.Moq, t.LeadTimeDays, t.EffectiveFrom,
        t.EffectiveTo);
}
