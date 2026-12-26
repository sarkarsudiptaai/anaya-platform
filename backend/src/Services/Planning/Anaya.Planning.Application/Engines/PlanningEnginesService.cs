using System.Text.Json;
using Anaya.Planning.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Planning.Application.Engines;

// Slice 13 (S-E14.1–S-E14.4): deterministic planning engines over recorded
// actuals. Forecast qty is computed by explicit rules, never caller-stated
// and never model-generated. Replenishment output stays PENDING for human
// approval; OTB commitments are WARN/BLOCK checked before recording.

public sealed record RecordActualRequest(Guid SkuId, Guid StoreId, string Period,
    string Source, decimal Qty, string SourceDocumentKey);
public sealed record RunForecastRequest(Guid SkuId, Guid StoreId, string Method,
    int WindowPeriods, decimal Alpha, decimal SeasonalFactor, decimal TrendDamping,
    int Horizon, IReadOnlyList<string> FuturePeriods);
public sealed record ForecastRunResponse(Guid RunId, string Method, int HistoryPeriods,
    IReadOnlyList<ForecastStep> Steps, string Explain);
public sealed record AccuracyResponse(decimal? Wape, decimal? Bias, int Pairs);
public sealed record CalendarPeriodRequest(string Code, string Granularity,
    DateOnly StartsOn, DateOnly EndsOn);
public sealed record OtbCommitRequest(Guid OtbBudgetId, Guid PurchaseOrderId,
    decimal Amount, string Mode);
public sealed record ReplenishmentComputeRequest(Guid SkuId, Guid StoreId,
    decimal ForecastQtyPerPeriod, int PeriodsInLeadTime, decimal SafetyStockQty,
    decimal AtpQty, decimal InTransitQty, decimal MinQty, decimal MaxQty,
    decimal PresentationQty, string SourceKind, Guid? SupplierId, Guid? FromStoreId);

public sealed class PlanningEnginesService
{
    private readonly IPlanningDbContext _db;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public PlanningEnginesService(IPlanningDbContext db, IOutboxWriter outbox,
        ITenantProvider tenant)
    { _db = db; _outbox = outbox; _tenant = tenant; }

    /// <summary>Idempotent actuals ingestion: same document key = no-op.</summary>
    public async Task<Result<object>> RecordActualAsync(RecordActualRequest r, CancellationToken ct)
    {
        var created = DemandActual.Create(r.SkuId, r.StoreId, r.Period, r.Source, r.Qty,
            r.SourceDocumentKey);
        if (created.IsFailure) return Result<object>.Failure(created.Error!);
        var exists = await _db.DemandActuals.AnyAsync(
            x => x.SourceDocumentKey == created.Value!.SourceDocumentKey, ct);
        if (exists)
            return Result<object>.Success(new { recorded = false, duplicate = true });
        _db.DemandActuals.Add(created.Value!);
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(new
        { recorded = true, id = created.Value!.Id, signedQty = created.Value.Qty });
    }

