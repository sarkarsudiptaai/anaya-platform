// Server-only typed client for Integration (5017) through the Gateway
// (/integration prefix). Honest unreachable/forbidden state; no demo data.
import 'server-only';
import { gatewayFetch, gatewayJson } from './gateway';
import type { ApiResult } from './api';
import type { MutationResult } from './pos-api';
import type {
  AdapterPoint, ExternalSystem, HealthSummary, ImportRunResult,
  Webhook, WebhookDelivery,
} from './integration-shared';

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
    res = await gatewayFetch(path, {
      method,
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch {
    return { ok: false, status: 0, data: null, error: 'Could not reach the Anaya services.' };
  }
  if (!res.ok) {
    let detail: string | undefined;
    try {
      const b = (await res.json()) as { detail?: unknown; title?: unknown };
      if (typeof b.detail === 'string') detail = b.detail;
      else if (typeof b.title === 'string') detail = b.title;
    } catch { /* below */ }
    return {
      ok: false, status: res.status, data: null,
      error: detail ?? (res.status === 403
        ? 'You do not have permission for this step.'
        : res.status === 404 ? 'Not found.' : `The services answered ${res.status}.`),
    };
  }
  if (res.status === 204) return { ok: true, status: 204, data: null };
  const text = await res.text();
  try { return { ok: true, status: res.status, data: JSON.parse(text) as T }; }
  catch { return { ok: true, status: res.status, data: text as unknown as T }; }
}
const post = <T>(p: string, b?: unknown) => mutate<T>(p, 'POST', b);

type Paged<T> = { items: T[]; total: number };

export const listSystems = () =>
  get<Paged<ExternalSystem>>('/integration/api/external-systems?page=1&pageSize=100');
export const createSystem = (b: unknown) =>
  post<ExternalSystem>('/integration/api/external-systems', b);
export const listWebhooks = () =>
  get<Paged<Webhook>>('/integration/api/webhooks?page=1&pageSize=100');
export const createWebhook = (b: unknown) =>
  post<Webhook>('/integration/api/webhooks', b);
export const listDeliveries = (status?: string) =>
  get<Paged<WebhookDelivery>>(
    `/integration/api/webhook-deliveries?page=1&pageSize=50${status ? `&status=${status}` : ''}`);
export const adapterCatalog = () =>
  get<{ points: AdapterPoint[]; note: string }>('/integration/api/ops/adapters');
export const healthSummary = () =>
  get<HealthSummary>('/integration/api/ops/health-summary');
export const dispatchRun = () =>
  post<Record<string, number>>('/integration/api/ops/dispatch/run');
export const replayDelivery = (id: string) =>
  post(`/integration/api/ops/deliveries/${id}/replay`);
export const runImport = (b: unknown) =>
  post<ImportRunResult>('/integration/api/ops/import/run', b);
export const runExport = (b: unknown) =>
  post<Record<string, unknown>>('/integration/api/ops/export/run', b);

// --- Edit / activate / deactivate / delete (systems + webhooks) ---
const put = <T>(p: string, b: unknown) => mutate<T>(p, 'PUT', b);
const del = (p: string) => mutate(p, 'DELETE');
export const updateSystem = (id: string, b: unknown) =>
  put<ExternalSystem>(`/integration/api/external-systems/${id}`, b);
export const systemVerb = (id: string, verb: string) =>
  post<ExternalSystem>(`/integration/api/external-systems/${id}/${verb}`);
export const deleteSystem = (id: string) =>
  del(`/integration/api/external-systems/${id}`);
export const updateWebhook = (id: string, b: unknown) =>
  put<Webhook>(`/integration/api/webhooks/${id}`, b);
export const webhookVerb = (id: string, verb: string) =>
  post<Webhook>(`/integration/api/webhooks/${id}/${verb}`);
export const deleteWebhook = (id: string) =>
  del(`/integration/api/webhooks/${id}`);

export type DeliveriesPage = Paged<WebhookDelivery> & {
  page: number; pageSize: number;
  /** Set when the backend validator blocked the status filter and the
   * frontend scanned unfiltered pages instead (see below). */
  note?: string;
};

/**
 * Deliveries with status filter + pagination.
 * BACKEND LIMIT (verified in ListWebhookDeliveriesQueryValidator): the
 * status validator only allows PENDING/DELIVERED/FAILED and rejects
 * RETRYING/DEAD_LETTER with 400, even though the domain/DB have both.
 * So: try the server filter first (auto-upgrades when backend is fixed);
 * on a 400 for RETRYING/DEAD_LETTER, scan unfiltered pages (max 10x100)
 * and filter here, labelling the result honestly — total is then the
 * count among scanned rows, not a server total.
 */
export async function listDeliveriesPaged(
  status: string, page: number, pageSize = 20,
): Promise<ApiResult<DeliveriesPage>> {
  const q = `page=${page}&pageSize=${pageSize}${status ? `&status=${encodeURIComponent(status)}` : ''}`;
  const first = await get<Paged<WebhookDelivery>>(`/integration/api/webhook-deliveries?${q}`);
  if (first.live && first.data)
    return { ...first, data: { ...first.data, page, pageSize } };
  const blocked = (status === 'RETRYING' || status === 'DEAD_LETTER')
    && first.status === 400;
  if (!blocked) return { ...first, data: null };
  const scanned: WebhookDelivery[] = [];
  let serverTotal = 0;
  for (let p = 1; p <= 10; p++) {
    const r = await get<Paged<WebhookDelivery>>(
      `/integration/api/webhook-deliveries?page=${p}&pageSize=100`);
    if (!r.live || !r.data) return { ...r, data: null };
    serverTotal = r.data.total;
    scanned.push(...r.data.items);
    if (r.data.items.length < 100) break;
  }
  const matches = scanned.filter((d) => d.status === status);
  const items = matches.slice((page - 1) * pageSize, page * pageSize);
  return {
    live: true, status: 200, kind: 'live',
    data: {
      items, total: matches.length, page, pageSize,
      note: `Backend validator rejects status=${status} (only PENDING/DELIVERED/FAILED allowed), ` +
        `so these are ${status} matches among the first ${scanned.length} of ${serverTotal} deliveries scanned. ` +
        'Fix ListWebhookDeliveriesQueryValidator to allow RETRYING/DEAD_LETTER for a true server filter.',
    },
  };
}
