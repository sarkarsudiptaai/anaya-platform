using Anaya.Shared.Kernel;

namespace Anaya.Production.Domain;

/// <summary>
/// Cost of one work order split into material, labour and overhead. One cost
/// record per work order. Total is always the sum of the three parts — it is
/// computed here, never supplied. Costing basis is WEIGHTED_AVERAGE per Gate G1.
/// v1 records costs as entered: an automatic material-cost roll-up from raw
/// material issues needs Inventory valuation and is a later step, not invented
/// here.
/// </summary>
public sealed class ProductionCost : IAuditable
{
    public const string WeightedAverage = "WEIGHTED_AVERAGE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid WoId { get; private set; }
    public decimal MaterialCost { get; private set; }
    public decimal LabourCost { get; private set; }
    public decimal OverheadCost { get; private set; }
    public decimal TotalCost { get; private set; }
    public string CostingBasis { get; private set; } = WeightedAverage;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private ProductionCost()
    {
    }

    private ProductionCost(Guid woId, decimal materialCost, decimal labourCost,
        decimal overheadCost, string costingBasis)
    {
        Id = Guid.NewGuid();
        WoId = woId;
        MaterialCost = materialCost;
        LabourCost = labourCost;
        OverheadCost = overheadCost;
        TotalCost = materialCost + labourCost + overheadCost;
        CostingBasis = costingBasis;
    }

    public static Result<ProductionCost> Create(Guid woId, decimal materialCost,
        decimal labourCost, decimal overheadCost, string? costingBasis)
    {
        if (woId == Guid.Empty)
        {
            return Result<ProductionCost>.Failure(Errors.Validation("WoId is required."));
        }

        if (materialCost < 0 || labourCost < 0 || overheadCost < 0)
        {
            return Result<ProductionCost>.Failure(Errors.Validation("Costs cannot be negative."));
        }

        return Result<ProductionCost>.Success(new ProductionCost(woId, materialCost,
            labourCost, overheadCost,
            string.IsNullOrWhiteSpace(costingBasis) ? WeightedAverage : costingBasis.Trim()));
    }

    public Result Update(decimal materialCost, decimal labourCost, decimal overheadCost)
    {
        if (materialCost < 0 || labourCost < 0 || overheadCost < 0)
        {
            return Result.Failure(Errors.Validation("Costs cannot be negative."));
        }

        MaterialCost = materialCost;
        LabourCost = labourCost;
        OverheadCost = overheadCost;
        TotalCost = materialCost + labourCost + overheadCost;
        return Result.Success();
    }
}
