using Anaya.Shared.Kernel;

namespace Anaya.Production.Domain;

// Slice 13 (E16.1–E16.4) — Production completion, deterministic engines.
// 17.8 subcontracting is still UNCONFIRMED by Babi: the flow below is the
// audit's standard-practice shape (material issue → challan/job-work →
// receipt + scrap/by-product → costing, with Inventory stock legs as
// outbox instructions), flagged reversible — it invents no vendor or GST
// filing behaviour; job-work GST fields are recorded, e-way/e-invoice
// remain NOT_CONFIGURED placeholders (Integration, Slice 14).
// RQ-06 variants / RQ-08 UoM landed in Slice 11 (Catalog); BOM lines keep
// their UoM id and MRP quantities are in BOM-line UoM (conversion is
// Catalog's UoM engine, not re-invented here).

/// <summary>One BOM edge for MRP explosion (multi-level, cycle-safe).</summary>
public sealed record BomEdge(Guid ParentSkuId, Guid ComponentSkuId, decimal QtyPerUnit,
    decimal ScrapPct);

public sealed record MaterialRequirement(Guid SkuId, decimal GrossQty, decimal NetQty,
    int Level, string Explain);

/// <summary>
/// MRP explosion (S-E16.2): demand for a finished SKU explodes through
/// BOM levels; scrap % inflates gross requirement; on-hand/allocated
/// netting produces net requirement (never negative). A BOM cycle is a
/// validation failure, never an infinite loop.
/// </summary>
public static class MrpEngine
{
    public static Result<IReadOnlyList<MaterialRequirement>> Explode(
        Guid fgSkuId, decimal demandQty, IReadOnlyList<BomEdge> edges,
        IReadOnlyDictionary<Guid, decimal>? availableBySku = null)
    {
        if (fgSkuId == Guid.Empty || demandQty <= 0)
            return Result<IReadOnlyList<MaterialRequirement>>.Failure(Errors.Validation(
                "FgSkuId and a positive demand qty are required."));
        var byParent = edges.GroupBy(e => e.ParentSkuId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var gross = new Dictionary<Guid, (decimal Qty, int Level)>();
        var stack = new Stack<(Guid Sku, decimal Qty, int Level, HashSet<Guid> Path)>();
        stack.Push((fgSkuId, demandQty, 0, new HashSet<Guid> { fgSkuId }));
        while (stack.Count > 0)
        {
            var (sku, qty, level, path) = stack.Pop();
            if (!byParent.TryGetValue(sku, out var children)) continue;
            foreach (var edge in children)
            {
                if (edge.QtyPerUnit <= 0 || edge.ScrapPct is < 0 or >= 100)
                    return Result<IReadOnlyList<MaterialRequirement>>.Failure(
                        Errors.Validation(
                            $"BOM edge {edge.ParentSkuId}->{edge.ComponentSkuId}: " +
                            "QtyPerUnit must be > 0 and ScrapPct 0..99."));
                if (path.Contains(edge.ComponentSkuId))
                    return Result<IReadOnlyList<MaterialRequirement>>.Failure(
                        Errors.Validation(
                            $"BOM cycle detected at SKU {edge.ComponentSkuId}; fix the BOM."));
                var need = qty * edge.QtyPerUnit / (1m - edge.ScrapPct / 100m);
                var cur = gross.TryGetValue(edge.ComponentSkuId, out var v) ? v : (Qty: 0m, Level: level + 1);
                gross[edge.ComponentSkuId] = (cur.Qty + need, Math.Min(cur.Level, level + 1));
                stack.Push((edge.ComponentSkuId, need, level + 1,
                    new HashSet<Guid>(path) { edge.ComponentSkuId }));
            }
        }
        var result = gross.Select(kv =>
        {
            var available = availableBySku?.GetValueOrDefault(kv.Key) ?? 0m;
            var net = Math.Max(0m, kv.Value.Qty - available);
            return new MaterialRequirement(kv.Key, Round(kv.Value.Qty), Round(net),
                kv.Value.Level,
                $"gross {Round(kv.Value.Qty)} (incl. scrap) − available {available} = net {Round(net)}");
        }).OrderBy(r => r.Level).ThenBy(r => r.SkuId).ToList();
        return Result<IReadOnlyList<MaterialRequirement>>.Success(result);
    }

    public static decimal Round(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);
}

/// <summary>Routing operation on a work order (S-E16.3): sequence, work
/// centre, standard minutes; WIP moves operation by operation.</summary>
public sealed class RoutingOperation : IAuditable
{
    public const string Pending = "PENDING";
    public const string InProgress = "IN_PROGRESS";
    public const string Completed = "COMPLETED";
    public const string Skipped = "SKIPPED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid WorkOrderId { get; private set; }
    public int Sequence { get; private set; }
    public Guid WorkCentreId { get; private set; }
    public string OperationName { get; private set; } = string.Empty;
    public decimal StandardMinutesPerUnit { get; private set; }
    public decimal QtyCompleted { get; private set; }
    public decimal QtyScrapped { get; private set; }
    public string Status { get; private set; } = Pending;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private RoutingOperation() { }

