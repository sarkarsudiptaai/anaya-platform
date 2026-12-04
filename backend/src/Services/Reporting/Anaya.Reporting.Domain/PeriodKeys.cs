namespace Anaya.Reporting.Domain;

/// <summary>
/// Period keys. The key format follows the D8 granularity of the KPI
/// (see REPORTING_D8_EXTRACT.md): daily KPIs key by day, weekly KPIs by
/// ISO week, monthly KPIs by month. A KPI whose period comes from an event
/// (K47 — Planning's ForecastEvaluated carries the forecast period) uses
/// the event's period string verbatim, never a key computed here.
/// </summary>
public static class PeriodKeys
{
    public static string Day(DateTimeOffset at) => at.ToString("yyyy-MM-dd");

    public static string Month(DateTimeOffset at) => at.ToString("yyyy-MM");

    public static string Week(DateTimeOffset at)
    {
        var isoWeek = System.Globalization.ISOWeek.GetWeekOfYear(at.DateTime);
        var isoYear = System.Globalization.ISOWeek.GetYear(at.DateTime);
        return $"{isoYear}-W{isoWeek:00}";
    }

    /// <summary>
    /// The period key for a KPI fed from an event timestamp, per the D8
    /// granularity of that KPI. Daily: K01, K02, K04, K08, K09, K13, K15,
    /// K33, K38, K40, K49. Weekly: K05, K18, K26, K31. Monthly: K06, K07,
    /// K11, K17, K20, K22, K23, K24, K39, K43, K44. K47 uses the event's
    /// own period and never calls this method.
    /// </summary>
    public static string ForKpi(string kpiId, DateTimeOffset at) => kpiId switch
    {
        "K05" or "K18" or "K26" or "K31" => Week(at),
        "K06" or "K07" or "K11" or "K17" or "K20" or "K22" or "K23" or "K24"
            or "K39" or "K43" or "K44" => Month(at),
        _ => Day(at),
    };

    /// <summary>
    /// The trailing day-period keys ending on <paramref name="at"/> (the
    /// day itself included), used to read the trailing sales average for
    /// K13 (days of cover — trailing period set by policy, 28 days here,
    /// the example period D8 names).
    /// </summary>
    public static IReadOnlyList<string> TrailingDays(DateTimeOffset at, int days)
    {
        var keys = new List<string>(days);
        for (var i = days - 1; i >= 0; i--)
        {
            keys.Add(Day(at.AddDays(-i)));
        }

        return keys;
    }
}
