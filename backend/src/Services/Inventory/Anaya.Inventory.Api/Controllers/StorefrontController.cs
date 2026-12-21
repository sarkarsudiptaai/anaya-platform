using Anaya.Inventory.Application;
using Anaya.Shared.Kernel;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Inventory.Api.Controllers;

/// <summary>
/// Storefront public availability (C6/G2): GET /api/storefront/availability.
/// Anonymous; tenant/store explicit GUIDs, tenant override set explicitly,
/// staff claims never trusted. skuIds bounded to 50.
/// </summary>
[AllowAnonymous]
[Route("api/storefront")]
public sealed class StorefrontController(ISender sender, IOverrideableTenantProvider tenant)
    : ApiControllerBase
{
    [HttpGet("availability")]
    public async Task<ActionResult> Availability(
        [FromQuery] Guid tenantId, [FromQuery] Guid storeId,
        [FromQuery] string? skuIds, CancellationToken ct)
    {
        if (tenantId == Guid.Empty || storeId == Guid.Empty)
        {
            return Problem(detail: "tenantId and storeId are required.", statusCode: 400);
        }

        var parsed = ParseSkuIds(skuIds);
        if (parsed is null)
        {
            return Problem(
                detail: "skuIds must be 1-50 comma-separated GUIDs.", statusCode: 400);
        }

        tenant.OverrideTenantId = tenantId;
        Response.Headers.CacheControl = "public, max-age=60, stale-while-revalidate=300";
        return ToActionResult(await sender.Send(
            new ListStorefrontAvailabilityQuery(storeId, parsed), ct));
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
}
