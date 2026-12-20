// Server-only typed client for Slice 11 platform config (S-E11.16/17)
// through the Gateway: Identity platform, Catalog platform, Pricing rules,
// Inventory stock policies, Reporting tenant KPIs. Honest unreachable
// state; never demo figures.
import 'server-only';

import { gatewayFetch, gatewayJson } from './gateway';
import type { ApiResult, Paged } from './api';
import type { MutationResult } from './pos-api';
import type {
  ApprovalChain, ApprovalRequest, AttributeDefinition, Calendar, EffectiveConfig,
  FiscalPeriod, NumberingSeries, PriceQuote, PricingRule, ReferenceCode, Setting,
  StockPolicy, TaxPreview, Template, TenantKpi, Workflow,
} from './platform-shared';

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

async function mutate<T>(path: string, init: RequestInit): Promise<MutationResult<T>> {
  let res: Response;
  try {
    res = await gatewayFetch(path, init);
  } catch {
    return { ok: false, status: 0, data: null, error: 'Could not reach the Anaya services.' };
  }
  if (!res.ok) {
    let detail: string | undefined;
    try {
      const body = (await res.json()) as { detail?: unknown; title?: unknown };
      if (typeof body.detail === 'string') detail = body.detail;
      else if (typeof body.title === 'string') detail = body.title;
    } catch { /* status message below */ }
    return {
      ok: false, status: res.status, data: null,
      error: detail ?? (res.status === 403
        ? 'You do not have permission for this step.'
        : res.status === 404 ? 'Not found.'
        : `The services answered ${res.status}.`),
    };
  }
  if (res.status === 204) return { ok: true, status: 204, data: null };
  return { ok: true, status: res.status, data: (await res.json()) as T };
}

const post = <T>(path: string, body?: unknown) =>
  mutate<T>(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) });
const put = <T>(path: string, body: unknown) =>
  mutate<T>(path, { method: 'PUT', body: JSON.stringify(body) });

export const getEffectiveConfig = () => get<EffectiveConfig>('/identity/api/platform/config/effective');
export const listTemplates = () => get<Template[]>('/identity/api/platform/templates');
export const applyTemplate = (templateCode: string) =>
  post<{ summary: string }>('/identity/api/platform/templates/apply', { templateCode });
export const upsertSetting = (body: unknown) => put<Setting>('/identity/api/platform/settings', body);
export const upsertLabel = (body: unknown) => put('/identity/api/platform/labels', body);
export const listNumberingSeries = () =>
  get<Paged<NumberingSeries>>('/identity/api/platform/numbering/series?page=1&pageSize=50');
export const createNumberingSeries = (body: unknown) =>
  post<NumberingSeries>('/identity/api/platform/numbering/series', body);
export const allocateNumber = (body: unknown) =>
  post<{ numbers: string[] }>('/identity/api/platform/numbering/allocate', body);
export const listApprovalChains = () => get<ApprovalChain[]>('/identity/api/platform/approvals/chains');
export const createApprovalChain = (body: unknown) =>
  post<ApprovalChain>('/identity/api/platform/approvals/chains', body);
export const listApprovalRequests = () =>
  get<Paged<ApprovalRequest>>('/identity/api/platform/approvals/requests?page=1&pageSize=50&status=PENDING');
export const decideApproval = (id: string, decision: string, reason?: string) =>
  post<ApprovalRequest>(`/identity/api/platform/approvals/requests/${id}/decide`, { decision, reason });
export const listWorkflows = () => get<Workflow[]>('/identity/api/platform/workflows');
export const createWorkflow = (body: unknown) => post<Workflow>('/identity/api/platform/workflows', body);
export const listReferenceCodes = () =>
  get<ReferenceCode[]>('/identity/api/platform/reference-codes?activeOnly=false');
export const upsertReferenceCode = (body: unknown) =>
  put<ReferenceCode>('/identity/api/platform/reference-codes', body);
export const getCalendar = () => get<Calendar>('/identity/api/platform/calendar');
export const upsertCalendar = (body: unknown) => put<Calendar>('/identity/api/platform/calendar', body);
export const listFiscalPeriods = () => get<FiscalPeriod[]>('/identity/api/platform/calendar/periods');
export const generateFiscalPeriods = (fiscalYearStartYear: number) =>
  post<FiscalPeriod[]>('/identity/api/platform/calendar/periods/generate', { fiscalYearStartYear });
export const setPeriodStatus = (id: string, status: string) =>
  post<FiscalPeriod>(`/identity/api/platform/calendar/periods/${id}/status`, { status });

export const listAttributes = () =>
  get<AttributeDefinition[]>('/catalog/api/platform-catalog/attributes');
export const createAttribute = (body: unknown) =>
  post<AttributeDefinition>('/catalog/api/platform-catalog/attributes', body);
export const previewTax = (hsnCode: string, amount: number, interState: boolean) =>
  get<TaxPreview>(`/catalog/api/platform-catalog/tax/preview?hsnCode=${encodeURIComponent(hsnCode)}&amount=${amount}&interState=${interState}`);
export const createHsnTenantRate = (body: unknown) =>
  post('/catalog/api/platform-catalog/hsn-tenant-rates', body);

export const listPricingRules = () =>
  get<Paged<PricingRule>>('/pricing/api/pricing-rules?page=1&pageSize=50');
export const createPricingRule = (body: unknown) => post<PricingRule>('/pricing/api/pricing-rules', body);
export const quoteBasket = (body: unknown) => post<PriceQuote>('/pricing/api/pricing-rules/quote', body);

export const listStockPolicies = () => get<StockPolicy[]>('/inventory/api/stock-policies');
export const upsertStockPolicy = (body: unknown) => put<StockPolicy>('/inventory/api/stock-policies', body);

export const listTenantKpis = () => get<Paged<TenantKpi>>('/reporting/api/tenant-kpis?page=1&pageSize=50');
export const createTenantKpi = (body: unknown) => post<TenantKpi>('/reporting/api/tenant-kpis', body);
export const computeTenantKpi = (code: string, period: string) =>
  get<{ value: number; unit: string | null }>(
    `/reporting/api/tenant-kpis/${encodeURIComponent(code)}/compute?period=${encodeURIComponent(period)}`);
