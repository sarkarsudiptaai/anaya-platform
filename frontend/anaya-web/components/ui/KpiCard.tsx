export type TrendDirection = "up" | "down" | "flat";
export type SparkTone = "teal" | "green" | "amber" | "red";

export type KpiCardProps = {
  label: string;
  value: string;
  /** Trend line, e.g. { direction: "up", text: "up on last week · 62 bills" }. */
  trend?: { direction: TrendDirection; text: string };
  /** Plain muted line shown when there is no trend. */
  sub?: string;
  /** Sparkline values — rendered as an inline SVG polyline, no chart library. */
  spark?: number[];
  sparkTone?: SparkTone;
};

const SPARK_STROKE: Record<SparkTone, string> = {
  teal: "#14b8a6",
  green: "#22c55e",
  amber: "#f59e0b",
  red: "#ef4444",
};

/** Normalise values into "x,y x,y …" points for a 100×36 viewBox. */
function sparkPoints(values: number[]): string {
  if (values.length === 0) return "";
  const min = Math.min(...values);
  const max = Math.max(...values);
  const range = max - min || 1;
  return values
    .map((value, index) => {
      const x = values.length === 1 ? 50 : (index / (values.length - 1)) * 100;
      const y = 32 - ((value - min) / range) * 28;
      return `${x.toFixed(1)},${y.toFixed(1)}`;
    })
    .join(" ");
}

/**
 * KPI card: label, big value, trend line and an inline SVG sparkline.
 * Server Component.
 *
 * Example — figures from lib/demo-data.ts, the only numbers the UI may show:
 * <KpiCard label="Sales today" value="₹18,450"
 *   trend={{ direction: "up", text: "up on last week · 62 bills" }}
 *   spark={[12, 18, 15, 26, 34, 42]} sparkTone="green" />
 */
export default function KpiCard({
  label,
  value,
  trend,
  sub,
  spark,
  sparkTone = "teal",
}: KpiCardProps) {
  const arrow =
    trend?.direction === "up" ? "↑" : trend?.direction === "down" ? "↓" : "—";
  const trendClass =
    trend?.direction === "up"
      ? "text-success"
      : trend?.direction === "down"
        ? "text-danger"
        : "text-muted";

  return (
    <div className="rounded-[10px] border border-panel-border bg-panel px-4 py-3.5">
      <div className="text-[13px] text-muted">{label}</div>
      <div className="my-0.5 text-[28px] font-bold leading-tight text-ink-strong">
        {value}
      </div>
      {trend ? (
        <div className={`text-[13px] ${trendClass}`}>
          {arrow} {trend.text}
        </div>
      ) : sub ? (
        <div className="text-[13px] text-muted">{sub}</div>
      ) : null}
      {spark && spark.length > 1 ? (
        <svg
          className="mt-1.5 h-9 w-full"
          viewBox="0 0 100 36"
          aria-hidden="true"
        >
          <polyline
            points={sparkPoints(spark)}
            fill="none"
            stroke={SPARK_STROKE[sparkTone]}
            strokeWidth="2"
          />
        </svg>
      ) : null}
    </div>
  );
}
