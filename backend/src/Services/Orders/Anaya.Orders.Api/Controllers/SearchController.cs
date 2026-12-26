using Anaya.Orders.Application;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Orders.Api.Controllers;

/// <summary>Slice A Ctrl-K entity search: permission-gated, tenant-scoped
/// by the DbContext query filter, capped. Uniform item shape across
/// services so the frontend merges results honestly.</summary>
[ApiController]
[Route("api/search")]
public sealed class SearchController(IOrdersDbContext db) : ApiControllerBase
{
    [HttpGet]
    [RequirePermission("orders.read")]
    public async Task<IActionResult> Search([FromQuery] string? q,
        [FromQuery] int limit = 10, CancellationToken ct = default)
    {
        var term = (q ?? "").Trim();
        if (term.Length < 2) return Ok(Array.Empty<object>());
        var take = Math.Clamp(limit, 1, 25);
        var items = await db.Orders.AsNoTracking()
            .Where(o => o.OrderNumber.Contains(term))
            .OrderByDescending(o => o.CreatedAt).Take(take)
            .Select(o => new
            {
                type = "ORDER", id = o.Id,
                label = o.OrderNumber,
                sublabel = o.Status + " · ₹" + o.TotalAmount,
                href = "/app/orders?search=" + o.OrderNumber,
            }).ToListAsync(ct);
        return Ok(items);
    }
}
