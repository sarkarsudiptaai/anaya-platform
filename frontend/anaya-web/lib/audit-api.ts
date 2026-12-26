// Slice B audit clients: Exceptions audit-events (exceptions.read),
// POS audit-log (pos.audit.read). Platform audit lives in platform-api.
// Replay exists only for integration webhook deliveries (integration-api
// replayDelivery) — audit rows themselves are append-only, never replayed.
import 'server-only';
import { gatewayJson } from './gateway';
import type { ApiResult, Paged } from './api';

export type AuditEvent = {
  id: string; actorId: string; action: string; entityType: string;
  entityId: string; beforePayload: string | null; afterPayload: string | null;
  createdAt: string;
};
export type PosAuditLog = {
  id: string; storeId: string | null; tillId: string | null; actorId: string;
  approverId: string | null; action: string; entityType: string; entityId: string;
  reason: string | null; details: string | null; createdAt: string;
};

async function get<T>(path: string): Promise<ApiResult<T>> {
  try {
    const r = await gatewayJson<T>(path);
    if (!r.ok || r.data === null) return { live: false, status: r.status, kind: r.kind, data: null };
    return { live: true, status: r.status, kind: 'live', data: r.data };
  } catch {
    return { live: false, status: 0, kind: 'unreachable', data: null };
  }
}

export function listAuditEvents(opts: {
  page?: number; pageSize?: number; action?: string; entityType?: string; entityId?: string; actorId?: string;
} = {}) {
  const q = new URLSearchParams({ page: String(opts.page ?? 1), pageSize: String(opts.pageSize ?? 20) });
  if (opts.action) q.set('action', opts.action);
  if (opts.entityType) q.set('entityType', opts.entityType);
  if (opts.entityId) q.set('entityId', opts.entityId);
  if (opts.actorId) q.set('actorId', opts.actorId);
  return get<Paged<AuditEvent>>(`/exceptions/api/audit-events?${q.toString()}`);
}

export function listPosAuditLog(opts: {
  page?: number; pageSize?: number; action?: string; storeId?: string; actorId?: string;
} = {}) {
  const q = new URLSearchParams({ page: String(opts.page ?? 1), pageSize: String(opts.pageSize ?? 20) });
  if (opts.action) q.set('action', opts.action);
  if (opts.storeId) q.set('storeId', opts.storeId);
  if (opts.actorId) q.set('actorId', opts.actorId);
  return get<Paged<PosAuditLog>>(`/pos/api/audit-log?${q.toString()}`);
}
