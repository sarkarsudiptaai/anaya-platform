using Anaya.Catalog.Application;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Catalog.Api.Controllers;

/// <summary>Slice 11 catalog platform (E9): attributes, HSN tenant rates +
/// tax resolve/preview/impact, tax slab/HSN update, UoM policy/conversion,
/// media, kits, substitutes, SKU lifecycle, variant matrix.
/// Reads catalog.read, writes catalog.write.</summary>
[Route("api/platform-catalog")]
public sealed class PlatformCatalogController(ISender sender) : ApiControllerBase
{
    public sealed record CreateAttributeRequest(string EntityType, string Code, string Label, string DataType,
        bool IsRequired, bool IsSearchable, IReadOnlyList<string>? EnumValues, int SortOrder = 0);
    public sealed record SetValuesRequest(string EntityType, Guid EntityId, IReadOnlyDictionary<string, string?> Values);
    public sealed record CreateHsnRateRequest(string HsnCode, decimal GstRate, decimal CessRate,
        DateOnly EffectiveFrom, DateOnly? EffectiveTo, string? Reason);
    public sealed record EndDateRequest(DateOnly EffectiveTo);
    public sealed record UpdateTaxSlabRequest(decimal? CgstRate, decimal? SgstRate, decimal? IgstRate, DateOnly? EndDate);
    public sealed record UpdateHsnRequest(string? Description, decimal? GstRate);
    public sealed record UomPolicyRequest(Guid SkuId, Guid StockUomId, Guid? PurchaseUomId, Guid? SaleUomId,
        bool AllowFractional, decimal? MinSaleQty);
    public sealed record MediaRequest(Guid SkuId, string Url, string? MediaType, int SortOrder = 0, bool IsPrimary = false);
    public sealed record KitRequest(Guid KitSkuId, Guid ComponentSkuId, decimal Qty);
    public sealed record SubstituteRequest(Guid SkuId, Guid SubstituteSkuId, int Priority = 1, string? Reason = null);
    public sealed record LifecycleRequest(string LifecycleStatus);
    public sealed record VariantMatrixRequest(Guid ParentSkuId, IReadOnlyList<VariantAxisInput> Axes);

    [HttpGet("attributes"), RequirePermission("catalog.read")]
    public async Task<ActionResult<IReadOnlyList<AttributeDefinitionDto>>> Attributes([FromQuery] string? entityType, CancellationToken ct)
        => ToActionResult(await sender.Send(new ListAttributeDefinitionsQuery(entityType), ct));

