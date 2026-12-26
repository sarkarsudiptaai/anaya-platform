// Server-only typed clients for Slice 13 deterministic engines through the
// Gateway (/planning, /exceptions, /reporting, /production prefixes).
// Honest unreachable/forbidden state; never demo figures.
import 'server-only';
import { gatewayFetch, gatewayJson } from './gateway';
import type { ApiResult } from './api';
import type { MutationResult } from './pos-api';
import type {
  Bom, CalendarPeriod, CapacityRow, CaseNote, Coverage, DetectionRule,
  ExceptionCaseRow, Execution, OpenCase, OtbBudget, ReplenishmentSuggestion,
  ReportSchedule, WorkCentre, WorkOrder,
} from './engines-shared';

async function get<T>(path: string): Promise<ApiResult<T>> {
  try {
    const result = await gatewayJson<T>(path);
    if (!result.ok || result.data === null)
      return { live: false, status: result.status, kind: result.kind, data: null };
    return { live: true, status: result.status, kind: 'live', data: result.data };
  } catch {
    return { live: false, status: 0, kind: 'unreachable', data: null };
  }
}
async function mutate<T>(path: string, method: string, body?: unknown): Promise<MutationResult<T>> {
  let res: Response;
  try {
    res = await gatewayFetch(path, { method, body: body === undefined ? undefined : JSON.stringify(body) });
  } catch { return { ok: false, status: 0, data: null, error: 'Could not reach the Anaya services.' }; }
  if (!res.ok) {
    let detail: string | undefined;
    try { const b = (await res.json()) as { detail?: unknown; title?: unknown };
      if (typeof b.detail === 'string') detail = b.detail;
      else if (typeof b.title === 'string') detail = b.title; } catch { /* below */ }
    return { ok: false, status: res.status, data: null,
      error: detail ?? (res.status === 403 ? 'You do not have permission for this step.'
        : res.status === 404 ? 'Not found.' : `The services answered ${res.status}.`) };
  }
  if (res.status === 204) return { ok: true, status: 204, data: null };
  const text = await res.text();
  try { return { ok: true, status: res.status, data: JSON.parse(text) as T }; }
  catch { return { ok: true, status: res.status, data: text as unknown as T }; }
}
const post = <T>(p: string, b?: unknown) => mutate<T>(p, 'POST', b);

const P = '/planning/api/engines';
const X = '/exceptions/api/engines';
const R = '/reporting/api/engines';
const M = '/production/api/engines';

// Planning (S-E11.11)
export const listCalendar = () => get<CalendarPeriod[]>(`${P}/calendar`);
export const createCalendar = (b: unknown) => post(`${P}/calendar`, b);
export const recordActual = (b: unknown) => post(`${P}/actuals`, b);
export const runForecast = (b: unknown) => post<Record<string, unknown>>(`${P}/forecast/run`, b);
export const forecastAccuracy = (skuId: string, storeId: string) =>
  get<{ wape: number | null; bias: number | null; pairs: number }>(
    `${P}/forecast/accuracy?skuId=${skuId}&storeId=${storeId}`);
export const commitOtb = (b: unknown) => post<Record<string, unknown>>(`${P}/otb/commit`, b);
export const computeReplenishment = (b: unknown) =>
  post<Record<string, unknown>>(`${P}/replenishment/compute`, b);

// Exceptions (S-E11.12)
export const listRules = () => get<DetectionRule[]>(`${X}/rules`);
export const upsertRule = (b: unknown) => post<DetectionRule>(`${X}/rules`, b);
export const evaluateDetection = (b: unknown) => post<Record<string, unknown>>(`${X}/evaluate`, b);
export const slaSweep = (autoCloseAfterDays: number) => post<Record<string, unknown>>(`${X}/sla-sweep?autoCloseAfterDays=${autoCloseAfterDays}`);
export const approvalsInbox = () =>
  get<{ pendingApprovals: Execution[]; openCases: OpenCase[] }>(`${X}/approvals-inbox`);
export const listExecutions = () => get<Execution[]>(`${X}/executions`);
export const proposeExecution = (b: unknown) => post<Execution>(`${X}/executions`, b);
export const decideExecution = (id: string, approve: boolean) =>
  post<Execution>(`${X}/executions/${id}/${approve ? 'approve' : 'reject'}`);
export const executeExecution = (id: string, rollback: boolean) =>
  post<Execution>(`${X}/executions/${id}/${rollback ? 'rollback' : 'execute'}`);
export const verifyAudit = () =>
  get<{ entries: number; intact: boolean; firstBrokenIndex: number }>(`${X}/audit/verify`);

