using Anaya.Production.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Production.Application.Engines;

// Slice 13 (S-E16.1–S-E16.4): MRP explosion from BOM+demand, routing/WIP +
// capacity load, subcontracting legs with Inventory instructions (17.8
// unconfirmed — standard shape, flagged), cost variance at WO close,
// production actuals for Planning. Deterministic; no vendor invented.

public sealed record MrpRequest(Guid FgSkuId, decimal DemandQty,
    IReadOnlyDictionary<Guid, decimal>? AvailableBySku);
public sealed record RoutingRequest(Guid WorkOrderId, int Sequence, Guid WorkCentreId,
    string OperationName, decimal StandardMinutesPerUnit);
public sealed record RoutingProgressRequest(decimal QtyCompleted, decimal QtyScrapped,
    decimal PlannedQty);
public sealed record SubcontractLegRequest(string LegKind, Guid SkuId, Guid StoreId,
    decimal Qty, string? ChallanNumber, decimal? JobWorkCharge, decimal? GstRatePct);
public sealed record CostVarianceRequest(decimal StdMaterial, decimal StdLabour,
    decimal StdOverhead, decimal ActMaterial, decimal ActLabour, decimal ActOverhead,
    decimal QtyProduced);
public sealed record ProductionActualRequest(Guid WorkOrderId, Guid FgSkuId, string Period,
    decimal QtyProduced, decimal QtyScrapped, string SourceDocumentKey);

public sealed class ProductionEnginesService
{
    private readonly IProductionDbContext _db;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ProductionEnginesService(IProductionDbContext db, IOutboxWriter outbox,
        ITenantProvider tenant)
    { _db = db; _outbox = outbox; _tenant = tenant; }

    /// <summary>MRP explosion over the tenant's BOMs (active versions).</summary>
    public async Task<Result<object>> MrpAsync(MrpRequest r, CancellationToken ct)
    {
        var boms = await _db.Boms.ToListAsync(ct);
        var lines = await _db.BomLines.ToListAsync(ct);
        var fgByBom = boms.ToDictionary(b => b.Id, b => b.FgSkuId);
        var edges = lines.Where(l => fgByBom.ContainsKey(l.BomId))
            .Select(l => new BomEdge(fgByBom[l.BomId], l.RawSkuId, l.QtyPerUnit,
                l.ScrapPct ?? 0m)).ToList();
        var exploded = MrpEngine.Explode(r.FgSkuId, r.DemandQty, edges, r.AvailableBySku);
        if (exploded.IsFailure) return Result<object>.Failure(exploded.Error!);
        return Result<object>.Success(new
        {
            r.FgSkuId, r.DemandQty,
            requirements = exploded.Value!.Select(x => new
            { x.SkuId, x.GrossQty, x.NetQty, x.Level, x.Explain }).ToList(),
        });
    }

    public async Task<Result<object>> AddRoutingAsync(RoutingRequest r, CancellationToken ct)
    {
        var created = RoutingOperation.Create(r.WorkOrderId, r.Sequence, r.WorkCentreId,
            r.OperationName, r.StandardMinutesPerUnit);
        if (created.IsFailure) return Result<object>.Failure(created.Error!);
        _db.RoutingOperations.Add(created.Value!);
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(RoutingView(created.Value!));
    }

    public async Task<Result<object>> RoutingProgressAsync(Guid id,
        RoutingProgressRequest r, CancellationToken ct)
    {
        var op = await _db.RoutingOperations.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (op is null) return Result<object>.Failure(Errors.NotFound("Routing operation"));
        var result = op.RecordProgress(r.QtyCompleted, r.QtyScrapped, r.PlannedQty);
        if (result.IsFailure) return Result<object>.Failure(result.Error!);
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(RoutingView(op));
    }

    public async Task<IReadOnlyList<object>> RoutingForWorkOrderAsync(Guid workOrderId,
        CancellationToken ct) =>
        (await _db.RoutingOperations.Where(x => x.WorkOrderId == workOrderId)
            .OrderBy(x => x.Sequence).ToListAsync(ct))
        .Select(x => (object)RoutingView(x)).ToList();

    private static object RoutingView(RoutingOperation o) => new
    {
        o.Id, o.WorkOrderId, o.Sequence, o.WorkCentreId, o.OperationName,
        o.StandardMinutesPerUnit, o.QtyCompleted, o.QtyScrapped, o.Status,
    };

    /// <summary>Capacity board: load per work centre from open routing ops.</summary>
    public async Task<IReadOnlyList<object>> CapacityBoardAsync(decimal plannedQty,
        int workingDays, CancellationToken ct)
    {
        var centres = await _db.WorkCentres.ToListAsync(ct);
        var ops = await _db.RoutingOperations
            .Where(x => x.Status != RoutingOperation.Completed).ToListAsync(ct);
        return centres.Select(c =>
        {
            var minutes = ops.Where(o => o.WorkCentreId == c.Id)
                .Sum(o => o.StandardMinutesPerUnit);
            var load = CapacityEngine.Load(c.Id, plannedQty, minutes,
                c.CapacityPerDay ?? 0m, workingDays);
            return (object)new
            {
                workCentreId = c.Id, c.Code, c.Name, load.RequiredMinutes,
                load.AvailableMinutes, load.LoadPct, load.Overloaded,
            };
        }).ToList();
    }

