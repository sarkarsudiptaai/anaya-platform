using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Domain;

/// <summary>
/// One computed KPI value (collection <c>kpi_values</c>): one document
/// per (kpiId, tenant, period, dimensions). The <see cref="Components"/>
/// are the named numbers the D8 formula divides (e.g. "netSales" and
/// "billCount" for K08); <see cref="Value"/> is derived from them by
/// <see cref="KpiValueDerivation"/> where the components suffice, and
/// stays null until they do. Update mode (see REPORTING_DESIGN_SPEC.md
/// §2): ADDITIVE adds deltas to components; SNAPSHOT replaces the value
/// with the latest observed state; RECORDED stores what the event
/// carries. <see cref="SeenKeys"/> tracks which source keys (e.g.
/// customer ids) have already contributed to a distinct-count component
/// in this period, so a redelivered event never double-counts a member.
/// Kpi values are history: never deleted by the API.
/// </summary>
public sealed class KpiValue : IAuditable
{
    public const string Additive = "ADDITIVE";
    public const string Snapshot = "SNAPSHOT";
    public const string Recorded = "RECORDED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string KpiId { get; private set; } = string.Empty;
    public string Period { get; private set; } = string.Empty;
    public KpiDimensions Dimensions { get; private set; } = KpiDimensions.Empty;
    public Dictionary<string, decimal> Components { get; private set; } = new();
    public decimal? Value { get; private set; }
    public string UpdateMode { get; private set; } = Additive;
    public string? LastEventId { get; private set; }
    public List<string> SeenKeys { get; private set; } = new();
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // Mongo driver.
    private KpiValue()
    {
    }

    private KpiValue(Guid tenantId, string kpiId, string period,
        KpiDimensions dimensions, string updateMode)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        KpiId = kpiId;
        Period = period;
        Dimensions = dimensions;
        UpdateMode = updateMode;
    }

    public static Result<KpiValue> Create(Guid tenantId, string kpiId, string period,
        KpiDimensions dimensions, string updateMode)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<KpiValue>.Failure(Errors.Validation("TenantId is required."));
        }

        if (string.IsNullOrWhiteSpace(kpiId))
        {
            return Result<KpiValue>.Failure(Errors.Validation("KpiId is required."));
        }

        if (string.IsNullOrWhiteSpace(period))
        {
            return Result<KpiValue>.Failure(Errors.Validation("Period is required."));
        }

        if (updateMode is not Additive and not Snapshot and not Recorded)
        {
            return Result<KpiValue>.Failure(Errors.Validation(
                "UpdateMode must be ADDITIVE, SNAPSHOT or RECORDED."));
        }

        return Result<KpiValue>.Success(new KpiValue(tenantId, kpiId.Trim(),
            period.Trim(), dimensions, updateMode));
    }

    /// <summary>Adds a delta to a component (ADDITIVE mode).</summary>
    public void AddToComponent(string name, decimal delta)
    {
        Components.TryGetValue(name, out var current);
        Components[name] = current + delta;
        DeriveValue();
    }

    /// <summary>Sets a component outright (SNAPSHOT / RECORDED mode).</summary>
    public void SetComponent(string name, decimal value)
    {
        Components[name] = value;
        DeriveValue();
    }

    /// <summary>
    /// Records that a source key has contributed to this period's
    /// distinct-count components. Returns true when the key is new (the
    /// caller then increments the count); false when it was already seen,
    /// so a redelivery never double-counts.
    /// </summary>
    public bool AddSeenKey(string key)
    {
        if (SeenKeys.Contains(key))
        {
            return false;
        }

        SeenKeys.Add(key);
        return true;
    }

    public void StampEvent(string eventId)
    {
        LastEventId = eventId;
    }

    private void DeriveValue()
    {
        Value = KpiValueDerivation.Derive(KpiId, Components);
    }
}
