using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Domain;
using Anaya.Shared.Kernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Application;

/// <summary>Slice 11 Catalog platform handlers (E9). Reads catalog.read,
/// writes catalog.write (controller). Tax preview uses the shared TaxEngine
/// so preview == POS/Orders computation.</summary>
public sealed record AttributeDefinitionDto(Guid Id, string EntityType, string Code, string Label,
    string DataType, bool IsRequired, bool IsSearchable, IReadOnlyList<string> EnumValues, int SortOrder, bool IsActive)
{
    public static AttributeDefinitionDto From(AttributeDefinition d) => new(d.Id, d.EntityType, d.Code, d.Label,
        d.DataType, d.IsRequired, d.IsSearchable, d.EnumValues, d.SortOrder, d.IsActive);
}
public sealed record AttributeValueDto(Guid Id, Guid DefinitionId, string Code, string EntityType, Guid EntityId, string? Value);
public sealed record EntityAttributesDto(string EntityType, Guid EntityId,
    IReadOnlyList<AttributeValueDto> Values, IReadOnlyList<string> MissingRequired);
public sealed record HsnTenantRateDto(Guid Id, string HsnCode, decimal GstRate, decimal CessRate,
    DateOnly EffectiveFrom, DateOnly? EffectiveTo, string? Reason)
{
    public static HsnTenantRateDto From(HsnTenantRate r) => new(r.Id, r.HsnCode, r.GstRate, r.CessRate, r.EffectiveFrom, r.EffectiveTo, r.Reason);
}
public sealed record TaxResolveDto(string HsnCode, DateOnly On, decimal GstRate, decimal CessRate, string Source, string Explain);
public sealed record TaxPreviewDto(string HsnCode, decimal Amount, decimal TaxableValue, decimal TaxAmount,
    decimal CgstAmount, decimal SgstAmount, decimal IgstAmount, decimal CessAmount, decimal Total, string Explain);
public sealed record RateImpactDto(string HsnCode, int AffectedSkuCount, IReadOnlyList<string> SampleSkuCodes,
    decimal? CurrentRate, decimal? ProposedRate, string Note);
public sealed record SkuUomPolicyDto(Guid Id, Guid SkuId, Guid StockUomId, Guid? PurchaseUomId, Guid? SaleUomId,
    bool AllowFractional, decimal? MinSaleQty)
{
    public static SkuUomPolicyDto From(SkuUomPolicy p) => new(p.Id, p.SkuId, p.StockUomId, p.PurchaseUomId, p.SaleUomId, p.AllowFractional, p.MinSaleQty);
}
public sealed record SkuMediaDto(Guid Id, Guid SkuId, string Url, string MediaType, int SortOrder, bool IsPrimary)
{
    public static SkuMediaDto From(SkuMedia m) => new(m.Id, m.SkuId, m.Url, m.MediaType, m.SortOrder, m.IsPrimary);
}
public sealed record KitComponentDto(Guid Id, Guid KitSkuId, Guid ComponentSkuId, decimal Qty)
{
    public static KitComponentDto From(KitComponent k) => new(k.Id, k.KitSkuId, k.ComponentSkuId, k.Qty);
}
public sealed record KitExplosionLineDto(Guid SkuId, decimal Qty);
public sealed record SkuSubstituteDto(Guid Id, Guid SkuId, Guid SubstituteSkuId, int Priority, string? Reason)
{
    public static SkuSubstituteDto From(SkuSubstitute s) => new(s.Id, s.SkuId, s.SubstituteSkuId, s.Priority, s.Reason);
}
public sealed record VariantChildDto(Guid SkuId, string SkuCode, string Name, IReadOnlyList<string> Attributes);
public sealed record VariantMatrixResultDto(Guid ParentSkuId, Guid VariantGroupId, IReadOnlyList<VariantChildDto> Children, int SkippedExisting);

public sealed record CreateAttributeDefinitionCommand(string EntityType, string Code, string Label, string DataType,
    bool IsRequired, bool IsSearchable, IReadOnlyList<string>? EnumValues, int SortOrder) : ICommand<AttributeDefinitionDto>;
public sealed record ListAttributeDefinitionsQuery(string? EntityType) : IQuery<IReadOnlyList<AttributeDefinitionDto>>;
public sealed record DeactivateAttributeDefinitionCommand(Guid Id) : ICommand<AttributeDefinitionDto>;
public sealed record SetAttributeValuesCommand(string EntityType, Guid EntityId,
    IReadOnlyDictionary<string, string?> Values) : ICommand<EntityAttributesDto>;
