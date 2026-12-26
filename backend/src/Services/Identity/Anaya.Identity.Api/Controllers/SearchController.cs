using Anaya.Identity.Application;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Api.Controllers;

/// <summary>Slice A Ctrl-K entity search: permission-gated, tenant-scoped
/// by the DbContext query filter, capped. Uniform item shape across
/// services so the frontend merges results honestly.</summary>
[ApiController]
[Route("api/search")]
public sealed class SearchController(IIdentityDbContext db) : ApiControllerBase
{
    [HttpGet]
    [RequirePermission("identity.users.manage")]
    public async Task<IActionResult> Search([FromQuery] string? q,
        [FromQuery] int limit = 10, CancellationToken ct = default)
    {
        var term = (q ?? "").Trim();
        if (term.Length < 2) return Ok(Array.Empty<object>());
        var take = Math.Clamp(limit, 1, 25);
        var items = await db.Users.AsNoTracking()
            .Where(u => u.Email.Contains(term))
            .OrderBy(u => u.Email).Take(take)
            .Select(u => new
            {
                type = "USER", id = u.Id,
                label = u.Email,
                sublabel = u.Status,
                href = "/app/admin/team?search=" + u.Email,
            }).ToListAsync(ct);
        return Ok(items);
    }
}
