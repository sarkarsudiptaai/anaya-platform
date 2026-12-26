using Anaya.Customer.Application;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Api.Controllers;

/// <summary>Slice A Ctrl-K entity search: permission-gated, tenant-scoped
/// by the DbContext query filter, capped. Uniform item shape across
/// services so the frontend merges results honestly.</summary>
[ApiController]
[Route("api/search")]
public sealed class SearchController(ICustomerDbContext db) : ApiControllerBase
{
    [HttpGet]
    [RequirePermission("customer.read")]
    public async Task<IActionResult> Search([FromQuery] string? q,
        [FromQuery] int limit = 10, CancellationToken ct = default)
    {
        var term = (q ?? "").Trim();
        if (term.Length < 2) return Ok(Array.Empty<object>());
        var take = Math.Clamp(limit, 1, 25);
        var items = await db.Customers.AsNoTracking()
            .Where(c => c.FullName.Contains(term) || c.Code.Contains(term)
                || (c.Phone != null && c.Phone.Contains(term)))
            .OrderBy(c => c.FullName).Take(take)
            .Select(c => new
            {
                type = "CUSTOMER", id = c.Id,
                label = c.FullName,
                sublabel = c.Phone ?? c.Code,
                href = "/app/customers?search=" + (c.Phone ?? c.Code),
            }).ToListAsync(ct);
        return Ok(items);
    }
}