public sealed record GetEntityAttributesQuery(string EntityType, Guid EntityId) : IQuery<EntityAttributesDto>;
public sealed record SearchByAttributeQuery(string EntityType, string Code, string Value) : IQuery<IReadOnlyList<Guid>>;
public sealed record CreateHsnTenantRateCommand(string HsnCode, decimal GstRate, decimal CessRate,
    DateOnly EffectiveFrom, DateOnly? EffectiveTo, string? Reason) : ICommand<HsnTenantRateDto>;
public sealed record ListHsnTenantRatesQuery(string? HsnCode) : IQuery<IReadOnlyList<HsnTenantRateDto>>;
public sealed record EndDateHsnTenantRateCommand(Guid Id, DateOnly EffectiveTo) : ICommand<HsnTenantRateDto>;
public sealed record ResolveTaxRateQuery(string HsnCode, DateOnly? On) : IQuery<TaxResolveDto>;
public sealed record PreviewTaxQuery(string HsnCode, decimal Amount, bool TaxInclusive, bool InterState,
    bool ReverseCharge, string? Scheme, DateOnly? On) : IQuery<TaxPreviewDto>;
public sealed record RateChangeImpactQuery(string HsnCode, decimal? ProposedRate) : IQuery<RateImpactDto>;
public sealed record UpdateTaxSlabCommand(Guid Id, decimal? CgstRate, decimal? SgstRate, decimal? IgstRate,
    DateOnly? EndDate) : ICommand<bool>;
public sealed record UpdateHsnMasterCommand(Guid Id, string? Description, decimal? GstRate) : ICommand<bool>;
public sealed record UpsertSkuUomPolicyCommand(Guid SkuId, Guid StockUomId, Guid? PurchaseUomId, Guid? SaleUomId,
    bool AllowFractional, decimal? MinSaleQty) : ICommand<SkuUomPolicyDto>;
public sealed record GetSkuUomPolicyQuery(Guid SkuId) : IQuery<SkuUomPolicyDto>;
public sealed record ConvertUomQuery(Guid SkuId, decimal Qty, Guid FromUomId, Guid ToUomId) : IQuery<decimal>;
public sealed record AddSkuMediaCommand(Guid SkuId, string Url, string? MediaType, int SortOrder, bool IsPrimary) : ICommand<SkuMediaDto>;
public sealed record ListSkuMediaQuery(Guid SkuId) : IQuery<IReadOnlyList<SkuMediaDto>>;
public sealed record AddKitComponentCommand(Guid KitSkuId, Guid ComponentSkuId, decimal Qty) : ICommand<KitComponentDto>;
public sealed record ListKitComponentsQuery(Guid KitSkuId) : IQuery<IReadOnlyList<KitComponentDto>>;
public sealed record ExplodeKitQuery(Guid KitSkuId, decimal Qty) : IQuery<IReadOnlyList<KitExplosionLineDto>>;
public sealed record AddSkuSubstituteCommand(Guid SkuId, Guid SubstituteSkuId, int Priority, string? Reason) : ICommand<SkuSubstituteDto>;
public sealed record ListSkuSubstitutesQuery(Guid SkuId) : IQuery<IReadOnlyList<SkuSubstituteDto>>;
public sealed record SetSkuLifecycleCommand(Guid SkuId, string LifecycleStatus) : ICommand<bool>;
public sealed record GenerateVariantMatrixCommand(Guid ParentSkuId,
    IReadOnlyList<VariantAxisInput> Axes) : ICommand<VariantMatrixResultDto>;
public sealed record VariantAxisInput(string Name, IReadOnlyList<string> Values);

public abstract class CatalogPlatformBase(ICatalogDbContext db, ITenantProvider tenant, IOutboxWriter? outbox = null)
{
    protected ICatalogDbContext Db => db;
    protected async Task EmitAsync(string aggregate, Guid id, string key, CancellationToken ct)
    {
        if (outbox is not null)
            await outbox.AddAsync(aggregate, id, "PlatformConfigChanged",
                new Anaya.Shared.Contracts.PlatformConfigChanged(tenant.TenantId, aggregate, key,
                    "UPSERTED", DateTimeOffset.UtcNow), ct);
    }
}

