using Anaya.Shared.Kernel;

namespace Anaya.Catalog.Domain;

/// <summary>A group of product variants, such as sizes or flavours of one product. RQ-06: structure only.</summary>
public sealed class VariantGroup : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private VariantGroup()
    {
    }

    private VariantGroup(string name, string? description)
    {
        Id = Guid.NewGuid();
        Name = name;
        Description = description;
    }

    public static Result<VariantGroup> Create(string name, string? description)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<VariantGroup>.Failure(Errors.Validation("Variant group name is required."));
        }

        return Result<VariantGroup>.Success(new VariantGroup(name.Trim(),
            string.IsNullOrWhiteSpace(description) ? null : description.Trim()));
    }
}
