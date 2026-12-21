using Anaya.Catalog.Application;
using Anaya.Shared.Kernel;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Catalog.Api.Controllers;

/// <summary>
/// Storefront public reads (C6/G2). Anonymous at the service and at the
/// Gateway (narrow /catalog/api/storefront/** route); tenant/store are
/// explicit GUID query parameters, validated here, and the tenant override
/// is set explicitly — staff claims are never trusted on this surface.
/// </summary>
[AllowAnonymous]
[Route("api/storefront")]
public sealed class StorefrontController(ISender sender, IOverrideableTenantProvider tenant)
    : ApiControllerBase
{
    [HttpGet("categories")]
    public async Task<ActionResult> Categories([FromQuery] Guid tenantId, CancellationToken ct)
    {
        if (!PinTenant(tenantId))
        {
            return Problem(detail: "tenantId is required.", statusCode: 400);
        }

        CachePublic();
        return ToActionResult(await sender.Send(new ListStorefrontCategoriesQuery(), ct));
    }

    [HttpGet("products")]
    public async Task<ActionResult> Products(
        [FromQuery] Guid tenantId, [FromQuery] Guid storeId,
        [FromQuery] Guid? categoryId, [FromQuery] string? q,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 24,
        CancellationToken ct = default)
    {
        if (!PinTenant(tenantId) || storeId == Guid.Empty)
        {
            return Problem(detail: "tenantId and storeId are required.", statusCode: 400);
        }

        if (q is { Length: > 200 })
        {
            return Problem(detail: "q must be at most 200 characters.", statusCode: 400);
        }

        CachePublic();
        return ToActionResult(await sender.Send(
            new ListStorefrontProductsQuery(categoryId, q, page, pageSize), ct));
    }

    [HttpGet("products/{id:guid}")]
    public async Task<ActionResult> Product(
        Guid id, [FromQuery] Guid tenantId, [FromQuery] Guid storeId, CancellationToken ct)
    {
        if (!PinTenant(tenantId) || storeId == Guid.Empty)
        {
            return Problem(detail: "tenantId and storeId are required.", statusCode: 400);
        }

        CachePublic();
        return ToActionResult(await sender.Send(new GetStorefrontProductQuery(id), ct));
    }

    /// <summary>C7 checkout tax authority: GET /api/storefront/tax-rates.
    /// Public like the other G2 reads; unknown rate is null, never 0%.</summary>
    [HttpGet("tax-rates")]
    public async Task<ActionResult> TaxRates(
        [FromQuery] Guid tenantId, [FromQuery] string? skuIds, CancellationToken ct)
    {
        if (!PinTenant(tenantId))
        {
            return Problem(detail: "tenantId is required.", statusCode: 400);
        }

        var parsed = ParseSkuIds(skuIds);
        if (parsed is null)
        {
            return Problem(
                detail: "skuIds must be 1-50 comma-separated GUIDs.", statusCode: 400);
        }

        CachePublic();
        return ToActionResult(await sender.Send(
            new ListStorefrontTaxRatesQuery(parsed), ct));
    }

    private static List<Guid>? ParseSkuIds(string? skuIds)
    {
        if (string.IsNullOrWhiteSpace(skuIds))
        {
            return null;
        }

        var parts = skuIds.Split(',', StringSplitOptions.RemoveEmptyEntries
            | StringSplitOptions.TrimEntries);
        if (parts.Length is 0 or > 50)
        {
            return null;
        }

        var result = new List<Guid>(parts.Length);
        foreach (var part in parts)
        {
            if (!Guid.TryParse(part, out var id) || id == Guid.Empty)
            {
                return null;
            }

            if (!result.Contains(id))
            {
                result.Add(id);
            }
        }

        return result;
    }

    private bool PinTenant(Guid tenantId)
    {
        if (tenantId == Guid.Empty)
        {
            return false;
        }

        tenant.OverrideTenantId = tenantId;
        return true;
    }

    private void CachePublic() =>
        Response.Headers.CacheControl = "public, max-age=60, stale-while-revalidate=300";
}
