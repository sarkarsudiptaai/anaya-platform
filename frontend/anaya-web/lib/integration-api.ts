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