    public async Task<Result<ForecastRunResponse>> RunForecastAsync(
        RunForecastRequest r, Guid actor, CancellationToken ct)
    {
        if (r.FuturePeriods.Count < r.Horizon)
            return Result<ForecastRunResponse>.Failure(Errors.Validation(
                "FuturePeriods must name every horizon period (calendar codes)."));
        var actuals = await _db.DemandActuals
            .Where(x => x.SkuId == r.SkuId && x.StoreId == r.StoreId)
            .ToListAsync(ct);
        var history = actuals.GroupBy(x => x.Period)
            .Select(g => new DemandPoint(g.Key, g.Sum(x => x.Qty)))
            .OrderBy(x => x.Period).ToList();
        var parameters = new ForecastParameters(r.Method, r.WindowPeriods, r.Alpha,
            r.SeasonalFactor, r.TrendDamping);
        var forecast = ForecastEngine.Forecast(history, parameters, r.Horizon);
        if (forecast.IsFailure) return Result<ForecastRunResponse>.Failure(forecast.Error!);

        var explain = string.Join(" | ", forecast.Value!.Select(s => s.Explain));
        var run = ForecastRun.Record(r.SkuId, r.StoreId, parameters,
            JsonSerializer.Serialize(parameters), r.Horizon, history.Count, explain, actor);
        _db.ForecastRuns.Add(run);
        for (var i = 0; i < forecast.Value!.Count; i++)
        {
            var period = r.FuturePeriods[i];
            var qty = forecast.Value[i].ForecastQty;
            var existing = await _db.Forecasts.FirstOrDefaultAsync(
                x => x.SkuId == r.SkuId && x.StoreId == r.StoreId && x.Period == period, ct);
            if (existing is null)
            {
                var f = Forecast.Create(r.SkuId, r.StoreId, period, qty);
                if (f.IsFailure) return Result<ForecastRunResponse>.Failure(f.Error!);
                _db.Forecasts.Add(f.Value!);
            }
            else
            {
                var updated = existing.UpdateForecastQty(qty);
                if (updated.IsFailure)
                    return Result<ForecastRunResponse>.Failure(updated.Error!);
            }
        }
        await _outbox.AddAsync("ForecastRun", run.Id, "ForecastRunCompleted",
            new
            {
                TenantId = _tenant.TenantId, RunId = run.Id, r.SkuId, r.StoreId,
                r.Method, r.Horizon, OccurredAt = DateTimeOffset.UtcNow,
            }, ct);
        await _db.SaveChangesAsync(ct);
        return Result<ForecastRunResponse>.Success(new ForecastRunResponse(
            run.Id, r.Method, history.Count, forecast.Value, explain));
    }

    public async Task<AccuracyResponse> AccuracyAsync(Guid skuId, Guid storeId,
        CancellationToken ct)
    {
        var rows = await _db.Forecasts
            .Where(x => x.SkuId == skuId && x.StoreId == storeId && x.ActualQty != null)
            .ToListAsync(ct);
        var pairs = rows.Select(x => (x.ForecastQty, x.ActualQty!.Value)).ToList();
        var (wape, bias) = ForecastEngine.Accuracy(pairs);
        return new AccuracyResponse(wape, bias, pairs.Count);
    }

    public async Task<Result<object>> CreateCalendarPeriodAsync(
        CalendarPeriodRequest r, CancellationToken ct)
    {
        var created = PlanningCalendarPeriod.Create(r.Code, r.Granularity, r.StartsOn, r.EndsOn);
        if (created.IsFailure) return Result<object>.Failure(created.Error!);
        if (await _db.PlanningCalendarPeriods.AnyAsync(x => x.Code == created.Value!.Code, ct))
            return Result<object>.Failure(Errors.Conflict(
                $"Calendar period {created.Value!.Code} already exists."));
        _db.PlanningCalendarPeriods.Add(created.Value!);
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(new { id = created.Value!.Id, code = created.Value.Code });
    }

    public async Task<IReadOnlyList<object>> ListCalendarPeriodsAsync(CancellationToken ct) =>
        (await _db.PlanningCalendarPeriods.OrderBy(x => x.StartsOn).ToListAsync(ct))
        .Select(x => (object)new
        { x.Id, x.Code, x.Granularity, x.StartsOn, x.EndsOn, x.IsOpen }).ToList();

    /// <summary>OTB check + commitment (S-E14.3). BLOCK refuses; WARN records flagged.</summary>
    public async Task<Result<object>> CommitOtbAsync(OtbCommitRequest r, CancellationToken ct)
    {
        if (r.Amount <= 0)
            return Result<object>.Failure(Errors.Validation("Amount must be > 0."));
        if (r.Mode is not (OtbCommitment.Warn or OtbCommitment.Block))
            return Result<object>.Failure(Errors.Validation("Mode must be WARN or BLOCK."));
        var budget = await _db.OtbBudgets.FirstOrDefaultAsync(x => x.Id == r.OtbBudgetId, ct);
        if (budget is null)
            return Result<object>.Failure(Errors.NotFound("OTB budget not found."));
        var open = await _db.OtbCommitments
            .Where(x => x.OtbBudgetId == r.OtbBudgetId && x.Status == OtbCommitment.Committed)
            .SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;
        var check = OtbEngine.Check(budget.BudgetAmount, budget.SpentAmount, open,
            r.Amount, r.Mode);
        if (!check.Allowed)
            return Result<object>.Failure(Errors.Conflict(check.Explain));
        var commitment = OtbCommitment.Record(r.OtbBudgetId, r.PurchaseOrderId, r.Amount,
            check.Decision);
        _db.OtbCommitments.Add(commitment);
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(new
        {
            id = commitment.Id, check.Decision, check.HeadroomAfter, check.Explain,
        });
    }

