using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application;

public sealed record UomResponse(Guid Id, string Code, string Name, bool IsBase,
    Guid? BaseUomId, decimal? ConversionFactor,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static UomResponse From(Uom u) =>
        new(u.Id, u.Code, u.Name, u.IsBase, u.BaseUomId, u.ConversionFactor,
            u.CreatedAt, u.UpdatedAt, u.Version);
}

public sealed record CreateUomRequest(string Code, string Name, bool IsBase,
    Guid? BaseUomId, decimal? ConversionFactor);

public sealed record UpdateUomRequest(string Name, bool IsBase,
    Guid? BaseUomId, decimal? ConversionFactor);
