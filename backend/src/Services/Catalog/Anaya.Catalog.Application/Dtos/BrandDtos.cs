using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application;

public sealed record BrandResponse(Guid Id, string Name,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static BrandResponse From(Brand b) =>
        new(b.Id, b.Name, b.CreatedAt, b.UpdatedAt, b.Version);
}

public sealed record CreateBrandRequest(string Name);

public sealed record UpdateBrandRequest(string Name);
