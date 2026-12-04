using Anaya.Production.Domain;

namespace Anaya.Production.Application;

public sealed record ProductionCostResponse(Guid Id, Guid WoId,
    decimal MaterialCost, decimal LabourCost, decimal OverheadCost, decimal TotalCost,
    string CostingBasis, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ProductionCostResponse From(ProductionCost c) =>
        new(c.Id, c.WoId, c.MaterialCost, c.LabourCost, c.OverheadCost, c.TotalCost,
            c.CostingBasis, c.CreatedAt, c.UpdatedAt, c.Version);
}

public sealed record RecordProductionCostRequest(Guid WoId,
    decimal MaterialCost, decimal LabourCost, decimal OverheadCost, string? CostingBasis);

public sealed record UpdateProductionCostRequest(
    decimal MaterialCost, decimal LabourCost, decimal OverheadCost);