    /// <summary>Slice A: OTB commitments list (was commit/release only —
    /// operators could not see open commitments). Filter by budget/status.</summary>
    public async Task<IReadOnlyList<object>> ListOtbCommitmentsAsync(
        Guid? otbBudgetId, string? status, CancellationToken ct)
    {
        var q = _db.OtbCommitments.AsQueryable();
        if (otbBudgetId is { } b && b != Guid.Empty)
            q = q.Where(x => x.OtbBudgetId == b);
        if (!string.IsNullOrWhiteSpace(status))
            q = q.Where(x => x.Status == status.Trim().ToUpperInvariant());
        var rows = await q.OrderByDescending(x => x.CreatedAt).Take(500).ToListAsync(ct);
        return rows.Select(x => (object)new
        {
            x.Id, x.OtbBudgetId, x.PurchaseOrderId, x.Amount, x.Status,
            x.Decision, x.CreatedAt, x.UpdatedAt,
        }).ToList();
    }

    public async Task<Result<object>> ReleaseOtbAsync(Guid commitmentId, CancellationToken ct)
    {
        var commitment = await _db.OtbCommitments
            .FirstOrDefaultAsync(x => x.Id == commitmentId, ct);
        if (commitment is null)
            return Result<object>.Failure(Errors.NotFound("OTB commitment not found."));
        var released = commitment.Release();
        if (released.IsFailure) return Result<object>.Failure(released.Error!);
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(new { id = commitment.Id, status = commitment.Status });
    }

    /// <summary>Forecast-driven replenishment → PENDING suggestion (S-E14.2).
    /// Approval (existing flow) emits ReplenishmentApproved for draft PO.</summary>
    public async Task<Result<object>> ComputeReplenishmentAsync(
        ReplenishmentComputeRequest r, CancellationToken ct)
    {
        var computed = ReplenishmentQuantityEngine.Compute(r.ForecastQtyPerPeriod,
            r.PeriodsInLeadTime, r.SafetyStockQty, r.AtpQty, r.InTransitQty,
            r.MinQty, r.MaxQty, r.PresentationQty);
        if (!computed.Triggered)
            return Result<object>.Success(new
            { triggered = false, suggestedQty = 0m, explain = computed.Explain });
        var pending = await _db.ReplenishmentSuggestions.AnyAsync(x =>
            x.SkuId == r.SkuId && x.StoreId == r.StoreId
            && x.Status == ReplenishmentSuggestion.Pending, ct);
        if (pending)
            return Result<object>.Success(new
            {
                triggered = true, duplicatePending = true,
                suggestedQty = computed.SuggestedQty, explain = computed.Explain,
            });
        var suggestion = ReplenishmentSuggestion.Create(r.SkuId, r.StoreId,
            computed.SuggestedQty, computed.Explain);
        if (suggestion.IsFailure) return Result<object>.Failure(suggestion.Error!);
        suggestion.Value!.SetLinkage(r.SourceKind, r.SupplierId, r.FromStoreId, null,
            r.AtpQty, r.InTransitQty);
        _db.ReplenishmentSuggestions.Add(suggestion.Value);
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(new
        {
            triggered = true, suggestionId = suggestion.Value.Id,
            status = suggestion.Value.Status, suggestedQty = computed.SuggestedQty,
            explain = computed.Explain,
        });
    }

    /// <summary>Assortment → allocation feed for one SKU (S-E14.3).</summary>
    public async Task<IReadOnlyList<object>> AssortmentFeedAsync(Guid skuId,
        decimal totalQty, CancellationToken ct)
    {
        var rows = await _db.Assortments.Where(x => x.SkuId == skuId).ToListAsync(ct);
        var stores = rows.Select(x => (x.StoreId, x.Status == "LISTED", 1m)).ToList();
        return AssortmentAllocationEngine.Allocate(totalQty, stores)
            .Select(x => (object)new { storeId = x.StoreId, qty = x.Qty }).ToList();
    }
}
