using Anaya.Shared.Kernel;

namespace Anaya.Catalog.Domain;

/// <summary>Unit of measure, with conversion to a base unit where one applies.</summary>
public sealed class Uom : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public bool IsBase { get; private set; }
    public Guid? BaseUomId { get; private set; }
    public decimal? ConversionFactor { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Uom()
    {
    }

    private Uom(string code, string name, bool isBase, Guid? baseUomId, decimal? conversionFactor)
    {
        Id = Guid.NewGuid();
        Code = code;
        Name = name;
        IsBase = isBase;
        BaseUomId = baseUomId;
        ConversionFactor = conversionFactor;
    }

    public static Result<Uom> Create(string code, string name, bool isBase, Guid? baseUomId, decimal? conversionFactor)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<Uom>.Failure(Errors.Validation("UoM code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Uom>.Failure(Errors.Validation("UoM name is required."));
        }

        if (baseUomId.HasValue && conversionFactor is <= 0)
        {
            return Result<Uom>.Failure(Errors.Validation("Conversion factor must be greater than zero when a base UoM is given."));
        }

        return Result<Uom>.Success(new Uom(code.Trim(), name.Trim(), isBase, baseUomId, conversionFactor));
    }

    public Result Update(string name, bool isBase, Guid? baseUomId, decimal? conversionFactor)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("UoM name is required."));
        }

        if (baseUomId.HasValue && conversionFactor is <= 0)
        {
            return Result.Failure(Errors.Validation("Conversion factor must be greater than zero when a base UoM is given."));
        }

        Name = name.Trim();
        IsBase = isBase;
        BaseUomId = baseUomId;
        ConversionFactor = conversionFactor;
        return Result.Success();
    }
}
