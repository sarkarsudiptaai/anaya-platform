using System.Text.Json;
using Anaya.Shared.Kernel;

namespace Anaya.Pricing.Domain;

/// <summary>
/// Slice 11 pricing rules engine (S-E9.7). Rules are data with conditions,
/// priority, stacking/exclusivity and validity; the engine quotes a whole
/// basket and explains every applied and rejected rule ("why this price").
///
/// Adopted policy (reversible, deterministic): rules evaluate in priority
/// order (lower first, then code). A non-stackable (exclusive) rule that
/// applies stops all further rules; if a stackable rule already applied, a
/// later exclusive rule is rejected with reason. Within an exclusivity
/// group only the first applied rule counts. Stackable discounts apply to
/// the remaining net basket — the same rupee is never discounted twice.
/// Coupon rules require the coupon code at quote time; each coupon applies
/// once. Line allocation is pro-rata on remaining line net, last line takes
/// the rounding remainder, never exceeding a line's net.
/// </summary>
public sealed class PricingRule : IAuditable
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    /// <summary>PERCENT_OFF | AMOUNT_OFF | THRESHOLD | BOGO | BUNDLE | COUPON_PERCENT | COUPON_FLAT</summary>
    public string RuleType { get; private set; } = "PERCENT_OFF";
    public int Priority { get; private set; } = 100;
    public bool Stackable { get; private set; }
    public string? ExclusivityGroup { get; private set; }
    public Guid? SkuId { get; private set; }
    public Guid? CategoryId { get; private set; }
    public decimal? MinQty { get; private set; }
    public decimal? ThresholdAmount { get; private set; }
    public decimal Value { get; private set; }
    public decimal? MaxDiscountAmount { get; private set; }
    public decimal? BuyQty { get; private set; }
    public decimal? GetQty { get; private set; }
    public string? BundleSkuIdsJson { get; private set; }
    public string? CouponCode { get; private set; }
    public DateTimeOffset? ValidFrom { get; private set; }
    public DateTimeOffset? ValidTo { get; private set; }
    public string Status { get; private set; } = "DRAFT";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private PricingRule() { }

    public static readonly string[] RuleTypes =
        { "PERCENT_OFF", "AMOUNT_OFF", "THRESHOLD", "BOGO", "BUNDLE", "COUPON_PERCENT", "COUPON_FLAT" };

    public static Result<PricingRule> Create(string code, string name, string ruleType, int priority,
        bool stackable, string? exclusivityGroup, Guid? skuId, Guid? categoryId, decimal? minQty,
        decimal? thresholdAmount, decimal value, decimal? maxDiscountAmount, decimal? buyQty,
        decimal? getQty, IReadOnlyList<Guid>? bundleSkuIds, string? couponCode,
        DateTimeOffset? validFrom, DateTimeOffset? validTo)
    {
        var type = (ruleType ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
            return Result<PricingRule>.Failure(Errors.Validation("Rule code and name are required."));
        if (!RuleTypes.Contains(type))
            return Result<PricingRule>.Failure(Errors.Validation($"RuleType must be one of {string.Join(", ", RuleTypes)}."));
        if (value <= 0) return Result<PricingRule>.Failure(Errors.Validation("Rule value must be positive."));
        if (type is "PERCENT_OFF" or "COUPON_PERCENT" && value > 100)
            return Result<PricingRule>.Failure(Errors.Validation("Percent rule value cannot exceed 100."));
        if (type == "BOGO" && (buyQty is not > 0 || getQty is not > 0 || skuId is null))
            return Result<PricingRule>.Failure(Errors.Validation("BOGO needs SkuId, BuyQty and GetQty."));
        if (type == "BUNDLE" && (bundleSkuIds is null || bundleSkuIds.Count < 2))
            return Result<PricingRule>.Failure(Errors.Validation("BUNDLE needs at least two bundle SKUs."));
        if (type == "THRESHOLD" && thresholdAmount is not > 0)
            return Result<PricingRule>.Failure(Errors.Validation("THRESHOLD needs ThresholdAmount."));
        if (type.StartsWith("COUPON") && string.IsNullOrWhiteSpace(couponCode))
            return Result<PricingRule>.Failure(Errors.Validation("Coupon rules need a CouponCode."));
        if (validFrom.HasValue && validTo.HasValue && validTo < validFrom)
            return Result<PricingRule>.Failure(Errors.Validation("ValidTo cannot be before ValidFrom."));
        return Result<PricingRule>.Success(new PricingRule
        {
            Code = code.Trim().ToUpperInvariant(), Name = name.Trim(), RuleType = type,
            Priority = priority, Stackable = stackable,
            ExclusivityGroup = string.IsNullOrWhiteSpace(exclusivityGroup) ? null : exclusivityGroup.Trim().ToUpperInvariant(),
            SkuId = skuId, CategoryId = categoryId, MinQty = minQty, ThresholdAmount = thresholdAmount,
            Value = value, MaxDiscountAmount = maxDiscountAmount, BuyQty = buyQty, GetQty = getQty,
            BundleSkuIdsJson = bundleSkuIds is null ? null : JsonSerializer.Serialize(bundleSkuIds),
            CouponCode = string.IsNullOrWhiteSpace(couponCode) ? null : couponCode.Trim().ToUpperInvariant(),
            ValidFrom = validFrom, ValidTo = validTo,
        });
    }

    public IReadOnlyList<Guid> BundleSkuIds => BundleSkuIdsJson is null
        ? Array.Empty<Guid>()
        : JsonSerializer.Deserialize<List<Guid>>(BundleSkuIdsJson) ?? new List<Guid>();

    public bool IsActiveOn(DateTimeOffset at) => Status == "ACTIVE"
        && (ValidFrom is null || ValidFrom <= at) && (ValidTo is null || ValidTo >= at);
    public Result Activate()
    {
        if (Status == "ARCHIVED") return Result.Failure(Errors.Validation("An archived rule cannot be activated."));
        Status = "ACTIVE"; return Result.Success();
    }
    public void Archive() => Status = "ARCHIVED";
}

