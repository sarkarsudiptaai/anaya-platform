using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Infrastructure.Repositories;

/// <summary>Aggregate repository for the barcode register (S-E6.2).</summary>
public sealed class SkuBarcodeRepository : EfRepository<SkuBarcode>, ISkuBarcodeRepository
{
    public SkuBarcodeRepository(CatalogDbContext db) : base(db) { }
}
