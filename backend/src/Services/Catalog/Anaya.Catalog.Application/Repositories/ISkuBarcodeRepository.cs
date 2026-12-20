using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application.Repositories;

/// <summary>Barcode register (S-E6.2). Tenant-wide barcode uniqueness is
/// checked with <c>ExistsAsync</c> and backstopped by the DB unique index.</summary>
public interface ISkuBarcodeRepository : IRepository<SkuBarcode> { }
