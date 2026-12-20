using Anaya.Catalog.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Application;

/// <summary>
/// The slice of the catalog DbContext the application services need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>CatalogDbContext</c> implements this interface, and a
/// Application -&gt; Infrastructure project reference would be circular.
/// </summary>
public interface ICatalogDbContext
{
    DbSet<Category> Categories { get; }
    DbSet<Brand> Brands { get; }
    DbSet<Uom> Uoms { get; }
    DbSet<Sku> Skus { get; }
    DbSet<SkuBarcode> SkuBarcodes { get; }
    DbSet<SkuUomConversion> SkuUomConversions { get; }
    DbSet<VariantGroup> VariantGroups { get; }
    DbSet<SkuVariant> SkuVariants { get; }
    DbSet<TaxSlab> TaxSlabs { get; }
    DbSet<HsnMaster> HsnMasters { get; }
    DbSet<AttributeDefinition> AttributeDefinitions { get; }
    DbSet<AttributeValue> AttributeValues { get; }
    DbSet<HsnTenantRate> HsnTenantRates { get; }
    DbSet<SkuUomPolicy> SkuUomPolicies { get; }
    DbSet<SkuMedia> SkuMedias { get; }
    DbSet<KitComponent> KitComponents { get; }
    DbSet<SkuSubstitute> SkuSubstitutes { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
