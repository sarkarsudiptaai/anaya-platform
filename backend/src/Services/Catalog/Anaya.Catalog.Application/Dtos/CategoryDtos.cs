using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application;

public sealed record CategoryResponse(Guid Id, string Code, string Name, Guid? ParentId,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static CategoryResponse From(Category c) =>
        new(c.Id, c.Code, c.Name, c.ParentId, c.CreatedAt, c.UpdatedAt, c.Version);
}

public sealed record CreateCategoryRequest(string Code, string Name, Guid? ParentId);

public sealed record UpdateCategoryRequest(string Name, Guid? ParentId);
