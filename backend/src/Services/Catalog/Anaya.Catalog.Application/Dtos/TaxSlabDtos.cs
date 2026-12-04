using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application;

public sealed record TaxSlabResponse(Guid Id, string Code, decimal? CgstRate, decimal? SgstRate,
    decimal? IgstRate, DateOnly? EffectiveFrom, DateOnly? EffectiveTo,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static TaxSlabResponse From(TaxSlab t) =>
        new(t.Id, t.Code, t.CgstRate, t.SgstRate, t.IgstRate, t.EffectiveFrom, t.EffectiveTo,
            t.CreatedAt, t.UpdatedAt, t.Version);
}

public sealed record CreateTaxSlabRequest(string Code, decimal? CgstRate, decimal? SgstRate,
    decimal? IgstRate, DateOnly? EffectiveFrom, DateOnly? EffectiveTo);