    public static Result<RoutingOperation> Create(Guid workOrderId, int sequence,
        Guid workCentreId, string name, decimal standardMinutesPerUnit)
    {
        if (workOrderId == Guid.Empty || workCentreId == Guid.Empty || sequence < 1
            || string.IsNullOrWhiteSpace(name) || standardMinutesPerUnit < 0)
            return Result<RoutingOperation>.Failure(Errors.Validation(
                "WorkOrderId, WorkCentreId, Sequence >= 1, name and minutes >= 0 required."));
        return Result<RoutingOperation>.Success(new RoutingOperation
        {
            Id = Guid.NewGuid(), WorkOrderId = workOrderId, Sequence = sequence,
            WorkCentreId = workCentreId, OperationName = name.Trim(),
            StandardMinutesPerUnit = standardMinutesPerUnit,
        });
    }

    public Result Start()
    {
        if (Status != Pending)
            return Result.Failure(Errors.Validation("Only a PENDING operation can start."));
        Status = InProgress; return Result.Success();
    }

    /// <summary>Records WIP completion; completing the planned qty closes the operation.</summary>
    public Result RecordProgress(decimal qtyCompleted, decimal qtyScrapped, decimal plannedQty)
    {
        if (Status is not (Pending or InProgress))
            return Result.Failure(Errors.Validation(
                "Progress can only be recorded on a PENDING/IN_PROGRESS operation."));
        if (qtyCompleted < 0 || qtyScrapped < 0)
            return Result.Failure(Errors.Validation("Quantities cannot be negative."));
        QtyCompleted += qtyCompleted; QtyScrapped += qtyScrapped;
        Status = QtyCompleted + QtyScrapped >= plannedQty && plannedQty > 0
            ? Completed : InProgress;
        return Result.Success();
    }
}

public sealed record CapacityLoad(Guid WorkCentreId, decimal RequiredMinutes,
    decimal AvailableMinutes, decimal LoadPct, bool Overloaded);

/// <summary>Work-centre capacity/load (S-E16.3): required minutes from
/// routing standards vs calendar capacity; CalendarJson working-days are
/// parsed by the caller into available minutes (explicit, not guessed).</summary>
public static class CapacityEngine
{
    public static CapacityLoad Load(Guid workCentreId, decimal plannedQty,
        decimal standardMinutesPerUnit, decimal capacityPerDay, int workingDays,
        decimal minutesPerDay = 480m)
    {
        var required = plannedQty * standardMinutesPerUnit;
        // CapacityPerDay is units/day when set; minutes capacity is the
        // calendar bound. The tighter bound governs, stated in LoadPct.
        var minuteCapacity = minutesPerDay * Math.Max(0, workingDays);
        var unitCapacityMinutes = capacityPerDay > 0 && standardMinutesPerUnit > 0
            ? capacityPerDay * Math.Max(0, workingDays) * standardMinutesPerUnit
            : decimal.MaxValue;
        var available = Math.Min(minuteCapacity, unitCapacityMinutes);
        var pct = available <= 0 ? (required > 0 ? 999m : 0m)
            : Math.Round(required / available * 100m, 2, MidpointRounding.AwayFromZero);
        return new CapacityLoad(workCentreId, MrpEngine.Round(required),
            MrpEngine.Round(available), pct, pct > 100m);
    }
}

/// <summary>
/// Subcontracting stock leg (S-E16.1, 17.8 unconfirmed — standard shape):
/// material issued to the job worker, FG/scrap/by-product received back.
/// Each leg is recorded here and emitted as an Inventory instruction;
/// quantities can never be received beyond issued + tolerance 0.
/// </summary>
public sealed class SubcontractLeg : IAuditable
{
    public const string MaterialIssue = "MATERIAL_ISSUE";
    public const string FgReceipt = "FG_RECEIPT";
    public const string ScrapReceipt = "SCRAP_RECEIPT";
    public const string ByProductReceipt = "BYPRODUCT_RECEIPT";
    public const string MaterialReturn = "MATERIAL_RETURN";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SubcontractOrderId { get; private set; }
    public string LegKind { get; private set; } = MaterialIssue;
    public Guid SkuId { get; private set; }
    public Guid StoreId { get; private set; }
    public decimal Qty { get; private set; }
    public string? ChallanNumber { get; private set; }
    public decimal? JobWorkCharge { get; private set; }
    public decimal? GstRatePct { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private SubcontractLeg() { }

    public static Result<SubcontractLeg> Create(Guid orderId, string legKind, Guid skuId,
        Guid storeId, decimal qty, string? challanNumber, decimal? jobWorkCharge,
        decimal? gstRatePct)
    {
        if (orderId == Guid.Empty || skuId == Guid.Empty || storeId == Guid.Empty || qty <= 0)
            return Result<SubcontractLeg>.Failure(Errors.Validation(
                "Order, SKU, store and a positive qty are required."));
        if (legKind is not (MaterialIssue or FgReceipt or ScrapReceipt
            or ByProductReceipt or MaterialReturn))
            return Result<SubcontractLeg>.Failure(Errors.Validation(
                "LegKind must be MATERIAL_ISSUE, FG_RECEIPT, SCRAP_RECEIPT, " +
                "BYPRODUCT_RECEIPT or MATERIAL_RETURN."));
        if (legKind == MaterialIssue && string.IsNullOrWhiteSpace(challanNumber))
            return Result<SubcontractLeg>.Failure(Errors.Validation(
                "Material issue to a job worker needs a challan number (17.8 standard shape)."));
        if (gstRatePct is < 0 or > 100)
            return Result<SubcontractLeg>.Failure(Errors.Validation("GstRatePct must be 0..100."));
        return Result<SubcontractLeg>.Success(new SubcontractLeg
        {
            Id = Guid.NewGuid(), SubcontractOrderId = orderId, LegKind = legKind,
            SkuId = skuId, StoreId = storeId, Qty = qty,
            ChallanNumber = challanNumber?.Trim(), JobWorkCharge = jobWorkCharge,
            GstRatePct = gstRatePct,
        });
    }
}

public sealed record CostVariance(decimal StandardTotal, decimal ActualTotal,
    decimal Variance, decimal VariancePct, decimal UnitCostActual,
    IReadOnlyList<(string Component, decimal Standard, decimal Actual, decimal Variance)> Lines);

/// <summary>
/// Cost variance (S-E16.4): standard vs actual material/labour/overhead
/// roll-up at WO close. Actual unit cost feeds Finance valuation / K06 —
/// unknown actuals are refused by the caller, never silent-zero.
/// </summary>
public static class CostVarianceEngine
{
    public static Result<CostVariance> Compute(
        (decimal Material, decimal Labour, decimal Overhead) standard,
        (decimal Material, decimal Labour, decimal Overhead) actual, decimal qtyProduced)
    {
        if (qtyProduced <= 0)
            return Result<CostVariance>.Failure(Errors.Validation(
                "QtyProduced must be > 0 to cost a work order."));
        if (standard.Material < 0 || standard.Labour < 0 || standard.Overhead < 0
            || actual.Material < 0 || actual.Labour < 0 || actual.Overhead < 0)
            return Result<CostVariance>.Failure(Errors.Validation("Costs cannot be negative."));
        var lines = new List<(string, decimal, decimal, decimal)>
        {
            ("MATERIAL", standard.Material, actual.Material, actual.Material - standard.Material),
            ("LABOUR", standard.Labour, actual.Labour, actual.Labour - standard.Labour),
            ("OVERHEAD", standard.Overhead, actual.Overhead, actual.Overhead - standard.Overhead),
        };
        var stdTotal = lines.Sum(l => l.Item2);
        var actTotal = lines.Sum(l => l.Item3);
        var variance = actTotal - stdTotal;
        return Result<CostVariance>.Success(new CostVariance(
            Round2(stdTotal), Round2(actTotal), Round2(variance),
            stdTotal == 0 ? 0 : Math.Round(variance / stdTotal * 100m, 2,
                MidpointRounding.AwayFromZero),
            Math.Round(actTotal / qtyProduced, 4, MidpointRounding.AwayFromZero), lines));
    }

