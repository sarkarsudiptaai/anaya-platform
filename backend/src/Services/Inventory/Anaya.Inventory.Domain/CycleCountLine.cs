using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Domain;

/// <summary>
/// One line of a physical stock count: what the system says against what was
/// counted. <c>VarianceQty</c> is a database-generated column
/// (counted − system) — the DbContext must map it as computed, and no code
/// ever assigns it. A line's counted quantity can be corrected (recounted)
/// while its count is still open; once the count is posted the lines are
/// frozen.
/// </summary>
public sealed class CycleCountLine : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid CycleCountId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    public decimal SystemQty { get; private set; }
    public decimal CountedQty { get; private set; }
    public Guid? BatchId { get; private set; }
    public int RecountCount { get; private set; }
    public bool IsOutOfTolerance => Math.Abs(CountedQty - SystemQty) > Math.Max(2m, SystemQty * 0.05m);
    /// <summary>Database-generated: counted − system. Never set in code.</summary>
    public decimal VarianceQty { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private CycleCountLine()
    {
    }

    private CycleCountLine(Guid cycleCountId, Guid skuId, decimal systemQty, decimal countedQty)
    {
        Id = Guid.NewGuid();
        CycleCountId = cycleCountId;
        SkuId = skuId;
        SystemQty = systemQty;
        CountedQty = countedQty;
    }

    public static Result<CycleCountLine> Create(Guid cycleCountId, Guid skuId,
        decimal systemQty, decimal countedQty)
    {
        if (cycleCountId == Guid.Empty)
        {
            return Result<CycleCountLine>.Failure(Errors.Validation("CycleCountId is required."));
        }

        if (skuId == Guid.Empty)
        {
            return Result<CycleCountLine>.Failure(Errors.Validation("SkuId is required."));
        }

        if (systemQty < 0)
        {
            return Result<CycleCountLine>.Failure(Errors.Validation(
                "SystemQty must not be negative."));
        }

        if (countedQty < 0)
        {
            return Result<CycleCountLine>.Failure(Errors.Validation(
                "CountedQty must not be negative."));
        }

        return Result<CycleCountLine>.Success(new CycleCountLine(cycleCountId, skuId,
            systemQty, countedQty));
    }

    public Result Recount(decimal countedQty)
    {
        if (countedQty < 0)
        {
            return Result<CycleCountLine>.Failure(Errors.Validation(
                "CountedQty must not be negative."));
        }

        CountedQty = countedQty;
        RecountCount++;
        return Result.Success();
    }
    public void SetBatch(Guid? batchId) => BatchId = batchId;
}
