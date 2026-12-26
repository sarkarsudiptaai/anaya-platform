using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Domain;

// Slice 13 (E14.9–E14.12) — Reporting completion, deterministic only.
// Named KPI inputs that now exist: valuation/COGS snapshots (Slice 8),
// GST ledger lines (Slice 12), Exceptions cases (Slice 13 detection),
// campaigns/coupons (Slice 10), store open-date/selling-area master
// fields (added Slice 13 in Identity). A KPI whose input still does not
// exist stays explicitly UNFED with the missing input named — never a
// demo constant. No AI/model computation: formulas are D8's.

/// <summary>Component names for the Slice 13 KPI inputs (S-E14.9).</summary>
public static class KpiComponents
{
    public const string NetSales = "netSales";
    public const string PriorNetSales = "priorNetSales";       // K03 comparable stores
    public const string SellingAreaSqFt = "sellingAreaSqFt";   // K10
    public const string Cogs = "cogs";                         // K06/K12/K52
    public const string AvgInventoryValue = "avgInventoryValue"; // K12/K52
    public const string GrossMargin = "grossMargin";           // K52
    public const string SupplierScore = "supplierScore";       // K25 weighted
    public const string PromoSales = "promoSales";             // K28
    public const string BaselineSales = "baselineSales";       // K28
    public const string MarkdownValue = "markdownValue";       // K29
    public const string OriginalValue = "originalValue";       // K29
    public const string OverrideBills = "overrideBills";       // K30
    public const string BillCount = "billCount";
    public const string ReconDifference = "reconDifference";   // K37 unexplained
    public const string CouponsIssued = "couponsIssued";       // K46
    public const string CouponsRedeemed = "couponsRedeemed";   // K46
    public const string OutputTax = "outputTax";               // K50
    public const string InputTax = "inputTax";                 // K50
    public const string OpenCaseValue = "openCaseValue";       // K51
    public const string CasesPastSla = "casesPastSla";         // K51
    public const string CasesOpened = "casesOpened";           // K51
}

/// <summary>
/// D8 formulas for the named KPIs (S-E14.9/S-E14.10). Returns null when a
/// required component is absent — completeness is tracked, not faked.
/// </summary>
public static class KpiComputeEngine
{
    public static IReadOnlyList<string> RequiredComponents(string kpiId) => kpiId switch
    {
        "K03" => new[] { KpiComponents.NetSales, KpiComponents.PriorNetSales },
        "K06" => new[] { KpiComponents.NetSales, KpiComponents.Cogs },
        "K10" => new[] { KpiComponents.NetSales, KpiComponents.SellingAreaSqFt },
        "K12" => new[] { KpiComponents.Cogs, KpiComponents.AvgInventoryValue },
        "K25" => new[] { KpiComponents.SupplierScore },
        "K28" => new[] { KpiComponents.PromoSales, KpiComponents.BaselineSales },
        "K29" => new[] { KpiComponents.MarkdownValue, KpiComponents.OriginalValue },
        "K30" => new[] { KpiComponents.OverrideBills, KpiComponents.BillCount },
        "K37" => new[] { KpiComponents.ReconDifference },
        "K46" => new[] { KpiComponents.CouponsRedeemed, KpiComponents.CouponsIssued },
        "K50" => new[] { KpiComponents.OutputTax, KpiComponents.InputTax },
        "K51" => new[] { KpiComponents.OpenCaseValue },
        "K52" => new[] { KpiComponents.GrossMargin, KpiComponents.AvgInventoryValue },
        _ => Array.Empty<string>(),
    };

