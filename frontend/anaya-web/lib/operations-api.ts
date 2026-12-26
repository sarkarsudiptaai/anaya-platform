// Slice C operations gateway client (server-only). Paths come only from
// the allowlisted registry in operations-shared.ts — the browser sends
// area/section/action ids, never URLs. Token stays server-side.
import 'server-only';

import { gatewayFetch } from './gateway';

export type OpsResult = {
  ok: boolean; status: number; data: unknown; error?: string;
  kind: 'live' | 'forbidden' | 'not-found' | 'unreachable' | 'error';
};

export async function opsRequest(path: string, method: string,
  body?: Record<string, unknown>): Promise<OpsResult> {
  let res: Response;
  try {
    res = await gatewayFetch(path, {
      method,
      body: body && method !== 'GET' && method !== 'DELETE'
        ? JSON.stringify(body) : undefined,
    });
  } catch {
    return {
      ok: false, status: 0, data: null, kind: 'unreachable',
      error: 'Could not reach the Anaya services — nothing was changed.',
    };
  }
  let data: unknown = null;
  const text = await res.text().catch(() => '');
  if (text) {
    try { data = JSON.parse(text); } catch { data = text; }
  }
  if (!res.ok) {
    const detail = data && typeof data === 'object'
      ? (data as { detail?: unknown; title?: unknown }).detail
        ?? (data as { title?: unknown }).title : undefined;
    return {
      ok: false, status: res.status, data,
      kind: res.status === 403 ? 'forbidden'
        : res.status === 404 ? 'not-found' : 'error',
      error: typeof detail === 'string' ? detail
        : res.status === 403 ? 'You do not have permission for this step.'
          : res.status === 404 ? 'Not found.'
            : res.status === 409 ? 'Conflict — the record changed or already exists.'
              : res.status === 429 ? 'Too many requests — wait a moment and retry.'
                : `The services answered ${res.status}.`,
    };
  }
  return { ok: true, status: res.status, data, kind: 'live' };
}
