using Anaya.Procurement.Application;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Procurement.Api.Controllers;

/// <summary>Slice A Ctrl-K entity search: permission-gated, tenant-scoped
/// by the DbContext query filter, capped. Uniform item shape across
/// services so the frontend merges results honestly.</summary>
[ApiController]
[Route("api/search")]
public sealed class SearchController(IProcurementDbContext db) : ApiControllerBase
{
    [HttpGet]
    [RequirePermission("procurement.read")]
    public async Task<IActionResult> Search([FromQuery] string? q,
        [FromQuery] int limit = 10, CancellationToken ct = default)
    {
        var term = (q ?? "").Trim();
        if (term.Length < 2) return Ok(Array.Empty<object>());
        var take = Math.Clamp(limit, 1, 25);
        var items = await db.PurchaseOrders.AsNoTracking()
            .Where(p => p.PoNumber.Contains(term))
            .OrderByDescending(p => p.CreatedAt).Take(take)
            .Select(p => new
            {
                type = "PURCHASE_ORDER", id = p.Id,
                label = p.PoNumber,
                sublabel = p.Status,
                href = "/app/stock/receive?search=" + p.PoNumber,
            }).ToListAsync(ct);
        return Ok(items);
    }
}