    public static (decimal? Value, IReadOnlyList<string> Missing) Compute(
        string kpiId, IReadOnlyDictionary<string, decimal> c)
    {
        var missing = RequiredComponents(kpiId)
            .Where(name => !c.ContainsKey(name)).ToList();
        if (missing.Count > 0) return (null, missing);
        decimal? Pct(string n, string d) =>
            c[d] == 0 ? null : Math.Round(c[n] / c[d] * 100m, 4, MidpointRounding.AwayFromZero);
        decimal? value = kpiId switch
        {
            "K03" => c[KpiComponents.PriorNetSales] == 0 ? null
                : Math.Round((c[KpiComponents.NetSales] - c[KpiComponents.PriorNetSales])
                    / c[KpiComponents.PriorNetSales] * 100m, 4, MidpointRounding.AwayFromZero),
            // K06 margin % (₹ margin rides as grossMargin component).
            "K06" => c[KpiComponents.NetSales] == 0 ? null
                : Math.Round((c[KpiComponents.NetSales] - c[KpiComponents.Cogs])
                    / c[KpiComponents.NetSales] * 100m, 4, MidpointRounding.AwayFromZero),
            "K10" => c[KpiComponents.SellingAreaSqFt] == 0 ? null
                : Math.Round(c[KpiComponents.NetSales] / c[KpiComponents.SellingAreaSqFt],
                    4, MidpointRounding.AwayFromZero),
            "K12" => c[KpiComponents.AvgInventoryValue] == 0 ? null
                : Math.Round(c[KpiComponents.Cogs] / c[KpiComponents.AvgInventoryValue],
                    4, MidpointRounding.AwayFromZero),
            "K25" => c[KpiComponents.SupplierScore],
            "K28" => c[KpiComponents.BaselineSales] == 0 ? null
                : Math.Round((c[KpiComponents.PromoSales] - c[KpiComponents.BaselineSales])
                    / c[KpiComponents.BaselineSales] * 100m, 4, MidpointRounding.AwayFromZero),
            "K29" => Pct(KpiComponents.MarkdownValue, KpiComponents.OriginalValue),
            "K30" => Pct(KpiComponents.OverrideBills, KpiComponents.BillCount),
            "K37" => c[KpiComponents.ReconDifference],
            "K46" => Pct(KpiComponents.CouponsRedeemed, KpiComponents.CouponsIssued),
            // K50 net tax position: output − input (summary, not a filing).
            "K50" => c[KpiComponents.OutputTax] - c[KpiComponents.InputTax],
            "K51" => c[KpiComponents.OpenCaseValue],
            "K52" => c[KpiComponents.AvgInventoryValue] == 0 ? null
                : Math.Round(c[KpiComponents.GrossMargin] / c[KpiComponents.AvgInventoryValue],
                    4, MidpointRounding.AwayFromZero),
            _ => null,
        };
        return (value, missing);
    }

    /// <summary>K25 published-weights composite; weights must sum to 100 and
    /// components are always shown beside the score (D8).</summary>
    public static Result<decimal> SupplierScore(decimal otifPct, decimal fillPct,
        decimal qcRejectPct, decimal priceVariancePct,
        (decimal Otif, decimal Fill, decimal Qc, decimal Price) weights)
    {
        if (weights.Otif + weights.Fill + weights.Qc + weights.Price != 100m)
            return Result<decimal>.Failure(Errors.Validation(
                "Supplier score weights must sum to 100 (published policy, not hidden)."));
        // QC rejection and price variance are penalties (100 − value).
        var score = (otifPct * weights.Otif + fillPct * weights.Fill
            + (100m - qcRejectPct) * weights.Qc
            + (100m - Math.Abs(priceVariancePct)) * weights.Price) / 100m;
        return Result<decimal>.Success(Math.Round(score, 2, MidpointRounding.AwayFromZero));
    }
}

/// <summary>Snapshot freshness (S-E14.10): stale snapshots alert, never
/// silently present old numbers as current.</summary>
public static class SnapshotFreshnessEngine
{
    public static bool IsStale(DateTimeOffset computedAt, DateTimeOffset now,
        int maxAgeHours) => maxAgeHours > 0 && now > computedAt.AddHours(maxAgeHours);

    public static string FreshnessLabel(DateTimeOffset computedAt, DateTimeOffset now,
        int maxAgeHours) => IsStale(computedAt, now, maxAgeHours)
        ? $"STALE (computed {computedAt:yyyy-MM-dd HH:mm} UTC, limit {maxAgeHours}h)"
        : $"FRESH (computed {computedAt:yyyy-MM-dd HH:mm} UTC)";
}