    private static decimal Round2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}

/// <summary>Production actual for Planning (S-E16.2): WO output recorded
/// once per document key; Planning consumes it as demand/supply actual.</summary>
public sealed class ProductionActual : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid WorkOrderId { get; private set; }
    public Guid FgSkuId { get; private set; }
    public string Period { get; private set; } = string.Empty;
    public decimal QtyProduced { get; private set; }
    public decimal QtyScrapped { get; private set; }
    public string SourceDocumentKey { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private ProductionActual() { }

    public static Result<ProductionActual> Create(Guid workOrderId, Guid fgSkuId,
        string period, decimal qtyProduced, decimal qtyScrapped, string sourceDocumentKey)
    {
        if (workOrderId == Guid.Empty || fgSkuId == Guid.Empty
            || string.IsNullOrWhiteSpace(period) || qtyProduced < 0 || qtyScrapped < 0
            || string.IsNullOrWhiteSpace(sourceDocumentKey))
            return Result<ProductionActual>.Failure(Errors.Validation(
                "Work order, FG SKU, period, non-negative quantities and document key required."));
        return Result<ProductionActual>.Success(new ProductionActual
        {
            Id = Guid.NewGuid(), WorkOrderId = workOrderId, FgSkuId = fgSkuId,
            Period = period.Trim(), QtyProduced = qtyProduced,
            QtyScrapped = qtyScrapped, SourceDocumentKey = sourceDocumentKey.Trim(),
        });
    }
}