// Reporting (S-E11.13)
export const kpiCoverage = () => get<Coverage>(`${R}/coverage`);
export const computeKpi = (b: unknown) => post<Record<string, unknown>>(`${R}/kpi/compute`, b);
export const recomputeKpis = (period: string) =>
  post<Record<string, unknown>>(`${R}/recompute?period=${encodeURIComponent(period)}`);
export const snapshotFreshness = () =>
  get<{ maxAgeHours: number; staleCount: number; rows: Record<string, unknown>[] }>(`${R}/freshness`);
export const listSchedules = () => get<ReportSchedule[]>(`${R}/schedules`);
export const createSchedule = (b: unknown) => post<ReportSchedule>(`${R}/schedules`, b);
export const runDueSchedules = () => post<Record<string, unknown>>(`${R}/schedules/run-due`);

// Production (S-E11.9)
export const capacityBoard = () => get<CapacityRow[]>(`${M}/capacity-board?plannedQty=100&workingDays=5`);
export const runMrp = (b: unknown) => post<Record<string, unknown>>(`${M}/mrp`, b);
export const addRouting = (b: unknown) => post<Record<string, unknown>>(`${M}/routing`, b);
export const addSubcontractLeg = (orderId: string, b: unknown) =>
  post<Record<string, unknown>>(`${M}/subcontract/${orderId}/legs`, b);
export const costVariance = (workOrderId: string, b: unknown) =>
  post<Record<string, unknown>>(`${M}/work-orders/${workOrderId}/cost-variance`, b);
export const recordProductionActual = (b: unknown) => post(`${M}/actuals`, b);

// --- Critical/High gap endpoints (list + lifecycle) ---
type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };

// Planning suggestions / OTB budgets + commitment release.
// NOTE: backend has NO GET otb/commitments list endpoint — only commit +
// release by id. The UI lists budgets and tracks session commitments.
export const listSuggestions = (status?: string) =>
  get<Paged<ReplenishmentSuggestion>>(
    `/planning/api/replenishment-suggestions?page=1&pageSize=100${status ? `&status=${encodeURIComponent(status)}` : ''}`);
export const suggestionAction = (id: string, verb: string, linkedDocumentId?: string | null) =>
  post<ReplenishmentSuggestion>(
    `/planning/api/replenishment-suggestions/${id}/${verb}`,
    verb === 'mark-ordered' ? { linkedDocumentId: linkedDocumentId ?? null } : undefined);
export const listOtbBudgets = () =>
  get<Paged<OtbBudget>>('/planning/api/otb-budgets?page=1&pageSize=100');
export const releaseOtb = (id: string) =>
  post<Record<string, unknown>>(`${P}/otb/commitments/${id}/release`);

// Exceptions cases + notes (all statuses, so RESOLVED can be closed)
export const listCases = () =>
  get<Paged<ExceptionCaseRow>>('/exceptions/api/exception-cases?page=1&pageSize=100');
export const caseAction = (id: string, verb: string) =>
  post<ExceptionCaseRow>(`/exceptions/api/exception-cases/${id}/${verb}`);
export const assignCase = (id: string, assignedTo: string) =>
  post<ExceptionCaseRow>(`/exceptions/api/exception-cases/${id}/assign`, { assignedTo });
export const listCaseNotes = (caseId: string) =>
  get<Paged<CaseNote>>(`/exceptions/api/exception-cases/${caseId}/notes?page=1&pageSize=100`);
export const addCaseNote = (caseId: string, note: string) =>
  post<CaseNote>('/exceptions/api/case-notes', { caseId, note });

// Production work orders / BOMs / work centres
export const listWorkOrders = () =>
  get<Paged<WorkOrder>>('/production/api/work-orders?page=1&pageSize=100');
export const createWorkOrder = (b: unknown) =>
  post<WorkOrder>('/production/api/work-orders', b);
export const workOrderAction = (id: string, verb: string) =>
  post<WorkOrder>(`/production/api/work-orders/${id}/${verb}`);
export const listBoms = () =>
  get<Paged<Bom>>('/production/api/boms?page=1&pageSize=100');
export const createBom = (b: unknown) => post<Bom>('/production/api/boms', b);
export const addBomLine = (id: string, b: unknown) =>
  post<Bom>(`/production/api/boms/${id}/lines`, b);
export const activateBom = (id: string) =>
  post<Bom>(`/production/api/boms/${id}/activate`);
export const listWorkCentres = () =>
  get<Paged<WorkCentre>>('/production/api/work-centres?page=1&pageSize=100');
export const createWorkCentre = (b: unknown) =>
  post<WorkCentre>('/production/api/work-centres', b);
export const capacityBoardFor = (plannedQty: number, workingDays: number) =>
  get<CapacityRow[]>(`${M}/capacity-board?plannedQty=${plannedQty}&workingDays=${workingDays}`);
