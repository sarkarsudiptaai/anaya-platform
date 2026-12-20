// Slice 13 deterministic engines — shared types/helpers (Wave D screens:
// Planning S-E11.11, Exceptions S-E11.12, Reporting S-E11.13, Production
// S-E11.9, consolidated workbenches). No AI model in this slice: rules
// with thresholds, human approval, honest unfed-KPI naming.

export const FORECAST_METHODS = [
  'MOVING_AVERAGE', 'WEIGHTED_MOVING_AVERAGE', 'EXPONENTIAL_SMOOTHING',
  'SEASONAL_NAIVE', 'LINEAR_TREND',
] as const;

export const DETECTION_KINDS = [
  'ADJUSTMENT_VALUE', 'PRICE_CHANGE_PCT', 'VOID_COUNT', 'VOID_VALUE',
  'CASH_VARIANCE', 'MATCH_EXCEPTION_VALUE', 'FORECAST_ERROR_WAPE',
  'DISCOUNT_PCT', 'REFUND_VALUE', 'SHRINKAGE_PCT',
] as const;

export const NAMED_KPIS = [
  'K03', 'K06', 'K10', 'K12', 'K25', 'K28', 'K29', 'K30', 'K37', 'K46',
  'K50', 'K51', 'K52',
] as const;

export type CalendarPeriod = {
  id: string; code: string; granularity: string; startsOn: string;
  endsOn: string; isOpen: boolean;
};

export type DetectionRule = {
  id: string; code: string; kind: string; threshold: number;
  baseSeverity: string; slaHours: number; routeToUserId: string | null;
  isActive: boolean;
};

export type Execution = {
  id: string; recommendationType: string; entityId: string;
  sourceKind: string; beforeJson: string; afterJson: string;
  explain: string; status: string; proposedBy: string;
  approvedBy: string | null;
};

export type OpenCase = {
  id: string; caseNumber: string; title: string; status: string;
  severity: string | null; ruleCode: string | null;
  assignedTo: string | null; slaDueAt: string | null; escalationLevel: number;
};

export type Coverage = {
  total: number; fed: number; recorded: number;
  unfed: { kpi: string; reason: string }[];
  notes: { kpi: string; note: string }[];
};

export type ReportSchedule = {
  id: string; reportCode: string; cadence: string; recipientRole: string;
  channel: string; nextDueAt: string; lastIntentStatus: string; isActive: boolean;
};

export type CapacityRow = {
  workCentreId: string; code: string; name: string; requiredMinutes: number;
  availableMinutes: number; loadPct: number; overloaded: boolean;
};

/** Next monthly period codes after `from` (YYYY-MM), for forecast horizon. */
export function futurePeriods(from: string, count: number): string[] {
  const [y, m] = from.split('-').map(Number);
  if (!y || !m || m < 1 || m > 12) return [];
  return Array.from({ length: count }, (_, i) => {
    const total = y * 12 + (m - 1) + i + 1;
    const yy = Math.floor(total / 12);
    const mm = (total % 12) + 1;
    return `${yy}-${String(mm).padStart(2, '0')}`;
  });
}

/** Parse "name=value" lines into KPI components; bad lines are reported. */
export function parseComponents(text: string): {
  components: Record<string, number>; error?: string;
} {
  const components: Record<string, number> = {};
  for (const line of text.split('\n').map((l) => l.trim()).filter(Boolean)) {
    const eq = line.indexOf('=');
    if (eq <= 0) return { components, error: `Line "${line}" must be name=value.` };
    const name = line.slice(0, eq).trim();
    const value = Number(line.slice(eq + 1).trim());
    if (!Number.isFinite(value)) return { components, error: `"${name}" is not a number.` };
    components[name] = value;
  }
  return { components };
}

export function severityTone(severity: string | null): string {
  switch (severity) {
    case 'CRITICAL': return 'text-red-300';
    case 'HIGH': return 'text-amber-300';
    case 'MEDIUM': return 'text-yellow-200';
    default: return 'text-slate-300';
  }
}
