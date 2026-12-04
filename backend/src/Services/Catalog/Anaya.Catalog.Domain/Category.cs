using Anaya.Shared.Kernel;

namespace Anaya.Catalog.Domain;

/// <summary>Product grouping, arranged in a tree of parent and child groups.</summary>
public sealed class Category : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public Guid? ParentId { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Category()
    {
    }

    private Category(string code, string name, Guid? parentId)
    {
        Id = Guid.NewGuid();
        Code = code;
        Name = name;
        ParentId = parentId;
    }

    public static Result<Category> Create(string code, string name, Guid? parentId)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<Category>.Failure(Errors.Validation("Category code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Category>.Failure(Errors.Validation("Category name is required."));
        }

        return Result<Category>.Success(new Category(code.Trim(), name.Trim(), parentId));
    }

    public Result Update(string name, Guid? parentId)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("Category name is required."));
        }

        Name = name.Trim();
        ParentId = parentId;
        return Result.Success();
    }
}
