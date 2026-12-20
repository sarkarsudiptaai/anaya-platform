using Anaya.Shared.Kernel;

namespace Anaya.Planning.Domain;

// Slice 13 (E14.1–E14.4) — DETERMINISTIC planning engines only.
// AI timing (Babi, 2026-12-20): "Deterministic engines only" for this
// slice, and steering correction (Babi, 2026-12-20, verbatim): "We will
// not use python rathen we will create small agents with AI models using
// c#" — so no Python anywhere in the AI plan; a future layer of small
// C#/.NET agents calling AI models may submit recommendations through
// the Exceptions API as a caller. Nothing here calls a model: every
// forecast is an explicit rule with named parameters a planner can read,
// reproduce and override. Human approval still gates anything that
// orders stock (replenishment suggestions stay PENDING until approved).

/// <summary>One period of net demand actuals (sales + orders − returns).</summary>
public sealed record DemandPoint(string Period, decimal NetQty);

/// <summary>Explicit, configurable forecast rule parameters (S-E14.1).</summary>
public sealed record ForecastParameters(
    string Method, int WindowPeriods = 3, decimal Alpha = 0.3m,
    decimal SeasonalFactor = 1m, decimal TrendDamping = 1m)
{
    public const string MovingAverage = "MOVING_AVERAGE";
    public const string WeightedMovingAverage = "WEIGHTED_MOVING_AVERAGE";
    public const string ExponentialSmoothing = "EXPONENTIAL_SMOOTHING";
    public const string SeasonalNaive = "SEASONAL_NAIVE";
    public const string LinearTrend = "LINEAR_TREND";

    public Result Validate()
    {
        if (Method is not (MovingAverage or WeightedMovingAverage
            or ExponentialSmoothing or SeasonalNaive or LinearTrend))
            return Result.Failure(Errors.Validation(
                "Method must be MOVING_AVERAGE, WEIGHTED_MOVING_AVERAGE, " +
                "EXPONENTIAL_SMOOTHING, SEASONAL_NAIVE or LINEAR_TREND."));
        if (WindowPeriods is < 1 or > 52)
            return Result.Failure(Errors.Validation("WindowPeriods must be 1..52."));
        if (Alpha is <= 0 or > 1)
            return Result.Failure(Errors.Validation("Alpha must be in (0,1]."));
        if (SeasonalFactor <= 0)
            return Result.Failure(Errors.Validation("SeasonalFactor must be > 0."));
        if (TrendDamping is < 0 or > 1)
            return Result.Failure(Errors.Validation("TrendDamping must be 0..1."));
        return Result.Success();
    }
}

public sealed record ForecastStep(int StepAhead, decimal ForecastQty, string Explain);

