using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Catalog.Application;

/// <summary>What one seeding pass created vs found already present.</summary>
public sealed record TenantDefaultsSeedResult(
    IReadOnlyList<string> Created, IReadOnlyList<string> AlreadyPresent);

/// <summary>
/// Default masters every new tenant starts with (gap scan 2027-01-02,
/// PROV-2): base UoMs and the standard India GST slabs, so the owner can
/// create the first product without hand-creating masters in the wizard.
/// Idempotent — existing codes are left untouched, so the
/// IdentityTenantCreated consumer can be redelivered safely and existing
/// tenants can backfill via POST /api/tenant-defaults/seed. Runs inside
/// the caller's tenant scope (query filters + tenant stamping apply).
/// Slabs carry no effective-from: they apply until the owner end-dates or
/// replaces them. Rates are defaults, not tax advice.
/// </summary>
public sealed class TenantDefaultsSeeder
{
    public static readonly (string Code, string Name)[] DefaultUoms =
    {
        ("PCS", "Pieces"),
        ("KG", "Kilograms"),
        ("LTR", "Litres"),
    };

    /// <summary>Code, CGST, SGST, IGST (percent).</summary>
    public static readonly (string Code, decimal Cgst, decimal Sgst, decimal Igst)[] DefaultTaxSlabs =
    {
        ("GST-0", 0m, 0m, 0m),
        ("GST-5", 2.5m, 2.5m, 5m),
        ("GST-12", 6m, 6m, 12m),
        ("GST-18", 9m, 9m, 18m),
        ("GST-28", 14m, 14m, 28m),
    };

    private readonly IUomRepository _uoms;
    private readonly ITaxSlabRepository _taxSlabs;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public TenantDefaultsSeeder(IUomRepository uoms, ITaxSlabRepository taxSlabs,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _uoms = uoms;
        _taxSlabs = taxSlabs;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<TenantDefaultsSeedResult> SeedAsync(CancellationToken ct = default)
    {
        var created = new List<string>();
        var present = new List<string>();

        foreach (var (code, name) in DefaultUoms)
        {
            if (await _uoms.ExistsAsync(u => u.Code == code, ct))
            {
                present.Add($"uom:{code}");
                continue;
            }

            var uom = Domain.Uom.Create(code, name, isBase: true, null, null).Value!;
            _uoms.Add(uom);
            await _outbox.AddAsync("Uom", uom.Id, nameof(CatalogUomCreated),
                new CatalogUomCreated(_tenant.TenantId, uom.Id, uom.Code, DateTimeOffset.UtcNow), ct);
            created.Add($"uom:{code}");
        }

        foreach (var (code, cgst, sgst, igst) in DefaultTaxSlabs)
        {
            if (await _taxSlabs.ExistsAsync(t => t.Code == code, ct))
            {
                present.Add($"tax-slab:{code}");
                continue;
            }

            var slab = Domain.TaxSlab.Create(code, cgst, sgst, igst, null, null).Value!;
            _taxSlabs.Add(slab);
            await _outbox.AddAsync("TaxSlab", slab.Id, nameof(CatalogTaxSlabCreated),
                new CatalogTaxSlabCreated(_tenant.TenantId, slab.Id, slab.Code,
                    slab.CgstRate, slab.SgstRate, slab.IgstRate, slab.EffectiveFrom,
                    slab.EffectiveTo, DateTimeOffset.UtcNow), ct);
            created.Add($"tax-slab:{code}");
        }

        if (created.Count > 0)
        {
            await _uow.SaveChangesAsync(ct);
        }

        return new TenantDefaultsSeedResult(created, present);
    }
}