/// <summary>
/// Exactly-once application (S-E14.11): an event id applies at most once
/// per tenant; redelivery/concurrency duplicates are detected by the
/// inbox key, and rebuild-from-scratch replays the same keys to the same
/// result (deterministic order by event id).
/// </summary>
public static class ExactlyOnceEngine
{
    public static string InboxKey(Guid tenantId, string eventType, string eventId) =>
        $"{tenantId:N}:{eventType}:{eventId}";

    /// <summary>Filters a replay batch to first occurrences, in stable order.</summary>
    public static IReadOnlyList<T> Dedupe<T>(IEnumerable<T> events,
        Func<T, string> keyOf)
    {
        var seen = new HashSet<string>();
        return events.Where(e => seen.Add(keyOf(e))).ToList();
    }
}

/// <summary>Scheduled report/dashlet delivery (S-E14.12). Delivery itself
/// goes through Integration (Slice 14 dispatcher); until then a due
/// schedule records a PENDING intent — nothing is sent, no vendor named.</summary>
public sealed class ReportSchedule : IAuditable
{
    public const string PendingIntent = "PENDING_INTENT";
    public const string Daily = "DAILY";
    public const string Weekly = "WEEKLY";
    public const string Monthly = "MONTHLY";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string ReportCode { get; private set; } = string.Empty;
    public string Cadence { get; private set; } = Daily;
    public string RecipientRole { get; private set; } = string.Empty;
    public string Channel { get; private set; } = "EMAIL"; // intent only
    public DateTimeOffset NextDueAt { get; private set; }
    public string LastIntentStatus { get; private set; } = PendingIntent;
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private ReportSchedule() { }

    public static Result<ReportSchedule> Create(string reportCode, string cadence,
        string recipientRole, string channel, DateTimeOffset nextDueAt)
    {
        if (string.IsNullOrWhiteSpace(reportCode) || string.IsNullOrWhiteSpace(recipientRole))
            return Result<ReportSchedule>.Failure(Errors.Validation(
                "ReportCode and RecipientRole are required."));
        if (cadence is not (Daily or Weekly or Monthly))
            return Result<ReportSchedule>.Failure(Errors.Validation(
                "Cadence must be DAILY, WEEKLY or MONTHLY."));
        if (channel is not ("EMAIL" or "EXPORT"))
            return Result<ReportSchedule>.Failure(Errors.Validation(
                "Channel must be EMAIL or EXPORT (delivery via Integration, Slice 14)."));
        return Result<ReportSchedule>.Success(new ReportSchedule
        {
            Id = Guid.NewGuid(), ReportCode = reportCode.Trim(), Cadence = cadence,
            RecipientRole = recipientRole.Trim(), Channel = channel, NextDueAt = nextDueAt,
        });
    }

    public bool IsDue(DateTimeOffset now) => IsActive && now >= NextDueAt;

    /// <summary>Slice A: deactivate/reactivate a schedule (was create/list
    /// only — a wrong schedule could never be stopped).</summary>
    public Result Deactivate()
    {
        if (!IsActive)
            return Result.Failure(Errors.Conflict("Schedule is already inactive."));
        IsActive = false;
        return Result.Success();
    }

    public Result Reactivate(DateTimeOffset nextDueAt)
    {
        if (IsActive)
            return Result.Failure(Errors.Conflict("Schedule is already active."));
        IsActive = true;
        NextDueAt = nextDueAt;
        return Result.Success();
    }

    /// <summary>Records the delivery intent and advances the schedule.
    /// Returns the intent status — PENDING_INTENT until Slice 14 sends.</summary>
    public string RecordIntentAndAdvance()
    {
        LastIntentStatus = PendingIntent;
        NextDueAt = Cadence switch
        {
            Daily => NextDueAt.AddDays(1),
            Weekly => NextDueAt.AddDays(7),
            _ => NextDueAt.AddMonths(1),
        };
        return LastIntentStatus;
    }
}
