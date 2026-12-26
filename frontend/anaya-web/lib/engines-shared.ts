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

export const SEVERITIES = ['LOW', 'MEDIUM', 'HIGH', 'CRITICAL'] as const;

// --- Planning: replenishment suggestions + OTB (backend DTOs) ---
export type ReplenishmentSuggestion = {
  id: string; skuId: string; storeId: string; suggestedQty: number;
  reason: string | null; status: string; approvedBy: string | null;
  createdAt: string; updatedAt: string; version: number;
};
export type OtbBudget = {
  id: string; period: string; categoryId: string | null;
  budgetAmount: number; spentAmount: number;
  createdAt?: string; updatedAt?: string; version?: number;
};
/** Commitment created this session (backend has release but NO list endpoint). */
export type OtbCommitment = {
  id: string; otbBudgetId: string; purchaseOrderId: string;
  amount: number; decision: string; status: string;
};
/** Lifecycle PENDING → APPROVED/REJECTED, APPROVED → ORDERED. */
export function suggestionActions(status: string): string[] {
  if (status === 'PENDING') return ['approve', 'reject'];
  if (status === 'APPROVED') return ['mark-ordered'];
  return [];
}

// --- Exceptions: cases + notes ---
export type ExceptionCaseRow = {
  id: string; caseNumber: string; title: string; status: string;
  severity: string | null; ruleCode: string | null;
  assignedTo: string | null; slaDueAt: string | null;
  escalationLevel: number; sourceType?: string; openedAt?: string;
};
export type CaseNote = {
  id: string; caseId: string; author: string; note: string; createdAt: string;
};
/** OPEN → INVESTIGATING → RESOLVED → CLOSED (resolve also from OPEN). */
export function caseActions(status: string): string[] {
  switch (status) {
    case 'OPEN': return ['assign', 'start-investigation', 'resolve'];
    case 'INVESTIGATING': return ['assign', 'resolve'];
    case 'RESOLVED': return ['close'];
    default: return [];
  }
}

/** Validate a user-entered before/after JSON pair + explain. No fabrication:
 * both images and the explanation must be typed by the proposer. */
export function validateProposal(beforeJson: string, afterJson: string, explain: string):
  { error?: string } {
  if (!beforeJson.trim()) return { error: 'Before image (JSON) is required — enter the current value.' };
  if (!afterJson.trim()) return { error: 'After image (JSON) is required — enter the proposed value.' };
  try { JSON.parse(beforeJson); } catch { return { error: 'Before image is not valid JSON.' }; }
  try { JSON.parse(afterJson); } catch { return { error: 'After image is not valid JSON.' }; }
  if (beforeJson.trim() === afterJson.trim())
    return { error: 'Before and after are identical — nothing to approve.' };
  if (!explain.trim()) return { error: 'Explain is required — why is this change proposed?' };
  return {};
}

const GUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
export function isGuid(value: string): boolean { return GUID_RE.test(value.trim()); }

// --- Production: work orders, BOMs, work centres (backend DTOs) ---
export type WorkOrder = {
  id: string; woNumber: string; bomId: string; fgSkuId: string;
  storeId: string; qtyPlanned: number; qtyProduced: number; status: string;
  plannedStart: string; plannedEnd: string | null;
};
export type Bom = {
  id: string; fgSkuId: string; version: number; status: string;
  effectiveFrom: string | null;
  lines?: { id: string; rawSkuId: string; qtyPerUnit: number; scrapPct: number | null }[];
};
export type WorkCentre = {
  id: string; code: string; name: string; capacityPerDay: number | null;
};
/** DRAFT→RELEASED→IN_PROGRESS→QC_PENDING→COMPLETED→CLOSED; cancel early. */
export function workOrderActions(status: string): string[] {
  switch (status) {
    case 'DRAFT': return ['release', 'cancel'];
    case 'RELEASED': return ['start', 'cancel'];
    case 'IN_PROGRESS': return ['submit-for-qc', 'cancel'];
    case 'QC_PENDING': return ['complete'];
    case 'COMPLETED': return ['close'];
    default: return [];
  }
}
export const SUBCONTRACT_LEGS = [
  'MATERIAL_ISSUE', 'FG_RECEIPT', 'SCRAP_RECEIPT', 'BYPRODUCT_RECEIPT', 'MATERIAL_RETURN',
] as const;

/** Parse BOM lines: one per line "rawSkuId, qtyPerUnit[, scrapPct]". */
export function parseBomLines(text: string): {
  lines: { rawSkuId: string; uomId: null; qtyPerUnit: number; scrapPct: number | null }[];
  error?: string;
} {
  const lines = [];
  for (const raw of text.split('\n').map((l) => l.trim()).filter(Boolean)) {
    const [rawSkuId, qty, scrap] = raw.split(',').map((s) => s?.trim());
    if (!rawSkuId || !isGuid(rawSkuId))
      return { lines: [], error: `BOM line "${raw}": first field must be the raw SKU id (guid).` };
    const qtyPerUnit = Number(qty);
    if (!Number.isFinite(qtyPerUnit) || qtyPerUnit <= 0)
      return { lines: [], error: `BOM line "${raw}": qtyPerUnit must be > 0.` };
    const scrapPct = scrap === undefined || scrap === '' ? null : Number(scrap);
    if (scrapPct !== null && (!Number.isFinite(scrapPct) || scrapPct < 0))
      return { lines: [], error: `BOM line "${raw}": scrapPct must be >= 0.` };
    lines.push({ rawSkuId, uomId: null, qtyPerUnit, scrapPct });
  }
  return { lines };
}
