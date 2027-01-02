using Anaya.Catalog.Application;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Catalog.Api.Controllers;

/// <summary>
/// Tenant default masters (PROV-2). New tenants are seeded automatically by
/// the IdentityTenantCreated consumer; this endpoint backfills tenants
/// created before that consumer existed. Idempotent: existing UoM/tax-slab
/// codes are left untouched.
/// </summary>
[Route("api/tenant-defaults")]
public sealed class TenantDefaultsController : ApiControllerBase
{
    private readonly TenantDefaultsSeeder _seeder;

    public TenantDefaultsController(TenantDefaultsSeeder seeder)
    {
        _seeder = seeder;
    }

    [HttpPost("seed")]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<TenantDefaultsSeedResult>> Seed(CancellationToken ct)
    {
        return Ok(await _seeder.SeedAsync(ct));
    }
}