    /// <summary>Subcontract leg + Inventory stock instruction (S-E16.1).
    /// Receipts cannot exceed material issued for the order (tolerance 0).</summary>
    public async Task<Result<object>> AddSubcontractLegAsync(Guid orderId,
        SubcontractLegRequest r, CancellationToken ct)
    {
        var order = await _db.SubcontractOrders.FirstOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null)
            return Result<object>.Failure(Errors.NotFound("Subcontract order"));
        var created = SubcontractLeg.Create(orderId, r.LegKind, r.SkuId, r.StoreId, r.Qty,
            r.ChallanNumber, r.JobWorkCharge, r.GstRatePct);
        if (created.IsFailure) return Result<object>.Failure(created.Error!);
        if (r.LegKind is SubcontractLeg.FgReceipt or SubcontractLeg.ScrapReceipt
            or SubcontractLeg.ByProductReceipt or SubcontractLeg.MaterialReturn)
        {
            var issued = await _db.SubcontractLegs
                .Where(x => x.SubcontractOrderId == orderId
                    && x.LegKind == SubcontractLeg.MaterialIssue)
                .SumAsync(x => (decimal?)x.Qty, ct) ?? 0m;
            var received = await _db.SubcontractLegs
                .Where(x => x.SubcontractOrderId == orderId
                    && x.LegKind != SubcontractLeg.MaterialIssue)
                .SumAsync(x => (decimal?)x.Qty, ct) ?? 0m;
            if (received + r.Qty > issued)
                return Result<object>.Failure(Errors.Conflict(
                    $"Receipt {received + r.Qty} exceeds material issued {issued} " +
                    "for this subcontract order (17.8 standard shape, tolerance 0)."));
        }
        _db.SubcontractLegs.Add(created.Value!);
        await _outbox.AddAsync("SubcontractOrder", orderId, "SubcontractStockLegInstructed",
            new
            {
                TenantId = _tenant.TenantId, SubcontractOrderId = orderId,
                created.Value!.LegKind, created.Value.SkuId, created.Value.StoreId,
                created.Value.Qty, created.Value.ChallanNumber,
                OccurredAt = DateTimeOffset.UtcNow,
            }, ct);
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(new
        {
            id = created.Value!.Id, created.Value.LegKind, created.Value.Qty,
            note = "Inventory instruction emitted; job-work GST recorded, " +
                   "e-way/e-invoice NOT_CONFIGURED (Slice 14). 17.8 unconfirmed.",
        });
    }

    public async Task<IReadOnlyList<object>> SubcontractLegsAsync(Guid orderId,
        CancellationToken ct) =>
        (await _db.SubcontractLegs.Where(x => x.SubcontractOrderId == orderId)
            .OrderBy(x => x.CreatedAt).ToListAsync(ct))
        .Select(x => (object)new
        {
            x.Id, x.LegKind, x.SkuId, x.StoreId, x.Qty, x.ChallanNumber,
            x.JobWorkCharge, x.GstRatePct,
        }).ToList();

    /// <summary>WO close costing: variance computed, actual unit cost emitted
    /// for Finance valuation / K06 (S-E16.4).</summary>
    public async Task<Result<object>> CostVarianceAsync(Guid workOrderId,
        CostVarianceRequest r, CancellationToken ct)
    {
        var wo = await _db.WorkOrders.FirstOrDefaultAsync(x => x.Id == workOrderId, ct);
        if (wo is null) return Result<object>.Failure(Errors.NotFound("Work order"));
        var computed = CostVarianceEngine.Compute(
            (r.StdMaterial, r.StdLabour, r.StdOverhead),
            (r.ActMaterial, r.ActLabour, r.ActOverhead), r.QtyProduced);
        if (computed.IsFailure) return Result<object>.Failure(computed.Error!);
        var cost = ProductionCost.Create(workOrderId, r.ActMaterial, r.ActLabour,
            r.ActOverhead, null);
        if (cost.IsFailure) return Result<object>.Failure(cost.Error!);
        _db.ProductionCosts.Add(cost.Value!);
        await _outbox.AddAsync("WorkOrder", workOrderId, "ProductionCostVarianceComputed",
            new
            {
                TenantId = _tenant.TenantId, WorkOrderId = workOrderId,
                computed.Value!.StandardTotal, computed.Value.ActualTotal,
                computed.Value.Variance, computed.Value.UnitCostActual,
                r.QtyProduced, OccurredAt = DateTimeOffset.UtcNow,
            }, ct);
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(new
        {
            computed.Value.StandardTotal, computed.Value.ActualTotal,
            computed.Value.Variance, computed.Value.VariancePct,
            computed.Value.UnitCostActual,
            lines = computed.Value.Lines.Select(l => new
            { component = l.Component, standard = l.Standard, actual = l.Actual, variance = l.Variance }),
        });
    }

    /// <summary>Production actual → Planning feed (S-E16.2), idempotent.</summary>
    public async Task<Result<object>> RecordActualAsync(ProductionActualRequest r,
        CancellationToken ct)
    {
        var created = ProductionActual.Create(r.WorkOrderId, r.FgSkuId, r.Period,
            r.QtyProduced, r.QtyScrapped, r.SourceDocumentKey);
        if (created.IsFailure) return Result<object>.Failure(created.Error!);
        if (await _db.ProductionActuals.AnyAsync(
                x => x.SourceDocumentKey == created.Value!.SourceDocumentKey, ct))
            return Result<object>.Success(new { recorded = false, duplicate = true });
        _db.ProductionActuals.Add(created.Value!);
        await _outbox.AddAsync("WorkOrder", r.WorkOrderId, "ProductionActualRecorded",
            new
            {
                TenantId = _tenant.TenantId, r.WorkOrderId, r.FgSkuId, r.Period,
                r.QtyProduced, r.QtyScrapped, OccurredAt = DateTimeOffset.UtcNow,
            }, ct);
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(new { recorded = true, id = created.Value!.Id });
    }
}
