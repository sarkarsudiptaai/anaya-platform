export type PillTone = "green" | "amber" | "red" | "blue" | "neutral";

const TONE_CLASSES: Record<PillTone, string> = {
  green: "border-success/40 bg-success/15 text-success-soft",
  amber: "border-warning/40 bg-warning/15 text-warning-soft",
  red: "border-danger/40 bg-danger/15 text-danger-soft",
  blue: "border-info/40 bg-info/15 text-info-soft",
  neutral: "border-panel-border bg-panel-border/50 text-muted",
};

export type StatusPillProps = {
  tone: PillTone;
  children: React.ReactNode;
};

/**
 * Small status pill — e.g. "delivered" (green), "pending" (amber),
 * "needs you" (red), "approved" (green). Plain text, no emoji.
 */
export default function StatusPill({ tone, children }: StatusPillProps) {
  return (
    <span
      className={`inline-block whitespace-nowrap rounded-full border px-2.5 py-0.5 text-xs font-semibold ${TONE_CLASSES[tone]}`}
    >
      {children}
    </span>
  );
}
