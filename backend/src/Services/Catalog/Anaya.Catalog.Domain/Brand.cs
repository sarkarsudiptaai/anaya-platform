using Anaya.Shared.Kernel;

namespace Anaya.Catalog.Domain;

/// <summary>Product brand sold by the business.</summary>
public sealed class Brand : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Name { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Brand()
    {
    }

    private Brand(string name)
    {
        Id = Guid.NewGuid();
        Name = name;
    }

    public static Result<Brand> Create(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Brand>.Failure(Errors.Validation("Brand name is required."));
        }

        return Result<Brand>.Success(new Brand(name.Trim()));
    }

    public Result Update(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("Brand name is required."));
        }

        Name = name.Trim();
        return Result.Success();
    }
}