public sealed class CreateAttributeDefinitionHandler(ICatalogDbContext db, ITenantProvider tenant, IOutboxWriter? outbox = null)
    : CatalogPlatformBase(db, tenant, outbox), IRequestHandler<CreateAttributeDefinitionCommand, Result<AttributeDefinitionDto>>
{
    public async Task<Result<AttributeDefinitionDto>> Handle(CreateAttributeDefinitionCommand cmd, CancellationToken ct)
    {
        var entity = cmd.EntityType.Trim().ToUpperInvariant(); var code = cmd.Code.Trim().ToLowerInvariant();
        if (await Db.AttributeDefinitions.AnyAsync(d => d.EntityType == entity && d.Code == code, ct))
            return Result<AttributeDefinitionDto>.Failure(Errors.Conflict($"Attribute {entity}.{code} already exists."));
        var created = AttributeDefinition.Create(entity, code, cmd.Label, cmd.DataType, cmd.IsRequired,
            cmd.IsSearchable, cmd.EnumValues, cmd.SortOrder);
        if (created.IsFailure) return Result<AttributeDefinitionDto>.Failure(created.Error!);
        Db.AttributeDefinitions.Add(created.Value!);
        await EmitAsync("AttributeDefinition", created.Value!.Id, $"{entity}.{code}", ct);
        await Db.SaveChangesAsync(ct);
        return Result<AttributeDefinitionDto>.Success(AttributeDefinitionDto.From(created.Value!));
    }
}

public sealed class ListAttributeDefinitionsHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<ListAttributeDefinitionsQuery, Result<IReadOnlyList<AttributeDefinitionDto>>>
{
    public async Task<Result<IReadOnlyList<AttributeDefinitionDto>>> Handle(ListAttributeDefinitionsQuery q, CancellationToken ct)
    {
        var rows = await Db.AttributeDefinitions.OrderBy(d => d.EntityType).ThenBy(d => d.SortOrder).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(q.EntityType))
            rows = rows.Where(d => d.EntityType == q.EntityType.ToUpperInvariant()).ToList();
        return Result<IReadOnlyList<AttributeDefinitionDto>>.Success(rows.Select(AttributeDefinitionDto.From).ToList());
    }
}

public sealed class DeactivateAttributeDefinitionHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<DeactivateAttributeDefinitionCommand, Result<AttributeDefinitionDto>>
{
    public async Task<Result<AttributeDefinitionDto>> Handle(DeactivateAttributeDefinitionCommand cmd, CancellationToken ct)
    {
        var row = await Db.AttributeDefinitions.FirstOrDefaultAsync(d => d.Id == cmd.Id, ct);
        if (row is null) return Result<AttributeDefinitionDto>.Failure(Errors.NotFound($"Attribute definition {cmd.Id}"));
        row.Deactivate(); await Db.SaveChangesAsync(ct);
        return Result<AttributeDefinitionDto>.Success(AttributeDefinitionDto.From(row));
    }
}

public sealed class SetAttributeValuesHandler(ICatalogDbContext db, ITenantProvider tenant, IOutboxWriter? outbox = null)
    : CatalogPlatformBase(db, tenant, outbox), IRequestHandler<SetAttributeValuesCommand, Result<EntityAttributesDto>>
{
    public async Task<Result<EntityAttributesDto>> Handle(SetAttributeValuesCommand cmd, CancellationToken ct)
    {
        var entity = cmd.EntityType.Trim().ToUpperInvariant();
        var definitions = await Db.AttributeDefinitions.Where(d => d.EntityType == entity && d.IsActive).ToListAsync(ct);
        var existing = await Db.AttributeValues.Where(v => v.EntityType == entity && v.EntityId == cmd.EntityId).ToListAsync(ct);
        foreach (var (code, raw) in cmd.Values)
        {
            var definition = definitions.FirstOrDefault(d => d.Code == code.ToLowerInvariant());
            if (definition is null)
                return Result<EntityAttributesDto>.Failure(Errors.Validation(
                    $"Attribute {entity}.{code} is not defined — define it in admin first (no schema change needed)."));
            var row = existing.FirstOrDefault(v => v.DefinitionId == definition.Id);
            if (row is null)
            {
                var created = AttributeValue.Create(definition, cmd.EntityId, raw);
                if (created.IsFailure) return Result<EntityAttributesDto>.Failure(created.Error!);
                Db.AttributeValues.Add(created.Value!); existing.Add(created.Value!);
            }
            else
            {
                var updated = row.Update(definition, raw);
                if (updated.IsFailure) return Result<EntityAttributesDto>.Failure(updated.Error!);
            }
        }
        var missing = AttributeEngine.MissingRequired(definitions, existing);
        if (missing.Count > 0)
            return Result<EntityAttributesDto>.Failure(Errors.Validation(
                $"Required attributes missing for {entity}: {string.Join(", ", missing)}."));
        await EmitAsync("AttributeValue", cmd.EntityId, entity, ct);
        await Db.SaveChangesAsync(ct);
        return Result<EntityAttributesDto>.Success(ToDto(entity, cmd.EntityId, definitions, existing));
    }
    internal static EntityAttributesDto ToDto(string entity, Guid entityId,
        List<AttributeDefinition> definitions, List<AttributeValue> values) => new(entity, entityId,
        values.Select(v => new AttributeValueDto(v.Id, v.DefinitionId,
            definitions.FirstOrDefault(d => d.Id == v.DefinitionId)?.Code ?? "", entity, entityId, v.DisplayValue)).ToList(),
        AttributeEngine.MissingRequired(definitions, values));
}

