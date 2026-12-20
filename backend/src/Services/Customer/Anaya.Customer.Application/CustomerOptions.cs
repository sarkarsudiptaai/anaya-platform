namespace Anaya.Customer.Application;

/// <summary>
/// Slice 10 Part A configuration (appsettings "CustomerIdentity" /
/// "Loyalty", bound in Infrastructure DI; defaults here are the adopted,
/// reversible starting values — Babi can change them in config without a
/// code change). D-3 phone-first identity: IN (+91, 10 digits) default.
/// Loyalty earn: 1 point per ₹100 of earn base at tier multiplier 1.0,
/// points worth ₹0.25 for liability, expiring after 12 months. These are
/// configuration, not frozen business rules.
/// </summary>
public sealed class CustomerIdentityOptions
{
    public string DefaultCountryCode { get; set; } = "91";
    public int NationalNumberLength { get; set; } = 10;
}

public sealed class LoyaltyOptions
{
    public bool EarnEnabled { get; set; } = true;
    /// <summary>Points per rupee of earn base (0.01 = 1 pt / ₹100).</summary>
    public decimal EarnPointsPerRupee { get; set; } = 0.01m;
    /// <summary>Earn on the tax-inclusive grand total when true; on
    /// (GrandTotal − TaxTotal) when false (needs the enriched event).</summary>
    public bool EarnOnTaxInclusiveTotal { get; set; } = true;
    public decimal MinimumBillAmount { get; set; }
    public int MaxPointsPerSale { get; set; }
    /// <summary>Stores that never earn (exclusion config).</summary>
    public List<Guid> ExcludedStoreIds { get; set; } = new();
    /// <summary>SKUs whose line amount is excluded from the earn base
    /// (needs LineAmount on the event; old payloads without it earn on
    /// the full base — documented, not guessed).</summary>
    public List<Guid> ExcludedSkuIds { get; set; } = new();
    public int PointsExpiryMonths { get; set; } = 12;
    /// <summary>Rupee value of one point, for the liability feed.</summary>
    public decimal PointValueRupees { get; set; } = 0.25m;
    /// <summary>Expiry sweep interval for the worker (hours).</summary>
    public int ExpirySweepIntervalHours { get; set; } = 24;
    /// <summary>Default udhaar due period in days when a debit names none.</summary>
    public int CreditDueDays { get; set; } = 30;
}