/// <summary>
/// Deterministic forecast rules over net actuals. Same inputs + same
/// parameters always produce the same forecast (no model, no randomness).
/// Negative net demand (returns exceeding sales) is clamped at zero per
/// period for the level, but the raw net is reported by the caller.
/// </summary>
public static class ForecastEngine
{
    public static Result<IReadOnlyList<ForecastStep>> Forecast(
        IReadOnlyList<DemandPoint> history, ForecastParameters p, int horizon)
    {
        var valid = p.Validate();
        if (valid.IsFailure) return Result<IReadOnlyList<ForecastStep>>.Failure(valid.Error!);
        if (history.Count == 0)
            return Result<IReadOnlyList<ForecastStep>>.Failure(Errors.Validation(
                "No demand actuals: a forecast is never invented from nothing. " +
                "Record actuals first (POS/Orders net of Returns)."));
        if (horizon is < 1 or > 52)
            return Result<IReadOnlyList<ForecastStep>>.Failure(Errors.Validation(
                "Horizon must be 1..52 periods."));

        var qty = history.Select(h => Math.Max(0m, h.NetQty)).ToList();
        var window = qty.TakeLast(Math.Min(p.WindowPeriods, qty.Count)).ToList();
        var steps = new List<ForecastStep>();
        for (var step = 1; step <= horizon; step++)
        {
            decimal level; string explain;
            switch (p.Method)
            {
                case ForecastParameters.MovingAverage:
                    level = window.Average();
                    explain = $"mean of last {window.Count} period(s) = {Round(level)}";
                    break;
                case ForecastParameters.WeightedMovingAverage:
                {
                    // Linear weights 1..n, newest heaviest — stated, not learned.
                    decimal num = 0, den = 0;
                    for (var i = 0; i < window.Count; i++)
                    { num += window[i] * (i + 1); den += i + 1; }
                    level = den == 0 ? 0 : num / den;
                    explain = $"linear-weighted mean (1..{window.Count}) = {Round(level)}";
                    break;
                }
                case ForecastParameters.ExponentialSmoothing:
                {
                    var s = qty[0];
                    foreach (var q in qty.Skip(1)) s = p.Alpha * q + (1 - p.Alpha) * s;
                    level = s;
                    explain = $"SES alpha={p.Alpha} over {qty.Count} period(s) = {Round(level)}";
                    break;
                }
                case ForecastParameters.SeasonalNaive:
                {
                    // Same period last cycle when available, else last actual;
                    // seasonal factor is an explicit planner parameter.
                    var idx = qty.Count - p.WindowPeriods + (step - 1);
                    var baseQty = idx >= 0 && idx < qty.Count ? qty[idx] : qty[^1];
                    level = baseQty;
                    explain = $"seasonal-naive base {Round(baseQty)} (cycle {p.WindowPeriods})";
                    break;
                }
                default: // LINEAR_TREND: ordinary least squares slope, damped.
                {
                    var n = qty.Count;
                    var meanX = (n - 1) / 2m; var meanY = qty.Average();
                    decimal num = 0, den = 0;
                    for (var i = 0; i < n; i++)
                    { num += (i - meanX) * (qty[i] - meanY); den += (i - meanX) * (i - meanX); }
                    var slope = den == 0 ? 0 : num / den;
                    var intercept = meanY - slope * meanX;
                    level = intercept + slope * (n - 1 + step * p.TrendDamping);
                    explain = $"OLS trend slope {Round(slope)}/period, damping {p.TrendDamping}";
                    break;
                }
            }
            var forecast = Math.Max(0m, Round(level * p.SeasonalFactor));
            steps.Add(new ForecastStep(step, forecast,
                $"{p.Method}: {explain}; seasonal factor {p.SeasonalFactor}"));
        }
        return Result<IReadOnlyList<ForecastStep>>.Success(steps);
    }

    /// <summary>K47 accuracy: WAPE + Bias, never MAPE alone. Null when no actuals.</summary>
    public static (decimal? Wape, decimal? Bias) Accuracy(
        IReadOnlyList<(decimal Forecast, decimal Actual)> pairs)
    {
        var actualSum = pairs.Sum(x => Math.Abs(x.Actual));
        if (pairs.Count == 0 || actualSum == 0) return (null, null);
        var wape = pairs.Sum(x => Math.Abs(x.Actual - x.Forecast)) / actualSum * 100m;
        var bias = pairs.Sum(x => x.Forecast - x.Actual) / actualSum * 100m;
        return (Round(wape), Round(bias));
    }

    public static decimal Round(decimal v) =>
        Math.Round(v, 4, MidpointRounding.AwayFromZero);
}