public sealed class GetEntityAttributesHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<GetEntityAttributesQuery, Result<EntityAttributesDto>>
{
    public async Task<Result<EntityAttributesDto>> Handle(GetEntityAttributesQuery q, CancellationToken ct)
    {
        var entity = q.EntityType.Trim().ToUpperInvariant();
        var definitions = await Db.AttributeDefinitions.Where(d => d.EntityType == entity).ToListAsync(ct);
        var values = await Db.AttributeValues.Where(v => v.EntityType == entity && v.EntityId == q.EntityId).ToListAsync(ct);
        return Result<EntityAttributesDto>.Success(
            SetAttributeValuesHandler.ToDto(entity, q.EntityId, definitions, values));
    }
}

public sealed class SearchByAttributeHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<SearchByAttributeQuery, Result<IReadOnlyList<Guid>>>
{
    public async Task<Result<IReadOnlyList<Guid>>> Handle(SearchByAttributeQuery q, CancellationToken ct)
    {
        var entity = q.EntityType.Trim().ToUpperInvariant();
        var definition = await Db.AttributeDefinitions.FirstOrDefaultAsync(
            d => d.EntityType == entity && d.Code == q.Code.ToLowerInvariant(), ct);
        if (definition is null) return Result<IReadOnlyList<Guid>>.Failure(Errors.NotFound($"Attribute {entity}.{q.Code}"));
        if (!definition.IsSearchable)
            return Result<IReadOnlyList<Guid>>.Failure(Errors.Validation($"Attribute {entity}.{q.Code} is not searchable."));
        var ids = await Db.AttributeValues
            .Where(v => v.DefinitionId == definition.Id && v.ValueText == q.Value)
            .Select(v => v.EntityId).Distinct().ToListAsync(ct);
        return Result<IReadOnlyList<Guid>>.Success(ids);
    }
}

public sealed class CreateHsnTenantRateHandler(ICatalogDbContext db, ITenantProvider tenant, IOutboxWriter? outbox = null)
    : CatalogPlatformBase(db, tenant, outbox), IRequestHandler<CreateHsnTenantRateCommand, Result<HsnTenantRateDto>>
{
    public async Task<Result<HsnTenantRateDto>> Handle(CreateHsnTenantRateCommand cmd, CancellationToken ct)
    {
        var created = HsnTenantRate.Create(cmd.HsnCode, cmd.GstRate, cmd.CessRate, cmd.EffectiveFrom, cmd.EffectiveTo, cmd.Reason);
        if (created.IsFailure) return Result<HsnTenantRateDto>.Failure(created.Error!);
        Db.HsnTenantRates.Add(created.Value!);
        await EmitAsync("HsnTenantRate", created.Value!.Id, cmd.HsnCode, ct);
        await Db.SaveChangesAsync(ct);
        return Result<HsnTenantRateDto>.Success(HsnTenantRateDto.From(created.Value!));
    }
}

public sealed class ListHsnTenantRatesHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<ListHsnTenantRatesQuery, Result<IReadOnlyList<HsnTenantRateDto>>>
{
    public async Task<Result<IReadOnlyList<HsnTenantRateDto>>> Handle(ListHsnTenantRatesQuery q, CancellationToken ct)
    {
        var rows = await Db.HsnTenantRates.OrderBy(r => r.HsnCode).ThenByDescending(r => r.EffectiveFrom).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(q.HsnCode))
            rows = rows.Where(r => string.Equals(r.HsnCode, q.HsnCode, StringComparison.OrdinalIgnoreCase)).ToList();
        return Result<IReadOnlyList<HsnTenantRateDto>>.Success(rows.Select(HsnTenantRateDto.From).ToList());
    }
}

public sealed class EndDateHsnTenantRateHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<EndDateHsnTenantRateCommand, Result<HsnTenantRateDto>>
{
    public async Task<Result<HsnTenantRateDto>> Handle(EndDateHsnTenantRateCommand cmd, CancellationToken ct)
    {
        var row = await Db.HsnTenantRates.FirstOrDefaultAsync(r => r.Id == cmd.Id, ct);
        if (row is null) return Result<HsnTenantRateDto>.Failure(Errors.NotFound($"HSN tenant rate {cmd.Id}"));
        var r = row.EndDate(cmd.EffectiveTo);
        if (r.IsFailure) return Result<HsnTenantRateDto>.Failure(r.Error!);
        await Db.SaveChangesAsync(ct);
        return Result<HsnTenantRateDto>.Success(HsnTenantRateDto.From(row));
    }
}

public abstract class TaxResolveBase(ICatalogDbContext db, ITenantProvider tenant) : CatalogPlatformBase(db, tenant)
{
    protected async Task<Result<TaxRateResolver.ResolvedRate>> ResolveAsync(string hsnCode, DateOnly on, CancellationToken ct)
    {
        var overrides = await Db.HsnTenantRates.Where(r => r.HsnCode == hsnCode).ToListAsync(ct);
        var slabs = await Db.TaxSlabs.ToListAsync(ct);
        var global = await Db.HsnMasters.FirstOrDefaultAsync(h => h.HsnCode == hsnCode, ct);
        return TaxRateResolver.Resolve(hsnCode, on, overrides, slabs, global);
    }
}

public sealed class ResolveTaxRateHandler(ICatalogDbContext db, ITenantProvider tenant)
    : TaxResolveBase(db, tenant), IRequestHandler<ResolveTaxRateQuery, Result<TaxResolveDto>>
{
    public async Task<Result<TaxResolveDto>> Handle(ResolveTaxRateQuery q, CancellationToken ct)
    {
        var on = q.On ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var resolved = await ResolveAsync(q.HsnCode.Trim(), on, ct);
        if (resolved.IsFailure) return Result<TaxResolveDto>.Failure(resolved.Error!);
        var r = resolved.Value!;
        return Result<TaxResolveDto>.Success(new TaxResolveDto(q.HsnCode, on, r.GstRate, r.CessRate, r.Source, r.Explain));
    }
}

public sealed class PreviewTaxHandler(ICatalogDbContext db, ITenantProvider tenant)
    : TaxResolveBase(db, tenant), IRequestHandler<PreviewTaxQuery, Result<TaxPreviewDto>>
{
    public async Task<Result<TaxPreviewDto>> Handle(PreviewTaxQuery q, CancellationToken ct)
    {
        var on = q.On ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var resolved = await ResolveAsync(q.HsnCode.Trim(), on, ct);
        if (resolved.IsFailure) return Result<TaxPreviewDto>.Failure(resolved.Error!);
        var tax = TaxEngine.Compute(new TaxInput(q.Amount, resolved.Value!.GstRate, resolved.Value.CessRate,
            q.TaxInclusive, q.InterState, q.ReverseCharge, q.Scheme ?? "REGULAR"));
        if (tax.IsFailure) return Result<TaxPreviewDto>.Failure(tax.Error!);
        var t = tax.Value!;
        return Result<TaxPreviewDto>.Success(new TaxPreviewDto(q.HsnCode, q.Amount, t.TaxableValue, t.TaxAmount,
            t.CgstAmount, t.SgstAmount, t.IgstAmount, t.CessAmount, t.Total,
            resolved.Value.Explain + " " + t.Explain));
    }
}

public sealed class RateChangeImpactHandler(ICatalogDbContext db, ITenantProvider tenant)
    : TaxResolveBase(db, tenant), IRequestHandler<RateChangeImpactQuery, Result<RateImpactDto>>
{
    public async Task<Result<RateImpactDto>> Handle(RateChangeImpactQuery q, CancellationToken ct)
    {
        var skus = await Db.Skus.Where(s => s.HsnCode == q.HsnCode).ToListAsync(ct);
        var current = await ResolveAsync(q.HsnCode.Trim(), DateOnly.FromDateTime(DateTime.UtcNow), ct);
        return Result<RateImpactDto>.Success(new RateImpactDto(q.HsnCode, skus.Count,
            skus.Take(20).Select(s => s.SkuCode).ToList(),
            current.IsSuccess ? current.Value!.GstRate : null, q.ProposedRate,
            "Preview only: existing documents keep their snapshotted tax; the new rate applies from its effective date."));
    }
}

