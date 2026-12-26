using Anaya.Catalog.Application;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Api.Controllers;

/// <summary>Slice A Ctrl-K entity search: permission-gated, tenant-scoped
/// by the DbContext query filter, capped. Uniform item shape across
/// services so the frontend merges results honestly.</summary>
[ApiController]
[Route("api/search")]
public sealed class SearchController(ICatalogDbContext db) : ApiControllerBase
{
    [HttpGet]
    [RequirePermission("catalog.read")]
    public async Task<IActionResult> Search([FromQuery] string? q,
        [FromQuery] int limit = 10, CancellationToken ct = default)
    {
        var term = (q ?? "").Trim();
        if (term.Length < 2) return Ok(Array.Empty<object>());
        var take = Math.Clamp(limit, 1, 25);
        var items = await db.Skus.AsNoTracking()
            .Where(s => s.SkuCode.Contains(term) || s.Name.Contains(term)
                || (s.Barcode != null && s.Barcode.Contains(term)))
            .OrderBy(s => s.SkuCode).Take(take)
            .Select(s => new
            {
                type = "SKU", id = s.Id,
                label = s.SkuCode + " — " + s.Name,
                sublabel = s.Barcode ?? s.LifecycleStatus,
                href = "/app/catalog?search=" + s.SkuCode,
            }).ToListAsync(ct);
        return Ok(items);
    }
}