public sealed record QuoteLine(Guid SkuId, Guid? CategoryId, decimal Qty, decimal UnitPrice);
public sealed record QuoteLineResult(Guid SkuId, decimal Qty, decimal UnitPrice, decimal Gross,
    decimal Discount, decimal Net, IReadOnlyList<string> AppliedRuleCodes);
public sealed record RuleTrace(string RuleCode, string RuleType, bool Applied, decimal Discount, string Reason);
public sealed record PriceQuote(decimal GrossTotal, decimal DiscountTotal, decimal NetTotal,
    IReadOnlyList<QuoteLineResult> Lines, IReadOnlyList<RuleTrace> Trace, string Explain);

public static class PricingEngine
{
    public static Result<PriceQuote> Quote(IReadOnlyList<QuoteLine> lines,
        IReadOnlyList<PricingRule> rules, IReadOnlyList<string>? couponCodes, DateTimeOffset asOf)
    {
        if (lines is null || lines.Count == 0)
            return Result<PriceQuote>.Failure(Errors.Validation("Quote needs at least one line."));
        if (lines.Any(l => l.Qty <= 0 || l.UnitPrice < 0))
            return Result<PriceQuote>.Failure(Errors.Validation("Line qty must be positive and unit price non-negative."));
        var coupons = (couponCodes ?? Array.Empty<string>())
            .Select(c => c.Trim().ToUpperInvariant()).ToHashSet();
        var gross = lines.Select(l => Round(l.Qty * l.UnitPrice)).ToArray();
        var remaining = gross.ToArray();
        var lineDiscount = new decimal[lines.Count];
        var lineRules = lines.Select(_ => new List<string>()).ToArray();
        var trace = new List<RuleTrace>();
        var appliedGroups = new HashSet<string>();
        var anyApplied = false;
        var stoppedByExclusive = false;

        foreach (var rule in rules.OrderBy(r => r.Priority).ThenBy(r => r.Code))
        {
            void Reject(string reason) => trace.Add(new RuleTrace(rule.Code, rule.RuleType, false, 0, reason));
            if (stoppedByExclusive) { Reject("Skipped: an exclusive rule already applied."); continue; }
            if (!rule.IsActiveOn(asOf)) { Reject($"Not active on {asOf:yyyy-MM-dd} (status {rule.Status})."); continue; }
            if (rule.ExclusivityGroup is { } group && appliedGroups.Contains(group))
            { Reject($"Exclusivity group {group} already applied."); continue; }
            if (!rule.Stackable && anyApplied)
            { Reject("Exclusive rule cannot stack on already-applied rules."); continue; }
            if (rule.RuleType.StartsWith("COUPON") &&
                (rule.CouponCode is null || !coupons.Contains(rule.CouponCode)))
            { Reject("Coupon code not presented."); continue; }

            // Eligible line indexes by SKU/category condition.
            var eligible = Enumerable.Range(0, lines.Count).Where(i =>
                (rule.SkuId is null || lines[i].SkuId == rule.SkuId) &&
                (rule.CategoryId is null || lines[i].CategoryId == rule.CategoryId)).ToList();
            if (eligible.Count == 0) { Reject("No eligible lines for SKU/category condition."); continue; }
            if (rule.MinQty is { } minQty && eligible.Sum(i => lines[i].Qty) < minQty)
            { Reject($"Eligible qty below minimum {minQty}."); continue; }

            var eligibleNet = eligible.Sum(i => remaining[i]);
            var basketNet = remaining.Sum();
            decimal discount;
            string reason;
            switch (rule.RuleType)
            {
                case "PERCENT_OFF":
                case "COUPON_PERCENT":
                    discount = Round(eligibleNet * rule.Value / 100m);
                    reason = $"{rule.Value}% off eligible net {eligibleNet:0.00}.";
                    break;
                case "AMOUNT_OFF":
                case "COUPON_FLAT":
                    discount = Math.Min(rule.Value, eligibleNet);
                    reason = $"Flat {rule.Value:0.00} off eligible lines.";
                    break;
                case "THRESHOLD":
                    if (basketNet < rule.ThresholdAmount!.Value)
                    { Reject($"Basket net {basketNet:0.00} below threshold {rule.ThresholdAmount:0.00}."); continue; }
                    discount = Math.Min(rule.Value, eligibleNet);
                    reason = $"Threshold {rule.ThresholdAmount:0.00} reached: {rule.Value:0.00} off.";
                    break;
                case "BOGO":
                {
                    var qty = eligible.Sum(i => lines[i].Qty);
                    var freeUnits = Math.Floor(qty / (rule.BuyQty!.Value + rule.GetQty!.Value)) * rule.GetQty.Value;
                    if (freeUnits <= 0) { Reject("Basket does not reach the BOGO quantity."); continue; }
                    discount = Round(Math.Min(freeUnits * eligible.Min(i => lines[i].UnitPrice), eligibleNet));
                    reason = $"Buy {rule.BuyQty} get {rule.GetQty}: {freeUnits} free unit(s).";
                    break;
                }
                case "BUNDLE":
                {
                    var sets = rule.BundleSkuIds.Select(sku =>
                        lines.Where(l => l.SkuId == sku).Sum(l => l.Qty)).DefaultIfEmpty(0).Min();
                    if (sets <= 0) { Reject("Bundle incomplete: not every bundle SKU is in the basket."); continue; }
                    eligible = Enumerable.Range(0, lines.Count)
                        .Where(i => rule.BundleSkuIds.Contains(lines[i].SkuId)).ToList();
                    eligibleNet = eligible.Sum(i => remaining[i]);
                    discount = rule.Value <= 100 && rule.MaxDiscountAmount is not null
                        ? Round(eligibleNet * rule.Value / 100m)
                        : Math.Min(Round(sets * rule.Value), eligibleNet);
                    reason = $"{sets} complete bundle set(s).";
                    break;
                }
                default:
                    Reject("Unknown rule type."); continue;
            }
            if (rule.MaxDiscountAmount is { } cap && discount > cap) discount = cap;
            discount = Math.Min(Round(discount), eligibleNet);
            if (discount <= 0) { Reject("Computed discount is zero."); continue; }

            // Pro-rata allocation on remaining line net.
            var allocated = 0m;
            for (var k = 0; k < eligible.Count; k++)
            {
                var i = eligible[k];
                var share = k == eligible.Count - 1
                    ? discount - allocated
                    : Round(discount * remaining[i] / eligibleNet);
                share = Math.Min(share, remaining[i]);
                allocated += share;
                remaining[i] -= share;
                lineDiscount[i] += share;
                if (share > 0 && !lineRules[i].Contains(rule.Code)) lineRules[i].Add(rule.Code);
            }
            trace.Add(new RuleTrace(rule.Code, rule.RuleType, true, discount, reason));
            anyApplied = true;
            if (rule.ExclusivityGroup is { } g) appliedGroups.Add(g);
            if (!rule.Stackable) stoppedByExclusive = true;
        }

        var lineResults = lines.Select((l, i) => new QuoteLineResult(l.SkuId, l.Qty, l.UnitPrice,
            gross[i], lineDiscount[i], remaining[i], lineRules[i])).ToList();
        var applied = trace.Where(t => t.Applied).ToList();
        var explain = applied.Count == 0
            ? "No promotion applied; basket at list price."
            : string.Join(" ", applied.Select(t => $"{t.RuleCode}: -{t.Discount:0.00} ({t.Reason})"));
        return Result<PriceQuote>.Success(new PriceQuote(gross.Sum(), lineDiscount.Sum(),
            remaining.Sum(), lineResults, trace, explain));
    }

    private static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}