public sealed class UpdateTaxSlabHandler(ICatalogDbContext db, ITenantProvider tenant, IOutboxWriter? outbox = null)
    : CatalogPlatformBase(db, tenant, outbox), IRequestHandler<UpdateTaxSlabCommand, Result<bool>>
{
    public async Task<Result<bool>> Handle(UpdateTaxSlabCommand cmd, CancellationToken ct)
    {
        var slab = await Db.TaxSlabs.FirstOrDefaultAsync(s => s.Id == cmd.Id, ct);
        if (slab is null) return Result<bool>.Failure(Errors.NotFound($"Tax slab {cmd.Id}"));
        var r = slab.UpdateRates(cmd.CgstRate, cmd.SgstRate, cmd.IgstRate);
        if (r.IsFailure) return Result<bool>.Failure(r.Error!);
        if (cmd.EndDate is { } end)
        {
            var ended = slab.EndDate(end);
            if (ended.IsFailure) return Result<bool>.Failure(ended.Error!);
        }
        await EmitAsync("TaxSlab", slab.Id, slab.Code, ct);
        await Db.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }
}

public sealed class UpdateHsnMasterHandler(ICatalogDbContext db, ITenantProvider tenant, IOutboxWriter? outbox = null)
    : CatalogPlatformBase(db, tenant, outbox), IRequestHandler<UpdateHsnMasterCommand, Result<bool>>
{
    public async Task<Result<bool>> Handle(UpdateHsnMasterCommand cmd, CancellationToken ct)
    {
        var hsn = await Db.HsnMasters.FirstOrDefaultAsync(h => h.Id == cmd.Id, ct);
        if (hsn is null) return Result<bool>.Failure(Errors.NotFound($"HSN master {cmd.Id}"));
        var r = hsn.Update(cmd.Description, cmd.GstRate);
        if (r.IsFailure) return Result<bool>.Failure(r.Error!);
        await EmitAsync("HsnMaster", hsn.Id, hsn.HsnCode, ct);
        await Db.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }
}

public sealed class UpsertSkuUomPolicyHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<UpsertSkuUomPolicyCommand, Result<SkuUomPolicyDto>>
{
    public async Task<Result<SkuUomPolicyDto>> Handle(UpsertSkuUomPolicyCommand cmd, CancellationToken ct)
    {
        if (!await Db.Skus.AnyAsync(s => s.Id == cmd.SkuId, ct))
            return Result<SkuUomPolicyDto>.Failure(Errors.NotFound($"SKU {cmd.SkuId}"));
        var created = SkuUomPolicy.Create(cmd.SkuId, cmd.StockUomId, cmd.PurchaseUomId, cmd.SaleUomId,
            cmd.AllowFractional, cmd.MinSaleQty);
        if (created.IsFailure) return Result<SkuUomPolicyDto>.Failure(created.Error!);
        var existing = await Db.SkuUomPolicies.FirstOrDefaultAsync(p => p.SkuId == cmd.SkuId, ct);
        if (existing is null) { existing = created.Value!; Db.SkuUomPolicies.Add(existing); }
        else existing.UpdateFrom(created.Value!);
        await Db.SaveChangesAsync(ct);
        return Result<SkuUomPolicyDto>.Success(SkuUomPolicyDto.From(existing));
    }
}

public sealed class GetSkuUomPolicyHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<GetSkuUomPolicyQuery, Result<SkuUomPolicyDto>>
{
    public async Task<Result<SkuUomPolicyDto>> Handle(GetSkuUomPolicyQuery q, CancellationToken ct)
    {
        var row = await Db.SkuUomPolicies.FirstOrDefaultAsync(p => p.SkuId == q.SkuId, ct);
        return row is null
            ? Result<SkuUomPolicyDto>.Failure(Errors.NotFound($"UoM policy for SKU {q.SkuId}"))
            : Result<SkuUomPolicyDto>.Success(SkuUomPolicyDto.From(row));
    }
}

public sealed class ConvertUomHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<ConvertUomQuery, Result<decimal>>
{
    public async Task<Result<decimal>> Handle(ConvertUomQuery q, CancellationToken ct)
    {
        var conversions = await Db.SkuUomConversions.Where(c => c.SkuId == q.SkuId).ToListAsync(ct);
        return UomConverter.Convert(q.Qty, q.FromUomId, q.ToUomId, conversions);
    }
}