/// <summary>Recorded demand actual for one SKU/store/period/source (S-E14.1).
/// Returns are recorded negative so netting is explicit, never hidden.</summary>
public sealed class DemandActual : IAuditable
{
    public const string Pos = "POS";
    public const string Orders = "ORDERS";
    public const string Returns = "RETURNS";
    public const string Production = "PRODUCTION";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SkuId { get; private set; }
    public Guid StoreId { get; private set; }
    public string Period { get; private set; } = string.Empty;
    public string Source { get; private set; } = Pos;
    public decimal Qty { get; private set; }
    public string SourceDocumentKey { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private DemandActual() { }

    public static Result<DemandActual> Create(Guid skuId, Guid storeId, string period,
        string source, decimal qty, string sourceDocumentKey)
    {
        if (skuId == Guid.Empty || storeId == Guid.Empty)
            return Result<DemandActual>.Failure(Errors.Validation("SkuId and StoreId are required."));
        if (string.IsNullOrWhiteSpace(period))
            return Result<DemandActual>.Failure(Errors.Validation("Period is required."));
        if (source is not (Pos or Orders or Returns or Production))
            return Result<DemandActual>.Failure(Errors.Validation(
                "Source must be POS, ORDERS, RETURNS or PRODUCTION."));
        if (string.IsNullOrWhiteSpace(sourceDocumentKey))
            return Result<DemandActual>.Failure(Errors.Validation(
                "SourceDocumentKey is required (idempotent actuals ingestion)."));
        // Sign convention enforced: returns net demand down, others up.
        var signed = source == Returns ? -Math.Abs(qty) : Math.Abs(qty);
        return Result<DemandActual>.Success(new DemandActual
        {
            Id = Guid.NewGuid(), SkuId = skuId, StoreId = storeId,
            Period = period.Trim(), Source = source, Qty = signed,
            SourceDocumentKey = sourceDocumentKey.Trim(),
        });
    }
}

/// <summary>One deterministic forecast run: method + parameters + explain,
/// so any forecast row can be reproduced exactly (S-E14.1).</summary>
public sealed class ForecastRun : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SkuId { get; private set; }
    public Guid StoreId { get; private set; }
    public string Method { get; private set; } = string.Empty;
    public string ParametersJson { get; private set; } = "{}";
    public int HorizonPeriods { get; private set; }
    public int HistoryPeriods { get; private set; }
    public string Explain { get; private set; } = string.Empty;
    public Guid RunBy { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private ForecastRun() { }

    public static ForecastRun Record(Guid skuId, Guid storeId, ForecastParameters p,
        string parametersJson, int horizon, int historyPeriods, string explain, Guid runBy) =>
        new()
        {
            Id = Guid.NewGuid(), SkuId = skuId, StoreId = storeId, Method = p.Method,
            ParametersJson = parametersJson, HorizonPeriods = horizon,
            HistoryPeriods = historyPeriods, Explain = explain, RunBy = runBy,
        };
}

/// <summary>Shared planning calendar period (S-E14.4): free-text periods are
/// validated against WEEK/MONTH codes so Planning/Finance/GST align.</summary>
public sealed class PlanningCalendarPeriod : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Granularity { get; private set; } = "MONTH";
    public DateOnly StartsOn { get; private set; }
    public DateOnly EndsOn { get; private set; }
    public bool IsOpen { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private PlanningCalendarPeriod() { }

    public static Result<PlanningCalendarPeriod> Create(string code, string granularity,
        DateOnly startsOn, DateOnly endsOn)
    {
        if (granularity is not ("WEEK" or "MONTH"))
            return Result<PlanningCalendarPeriod>.Failure(Errors.Validation(
                "Granularity must be WEEK or MONTH."));
        if (endsOn < startsOn)
            return Result<PlanningCalendarPeriod>.Failure(Errors.Validation(
                "EndsOn cannot precede StartsOn."));
        var expected = granularity == "MONTH"
            ? $"{startsOn:yyyy-MM}" : $"{System.Globalization.ISOWeek.GetYear(startsOn.ToDateTime(TimeOnly.MinValue))}-W{System.Globalization.ISOWeek.GetWeekOfYear(startsOn.ToDateTime(TimeOnly.MinValue)):D2}";
        if (!string.Equals(code?.Trim(), expected, StringComparison.Ordinal))
            return Result<PlanningCalendarPeriod>.Failure(Errors.Validation(
                $"Period code must be '{expected}' for {granularity} starting {startsOn:yyyy-MM-dd}."));
        return Result<PlanningCalendarPeriod>.Success(new PlanningCalendarPeriod
        {
            Id = Guid.NewGuid(), Code = expected, Granularity = granularity,
            StartsOn = startsOn, EndsOn = endsOn,
        });
    }

    public Result Close() { IsOpen = false; return Result.Success(); }
}

/// <summary>OTB commitment against a budget (S-E14.3): a PO commitment is
/// checked WARN/BLOCK per config before it is recorded.</summary>
public sealed class OtbCommitment : IAuditable
{
    public const string Committed = "COMMITTED";
    public const string Released = "RELEASED";
    public const string Warn = "WARN";
    public const string Block = "BLOCK";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid OtbBudgetId { get; private set; }
    public Guid PurchaseOrderId { get; private set; }
    public decimal Amount { get; private set; }
    public string Status { get; private set; } = Committed;
    public string Decision { get; private set; } = "WITHIN_BUDGET";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private OtbCommitment() { }

    public static OtbCommitment Record(Guid budgetId, Guid poId, decimal amount, string decision) =>
        new()
        {
            Id = Guid.NewGuid(), OtbBudgetId = budgetId, PurchaseOrderId = poId,
            Amount = amount, Decision = decision,
        };

