using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application;

public sealed record SkuResponse(Guid Id, string SkuCode, string Name, Guid CategoryId,
    Guid? BrandId, Guid BaseUomId, string MakeOrBuy, string? HsnCode, string? Barcode,
    bool IsActive, string? PluCode,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version,
    // Slice A additive: ACTIVE | DISCONTINUED | DRAFT (Slice 11 lifecycle).
    string LifecycleStatus = "ACTIVE")
{
    public static SkuResponse From(Sku s) =>
        new(s.Id, s.SkuCode, s.Name, s.CategoryId, s.BrandId, s.BaseUomId, s.MakeOrBuy,
            s.HsnCode, s.Barcode, s.IsActive, s.PluCode, s.CreatedAt, s.UpdatedAt, s.Version,
            s.LifecycleStatus);
}

public sealed record CreateSkuRequest(string SkuCode, string Name, Guid CategoryId,
    Guid? BrandId, Guid BaseUomId, string MakeOrBuy, string? HsnCode, string? Barcode, string? PluCode = null);

public sealed record UpdateSkuRequest(string Name, Guid CategoryId,
    Guid? BrandId, Guid BaseUomId, string MakeOrBuy, string? HsnCode, string? Barcode, string? PluCode = null);

public sealed record SkuUomConversionResponse(Guid Id, Guid SkuId, Guid FromUomId,
    Guid ToUomId, decimal Factor, DateTimeOffset CreatedAt)
{
    public static SkuUomConversionResponse From(SkuUomConversion c) =>
        new(c.Id, c.SkuId, c.FromUomId, c.ToUomId, c.Factor, c.CreatedAt);
}

public sealed record CreateSkuUomConversionRequest(Guid FromUomId, Guid ToUomId, decimal Factor);

/// <summary>Barcode register row (Slice 7, S-E6.2).</summary>
public sealed record SkuBarcodeResponse(Guid Id, Guid SkuId, string Barcode,
    string Kind, decimal QtyMultiplier, string? UomCode, bool IsActive,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static SkuBarcodeResponse From(SkuBarcode b) => new(b.Id, b.SkuId,
        b.Barcode, b.Kind, b.QtyMultiplier, b.UomCode, b.IsActive,
        b.CreatedAt, b.UpdatedAt, b.Version);
}

public sealed record CreateSkuBarcodeRequest(string Barcode, string Kind,
    decimal QtyMultiplier = 1m, string? UomCode = null);