public sealed class AddSkuMediaHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<AddSkuMediaCommand, Result<SkuMediaDto>>
{
    public async Task<Result<SkuMediaDto>> Handle(AddSkuMediaCommand cmd, CancellationToken ct)
    {
        if (!await Db.Skus.AnyAsync(s => s.Id == cmd.SkuId, ct))
            return Result<SkuMediaDto>.Failure(Errors.NotFound($"SKU {cmd.SkuId}"));
        var created = SkuMedia.Create(cmd.SkuId, cmd.Url, cmd.MediaType, cmd.SortOrder, cmd.IsPrimary);
        if (created.IsFailure) return Result<SkuMediaDto>.Failure(created.Error!);
        Db.SkuMedias.Add(created.Value!);
        await Db.SaveChangesAsync(ct);
        return Result<SkuMediaDto>.Success(SkuMediaDto.From(created.Value!));
    }
}

public sealed class ListSkuMediaHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<ListSkuMediaQuery, Result<IReadOnlyList<SkuMediaDto>>>
{
    public async Task<Result<IReadOnlyList<SkuMediaDto>>> Handle(ListSkuMediaQuery q, CancellationToken ct)
    {
        var rows = await Db.SkuMedias.Where(m => m.SkuId == q.SkuId).OrderBy(m => m.SortOrder).ToListAsync(ct);
        return Result<IReadOnlyList<SkuMediaDto>>.Success(rows.Select(SkuMediaDto.From).ToList());
    }
}

public sealed class AddKitComponentHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<AddKitComponentCommand, Result<KitComponentDto>>
{
    public async Task<Result<KitComponentDto>> Handle(AddKitComponentCommand cmd, CancellationToken ct)
    {
        var created = KitComponent.Create(cmd.KitSkuId, cmd.ComponentSkuId, cmd.Qty);
        if (created.IsFailure) return Result<KitComponentDto>.Failure(created.Error!);
        // Cycle check against the full graph before saving.
        var all = await Db.KitComponents.ToListAsync(ct);
        all.Add(created.Value!);
        var exploded = KitEngine.Explode(cmd.KitSkuId, 1, all);
        if (exploded.IsFailure) return Result<KitComponentDto>.Failure(exploded.Error!);
        Db.KitComponents.Add(created.Value!);
        await Db.SaveChangesAsync(ct);
        return Result<KitComponentDto>.Success(KitComponentDto.From(created.Value!));
    }
}

public sealed class ListKitComponentsHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<ListKitComponentsQuery, Result<IReadOnlyList<KitComponentDto>>>
{
    public async Task<Result<IReadOnlyList<KitComponentDto>>> Handle(ListKitComponentsQuery q, CancellationToken ct)
    {
        var rows = await Db.KitComponents.Where(k => k.KitSkuId == q.KitSkuId).ToListAsync(ct);
        return Result<IReadOnlyList<KitComponentDto>>.Success(rows.Select(KitComponentDto.From).ToList());
    }
}

public sealed class ExplodeKitHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<ExplodeKitQuery, Result<IReadOnlyList<KitExplosionLineDto>>>
{
    public async Task<Result<IReadOnlyList<KitExplosionLineDto>>> Handle(ExplodeKitQuery q, CancellationToken ct)
    {
        var all = await Db.KitComponents.ToListAsync(ct);
        var exploded = KitEngine.Explode(q.KitSkuId, q.Qty, all);
        if (exploded.IsFailure) return Result<IReadOnlyList<KitExplosionLineDto>>.Failure(exploded.Error!);
        return Result<IReadOnlyList<KitExplosionLineDto>>.Success(
            exploded.Value!.Select(x => new KitExplosionLineDto(x.SkuId, x.Qty)).ToList());
    }
}

public sealed class AddSkuSubstituteHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<AddSkuSubstituteCommand, Result<SkuSubstituteDto>>
{
    public async Task<Result<SkuSubstituteDto>> Handle(AddSkuSubstituteCommand cmd, CancellationToken ct)
    {
        var created = SkuSubstitute.Create(cmd.SkuId, cmd.SubstituteSkuId, cmd.Priority, cmd.Reason);
        if (created.IsFailure) return Result<SkuSubstituteDto>.Failure(created.Error!);
        Db.SkuSubstitutes.Add(created.Value!);
        await Db.SaveChangesAsync(ct);
        return Result<SkuSubstituteDto>.Success(SkuSubstituteDto.From(created.Value!));
    }
}