    public Result Release()
    {
        if (Status != Committed)
            return Result.Failure(Errors.Validation("Only a COMMITTED commitment can be released."));
        Status = Released;
        return Result.Success();
    }
}

public sealed record OtbCheckResult(bool Allowed, string Decision, decimal HeadroomAfter, string Explain);

public static class OtbEngine
{
    /// <summary>Deterministic OTB check: spent + open commitments + new
    /// amount vs budget; BLOCK refuses, WARN allows with a flag.</summary>
    public static OtbCheckResult Check(decimal budgetAmount, decimal spentAmount,
        decimal openCommitments, decimal newAmount, string mode)
    {
        var headroom = budgetAmount - spentAmount - openCommitments - newAmount;
        if (headroom >= 0)
            return new OtbCheckResult(true, "WITHIN_BUDGET", headroom,
                $"Headroom {headroom} after commitment.");
        return mode == OtbCommitment.Block
            ? new OtbCheckResult(false, "BLOCKED_OVER_BUDGET", headroom,
                $"Commitment exceeds OTB by {-headroom}; blocked per config.")
            : new OtbCheckResult(true, "WARN_OVER_BUDGET", headroom,
                $"Commitment exceeds OTB by {-headroom}; allowed with warning per config.");
    }
}

/// <summary>
/// Replenishment quantity completion (S-E14.2): forecast demand over lead
/// time + safety stock, net of ATP and in-transit, clamped to min/max and
/// rounded up to presentation/pack qty. Output is a PENDING suggestion —
/// a person approves; approval emits the event Procurement consumes to
/// create the draft PO (existing Slice 8 linkage).
/// </summary>
public static class ReplenishmentQuantityEngine
{
    public sealed record Result2(decimal SuggestedQty, bool Triggered, string Explain);

    public static Result2 Compute(decimal forecastQtyPerPeriod, int periodsInLeadTime,
        decimal safetyStockQty, decimal atpQty, decimal inTransitQty,
        decimal minQty, decimal maxQty, decimal presentationQty)
    {
        var need = forecastQtyPerPeriod * Math.Max(0, periodsInLeadTime)
            + safetyStockQty - atpQty - inTransitQty;
        if (need <= 0)
            return new Result2(0, false,
                $"No need: demand+safety covered by ATP {atpQty} + in-transit {inTransitQty}.");
        var qty = need;
        if (minQty > 0 && qty < minQty) qty = minQty;
        if (presentationQty > 0)
            qty = Math.Ceiling(qty / presentationQty) * presentationQty;
        if (maxQty > 0 && qty > maxQty) qty = maxQty;
        return new Result2(ForecastEngine.Round(qty), true,
            $"Need {ForecastEngine.Round(need)} = forecast {forecastQtyPerPeriod}×{periodsInLeadTime} " +
            $"+ safety {safetyStockQty} − ATP {atpQty} − in-transit {inTransitQty}; " +
            $"min {minQty}, max {maxQty}, pack {presentationQty}.");
    }
}

/// <summary>Assortment → allocation feed (S-E14.3): listed SKUs share a
/// scarce quantity by explicit weights; delisted SKUs get nothing.</summary>
public static class AssortmentAllocationEngine
{
    public static IReadOnlyList<(Guid StoreId, decimal Qty)> Allocate(
        decimal totalQty, IReadOnlyList<(Guid StoreId, bool Listed, decimal Weight)> stores)
    {
        var eligible = stores.Where(s => s.Listed && s.Weight > 0).ToList();
        var weightSum = eligible.Sum(s => s.Weight);
        if (totalQty <= 0 || weightSum <= 0)
            return stores.Select(s => (s.StoreId, 0m)).ToList();
        var result = new List<(Guid, decimal)>();
        var allocated = 0m;
        for (var i = 0; i < eligible.Count; i++)
        {
            // Last eligible store takes the remainder: total is conserved.
            var qty = i == eligible.Count - 1
                ? totalQty - allocated
                : Math.Floor(totalQty * eligible[i].Weight / weightSum * 10000m) / 10000m;
            allocated += qty;
            result.Add((eligible[i].StoreId, qty));
        }
        foreach (var s in stores.Where(s => !s.Listed || s.Weight <= 0))
            result.Add((s.StoreId, 0m));
        return result;
    }
}