    [HttpPost("attributes"), RequirePermission("catalog.write")]
    public async Task<ActionResult<AttributeDefinitionDto>> CreateAttribute([FromBody] CreateAttributeRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new CreateAttributeDefinitionCommand(r.EntityType, r.Code, r.Label,
            r.DataType, r.IsRequired, r.IsSearchable, r.EnumValues, r.SortOrder), ct));

    [HttpPost("attributes/{id:guid}/deactivate"), RequirePermission("catalog.write")]
    public async Task<ActionResult<AttributeDefinitionDto>> DeactivateAttribute(Guid id, CancellationToken ct)
        => ToActionResult(await sender.Send(new DeactivateAttributeDefinitionCommand(id), ct));

    [HttpPut("attribute-values"), RequirePermission("catalog.write")]
    public async Task<ActionResult<EntityAttributesDto>> SetValues([FromBody] SetValuesRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new SetAttributeValuesCommand(r.EntityType, r.EntityId, r.Values), ct));

    [HttpGet("attribute-values"), RequirePermission("catalog.read")]
    public async Task<ActionResult<EntityAttributesDto>> GetValues([FromQuery] string entityType, [FromQuery] Guid entityId, CancellationToken ct)
        => ToActionResult(await sender.Send(new GetEntityAttributesQuery(entityType, entityId), ct));

    [HttpGet("attribute-values/search"), RequirePermission("catalog.read")]
    public async Task<ActionResult<IReadOnlyList<Guid>>> Search([FromQuery] string entityType, [FromQuery] string code,
        [FromQuery] string value, CancellationToken ct)
        => ToActionResult(await sender.Send(new SearchByAttributeQuery(entityType, code, value), ct));

    [HttpGet("hsn-tenant-rates"), RequirePermission("catalog.read")]
    public async Task<ActionResult<IReadOnlyList<HsnTenantRateDto>>> HsnRates([FromQuery] string? hsnCode, CancellationToken ct)
        => ToActionResult(await sender.Send(new ListHsnTenantRatesQuery(hsnCode), ct));

    [HttpPost("hsn-tenant-rates"), RequirePermission("catalog.write")]
    public async Task<ActionResult<HsnTenantRateDto>> CreateHsnRate([FromBody] CreateHsnRateRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new CreateHsnTenantRateCommand(r.HsnCode, r.GstRate, r.CessRate,
            r.EffectiveFrom, r.EffectiveTo, r.Reason), ct));

    [HttpPost("hsn-tenant-rates/{id:guid}/end-date"), RequirePermission("catalog.write")]
    public async Task<ActionResult<HsnTenantRateDto>> EndDateHsnRate(Guid id, [FromBody] EndDateRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new EndDateHsnTenantRateCommand(id, r.EffectiveTo), ct));

    [HttpGet("tax/resolve"), RequirePermission("catalog.read")]
    public async Task<ActionResult<TaxResolveDto>> ResolveTax([FromQuery] string hsnCode, [FromQuery] DateOnly? on, CancellationToken ct)
        => ToActionResult(await sender.Send(new ResolveTaxRateQuery(hsnCode, on), ct));

    [HttpGet("tax/preview"), RequirePermission("catalog.read")]
    public async Task<ActionResult<TaxPreviewDto>> PreviewTax([FromQuery] string hsnCode, [FromQuery] decimal amount,
        [FromQuery] bool taxInclusive = true, [FromQuery] bool interState = false,
        [FromQuery] bool reverseCharge = false, [FromQuery] string? scheme = null,
        [FromQuery] DateOnly? on = null, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new PreviewTaxQuery(hsnCode, amount, taxInclusive, interState, reverseCharge, scheme, on), ct));

    [HttpGet("tax/rate-impact"), RequirePermission("catalog.read")]
    public async Task<ActionResult<RateImpactDto>> RateImpact([FromQuery] string hsnCode, [FromQuery] decimal? proposedRate, CancellationToken ct)
        => ToActionResult(await sender.Send(new RateChangeImpactQuery(hsnCode, proposedRate), ct));

    [HttpPut("tax-slabs/{id:guid}"), RequirePermission("catalog.write")]
    public async Task<ActionResult<bool>> UpdateTaxSlab(Guid id, [FromBody] UpdateTaxSlabRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new UpdateTaxSlabCommand(id, r.CgstRate, r.SgstRate, r.IgstRate, r.EndDate), ct));

    [HttpPut("hsn/{id:guid}"), RequirePermission("catalog.write")]
    public async Task<ActionResult<bool>> UpdateHsn(Guid id, [FromBody] UpdateHsnRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new UpdateHsnMasterCommand(id, r.Description, r.GstRate), ct));

    [HttpPut("sku-uom-policy"), RequirePermission("catalog.write")]
    public async Task<ActionResult<SkuUomPolicyDto>> UomPolicy([FromBody] UomPolicyRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new UpsertSkuUomPolicyCommand(r.SkuId, r.StockUomId,
            r.PurchaseUomId, r.SaleUomId, r.AllowFractional, r.MinSaleQty), ct));

    [HttpGet("sku-uom-policy/{skuId:guid}"), RequirePermission("catalog.read")]
    public async Task<ActionResult<SkuUomPolicyDto>> GetUomPolicy(Guid skuId, CancellationToken ct)
        => ToActionResult(await sender.Send(new GetSkuUomPolicyQuery(skuId), ct));

    [HttpGet("uom/convert"), RequirePermission("catalog.read")]
    public async Task<ActionResult<decimal>> Convert([FromQuery] Guid skuId, [FromQuery] decimal qty,
        [FromQuery] Guid fromUomId, [FromQuery] Guid toUomId, CancellationToken ct)
        => ToActionResult(await sender.Send(new ConvertUomQuery(skuId, qty, fromUomId, toUomId), ct));

    [HttpPost("sku-media"), RequirePermission("catalog.write")]
    public async Task<ActionResult<SkuMediaDto>> AddMedia([FromBody] MediaRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new AddSkuMediaCommand(r.SkuId, r.Url, r.MediaType, r.SortOrder, r.IsPrimary), ct));

    [HttpGet("sku-media/{skuId:guid}"), RequirePermission("catalog.read")]
    public async Task<ActionResult<IReadOnlyList<SkuMediaDto>>> Media(Guid skuId, CancellationToken ct)
        => ToActionResult(await sender.Send(new ListSkuMediaQuery(skuId), ct));

    [HttpPost("kit-components"), RequirePermission("catalog.write")]
    public async Task<ActionResult<KitComponentDto>> AddKit([FromBody] KitRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new AddKitComponentCommand(r.KitSkuId, r.ComponentSkuId, r.Qty), ct));

    [HttpGet("kit-components/{kitSkuId:guid}"), RequirePermission("catalog.read")]
    public async Task<ActionResult<IReadOnlyList<KitComponentDto>>> Kit(Guid kitSkuId, CancellationToken ct)
        => ToActionResult(await sender.Send(new ListKitComponentsQuery(kitSkuId), ct));

    [HttpGet("kit-components/{kitSkuId:guid}/explode"), RequirePermission("catalog.read")]
    public async Task<ActionResult<IReadOnlyList<KitExplosionLineDto>>> Explode(Guid kitSkuId, [FromQuery] decimal qty = 1, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ExplodeKitQuery(kitSkuId, qty), ct));

    [HttpPost("sku-substitutes"), RequirePermission("catalog.write")]
    public async Task<ActionResult<SkuSubstituteDto>> AddSubstitute([FromBody] SubstituteRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new AddSkuSubstituteCommand(r.SkuId, r.SubstituteSkuId, r.Priority, r.Reason), ct));

    [HttpGet("sku-substitutes/{skuId:guid}"), RequirePermission("catalog.read")]
    public async Task<ActionResult<IReadOnlyList<SkuSubstituteDto>>> Substitutes(Guid skuId, CancellationToken ct)
        => ToActionResult(await sender.Send(new ListSkuSubstitutesQuery(skuId), ct));

    [HttpPost("skus/{skuId:guid}/lifecycle"), RequirePermission("catalog.write")]
    public async Task<ActionResult<bool>> Lifecycle(Guid skuId, [FromBody] LifecycleRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new SetSkuLifecycleCommand(skuId, r.LifecycleStatus), ct));

    [HttpPost("variant-matrix"), RequirePermission("catalog.write")]
    public async Task<ActionResult<VariantMatrixResultDto>> VariantMatrix([FromBody] VariantMatrixRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new GenerateVariantMatrixCommand(r.ParentSkuId, r.Axes), ct));
}