public sealed class ListSkuSubstitutesHandler(ICatalogDbContext db, ITenantProvider tenant)
    : CatalogPlatformBase(db, tenant), IRequestHandler<ListSkuSubstitutesQuery, Result<IReadOnlyList<SkuSubstituteDto>>>
{
    public async Task<Result<IReadOnlyList<SkuSubstituteDto>>> Handle(ListSkuSubstitutesQuery q, CancellationToken ct)
    {
        var rows = await Db.SkuSubstitutes.Where(s => s.SkuId == q.SkuId).OrderBy(s => s.Priority).ToListAsync(ct);
        return Result<IReadOnlyList<SkuSubstituteDto>>.Success(rows.Select(SkuSubstituteDto.From).ToList());
    }
}

public sealed class SetSkuLifecycleHandler(ICatalogDbContext db, ITenantProvider tenant, IOutboxWriter? outbox = null)
    : CatalogPlatformBase(db, tenant, outbox), IRequestHandler<SetSkuLifecycleCommand, Result<bool>>
{
    public async Task<Result<bool>> Handle(SetSkuLifecycleCommand cmd, CancellationToken ct)
    {
        var sku = await Db.Skus.FirstOrDefaultAsync(s => s.Id == cmd.SkuId, ct);
        if (sku is null) return Result<bool>.Failure(Errors.NotFound($"SKU {cmd.SkuId}"));
        var r = sku.SetLifecycle(cmd.LifecycleStatus);
        if (r.IsFailure) return Result<bool>.Failure(r.Error!);
        await EmitAsync("Sku", sku.Id, sku.SkuCode, ct);
        await Db.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }
}

/// <summary>Variant matrix (S-E9.8): child SKUs inherit category/brand/base
/// UoM/HSN from the parent and then price/stock/sell independently; existing
/// child codes are skipped (idempotent re-generation).</summary>
public sealed class GenerateVariantMatrixHandler(ICatalogDbContext db, ITenantProvider tenant, IOutboxWriter? outbox = null)
    : CatalogPlatformBase(db, tenant, outbox), IRequestHandler<GenerateVariantMatrixCommand, Result<VariantMatrixResultDto>>
{
    public async Task<Result<VariantMatrixResultDto>> Handle(GenerateVariantMatrixCommand cmd, CancellationToken ct)
    {
        var parent = await Db.Skus.FirstOrDefaultAsync(s => s.Id == cmd.ParentSkuId, ct);
        if (parent is null) return Result<VariantMatrixResultDto>.Failure(Errors.NotFound($"Parent SKU {cmd.ParentSkuId}"));
        var generated = VariantMatrixEngine.Generate(
            cmd.Axes.Select(a => new VariantMatrixEngine.Axis(a.Name, a.Values)).ToList());
        if (generated.IsFailure) return Result<VariantMatrixResultDto>.Failure(generated.Error!);
        var group = VariantGroup.Create($"{parent.Name} variants",
            $"Generated matrix for {parent.SkuCode} (Slice 11 S-E9.8)");
        if (group.IsFailure) return Result<VariantMatrixResultDto>.Failure(group.Error!);
        Db.VariantGroups.Add(group.Value!);
        var existingCodes = (await Db.Skus.Select(s => s.SkuCode).ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var children = new List<VariantChildDto>(); var skipped = 0;
        foreach (var spec in generated.Value!)
        {
            var code = $"{parent.SkuCode}-{spec.SkuCodeSuffix}";
            if (existingCodes.Contains(code)) { skipped++; continue; }
            var child = Sku.Create(code, $"{parent.Name} {spec.NameSuffix}", parent.CategoryId,
                parent.BrandId, parent.BaseUomId, parent.MakeOrBuy, parent.HsnCode, null);
            if (child.IsFailure) return Result<VariantMatrixResultDto>.Failure(child.Error!);
            Db.Skus.Add(child.Value!);
            foreach (var (axis, value) in spec.Attributes)
            {
                var variant = SkuVariant.Create(group.Value!.Id, child.Value!.Id, axis, value);
                if (variant.IsSuccess) Db.SkuVariants.Add(variant.Value!);
            }
            children.Add(new VariantChildDto(child.Value!.Id, code, child.Value.Name,
                spec.Attributes.Select(a => $"{a.Axis}={a.Value}").ToList()));
        }
        await EmitAsync("VariantMatrix", parent.Id, parent.SkuCode, ct);
        await Db.SaveChangesAsync(ct);
        return Result<VariantMatrixResultDto>.Success(new VariantMatrixResultDto(parent.Id, group.Value!.Id, children, skipped));
    }
}
