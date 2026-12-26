// Server-only typed client for Inventory reads (service 5006), through
// the Gateway (port 5000). Every function returns { live, data } and NEVER
// throws on network failure. Pages render the DEMO figures with a badge
// whenever live=false.
//
// Response shapes are copied from the backend DTOs — see
// INVENTORY_EXIT_CHECK.md (ATP = Physical − Reserved − Allocated −
// Quarantined; in-transit never promised; ledger append-only,
// quantities-only; a balance with no stock answers ATP 0, not 404).
// Stock balances themselves come from lib/api.ts (getStockBalances) —
// not duplicated here. JSON is camelCase (ASP.NET Core default).
import 'server-only';

import { gatewayFetch, gatewayJson } from './gateway';
import {
  getStockBalances,
  type ApiResult,
  type Paged,
  type StockBalance,
} from './api';

/** GET /inventory/api/stock-balances/atp — the ATP breakdown for one SKU. */
export type AvailableToPromise = {
  skuId: string;
  storeId: string;
  physicalQty: number;
  reservedQty: number;
  allocatedQty: number;
  quarantinedQty: number;
  availableQty: number;
};

export type LedgerEntry = {
  id: string;
  skuId: string;
  storeId: string;
  documentType: string;
  documentId: string;
  documentNumber: string | null;
  movementType: string;
  qty: number;
  uomId: string | null;
  batchId: string | null;
  idempotencyKey: string | null;
  createdAt: string;
};

export type Batch = {
  id: string;
  skuId: string;
  batchCode: string;
  manufacturingDate: string | null;
  expiryDate: string | null;
  status: string;
  createdAt: string;
  updatedAt: string;
  version: number;
};

async function get<T>(path: string): Promise<ApiResult<T>> {
  let result: Awaited<ReturnType<typeof gatewayJson<T>>>;
  try {
    result = await gatewayJson<T>(path);
  } catch {
    return { live: false, status: 0, kind: 'unreachable', data: null };
  }
  if (!result.ok || result.data === null) return { live: false, status: result.status, kind: result.kind, data: null };
  return { live: true, status: result.status, kind: 'live', data: result.data };
}

/** GET /inventory/api/stock-balances/atp?skuId&storeId — Inventory 5006. */
export function getAtp(
  skuId: string,
  storeId: string,
): Promise<ApiResult<AvailableToPromise>> {
  return get<AvailableToPromise>(
    `/inventory/api/stock-balances/atp?skuId=${encodeURIComponent(skuId)}&storeId=${encodeURIComponent(storeId)}`,
  );
}

/**
 * All stock balances for one store (pageSize 100, at most 10 pages).
 * A store with no stock at all answers an empty list, not an error.
 */
export async function getAllStockBalances(
  storeId: string,
): Promise<ApiResult<StockBalance[]>> {
  const all: StockBalance[] = [];
  for (let page = 1; page <= 10; page++) {
    const result = await getStockBalances(storeId, undefined, page, 100);
    if (!result.live || result.data === null) {
      // Preserve kind/status: 401/403/5xx must not masquerade as unreachable.
      return { live: false, status: result.status, kind: result.kind, data: null };
    }
    all.push(...result.data.items);
    if (result.data.items.length < 100) break;
  }
  return { live: true, status: 200, kind: 'live', data: all };
}

/** GET /inventory/api/ledger?skuId&storeId — most recent first. */
export function getLedger(
  skuId: string,
  storeId: string,
  page = 1,
  pageSize = 20,
): Promise<ApiResult<Paged<LedgerEntry>>> {
  const query = new URLSearchParams({
    skuId,
    storeId,
    page: String(page),
    pageSize: String(pageSize),
  });
  return get<Paged<LedgerEntry>>(`/inventory/api/ledger?${query.toString()}`);
}

/** GET /inventory/api/batches?skuId&status=ACTIVE — for the GRN batch picker. */
export async function getBatches(skuId: string): Promise<ApiResult<Batch[]>> {
  const result = await get<Paged<Batch>>(
    `/inventory/api/batches?skuId=${encodeURIComponent(skuId)}&status=ACTIVE&page=1&pageSize=100`,
  );
  if (!result.live || result.data === null) return { live: false, status: result.status, kind: result.kind, data: null };
  return { live: true, status: result.status, kind: 'live', data: result.data.items };
}

// ---- Slice 8 inventory depth (S-E8.2/S-E8.3/S-E8.13) ----
export type BatchBalance = {
  id: string; skuId: string; storeId: string; batchId: string;
  batchCode: string | null; expiryDate: string | null; batchStatus: string | null;
  qty: number; quarantinedQty: number; availableQty: number;
};
export type InTransit = {
  skuId: string; storeId: string; inTransitQty: number;
  physicalQty: number; availableQty: number;
};
export type ValuationSnapshot = {
  asOf: string; skuStoreCount: number; totalQty: number; totalValue: number;
  lines: Array<{ id: string; skuId: string; storeId: string; qtyOnHand: number;
    weightedAverageCost: number; totalValue: number; updatedAt: string }>;
};
export function getBatchBalances(storeId?: string): Promise<ApiResult<BatchBalance[]>> {
  const q = storeId ? `?storeId=${encodeURIComponent(storeId)}` : '';
  return get<BatchBalance[]>(`/inventory/api/stock-depth/batch-balances${q}`);
}
export function getInTransit(storeId?: string): Promise<ApiResult<InTransit[]>> {
  const q = storeId ? `?storeId=${encodeURIComponent(storeId)}` : '';
  return get<InTransit[]>(`/inventory/api/stock-depth/in-transit${q}`);
}
export function getValuation(storeId?: string): Promise<ApiResult<ValuationSnapshot>> {
  const q = storeId ? `?storeId=${encodeURIComponent(storeId)}` : '';
  return get<ValuationSnapshot>(`/inventory/api/stock-depth/valuation${q}`);
}

// ---- Inventory ops: adjustments + quarantine release ----
export type StockAdjustment = {
  id: string; skuId: string; storeId: string; qtyDelta: number;
  reasonCode: string; status: string; approvedBy: string | null; createdAt: string;
};
export type InventoryMutation<T> = { ok: boolean; status: number; data: T | null; error?: string };

async function mutate<T>(path: string, init: RequestInit): Promise<InventoryMutation<T>> {
  let res: Response;
  try { res = await gatewayFetch(path, init); }
  catch { return { ok: false, status: 0, data: null, error: 'Could not reach the Anaya services.' }; }
  if (!res.ok) {
    let detail: string | undefined;
    try {
      const body = (await res.json()) as { detail?: unknown; title?: unknown };
      if (typeof body.detail === 'string') detail = body.detail;
      else if (typeof body.title === 'string') detail = body.title;
    } catch { /* status message below */ }
    const fallback = res.status === 401 ? 'Your sign-in has expired — log in again.'
      : res.status === 403 ? 'You do not have permission for this step.'
      : res.status === 404 ? 'Not found — it may have been changed elsewhere.'
      : `The services answered ${res.status}.`;
    return { ok: false, status: res.status, data: null, error: detail ?? fallback };
  }
  if (res.status === 204) return { ok: true, status: 204, data: null };
  return { ok: true, status: res.status, data: (await res.json()) as T };
}

/** GET /inventory/api/adjustments — inventory.read. */
export async function getAdjustments(storeId?: string): Promise<ApiResult<StockAdjustment[]>> {
  const q = storeId ? `&storeId=${encodeURIComponent(storeId)}` : '';
  const result = await get<Paged<StockAdjustment>>(`/inventory/api/adjustments?page=1&pageSize=50${q}`);
  if (!result.live || result.data === null) return { live: false, status: result.status, kind: result.kind, data: null };
  return { live: true, status: result.status, kind: 'live', data: result.data.items };
}

/** POST /inventory/api/adjustments — DRAFT; reasonCode must exist (ADJUSTMENT). */
export function createAdjustment(input: {
  skuId: string; storeId: string; qtyDelta: number; reasonCode: string;
}): Promise<InventoryMutation<StockAdjustment>> {
  return mutate('/inventory/api/adjustments', { method: 'POST', body: JSON.stringify(input) });
}
export function submitAdjustment(id: string) {
  return mutate<StockAdjustment>(`/inventory/api/adjustments/${id}/submit-for-approval`, { method: 'POST' });
}
export function approveAdjustment(id: string) {
  return mutate<StockAdjustment>(`/inventory/api/adjustments/${id}/approve`, { method: 'POST' });
}
export function rejectAdjustment(id: string) {
  return mutate<StockAdjustment>(`/inventory/api/adjustments/${id}/reject`, { method: 'POST' });
}
export function postAdjustment(id: string) {
  return mutate<StockAdjustment>(`/inventory/api/adjustments/${id}/post`, { method: 'POST' });
}
/** POST /inventory/api/stock/release-quarantine — inventory.write. */
export function releaseQuarantine(input: { skuId: string; storeId: string; qty: number }) {
  return mutate<StockBalance>('/inventory/api/stock/release-quarantine', {
    method: 'POST', body: JSON.stringify(input),
  });
}
export type ReasonCode = { id: string; code: string; category: string; description: string | null };
export async function getAdjustmentReasonCodes(): Promise<ApiResult<ReasonCode[]>> {
  const r = await get<Paged<ReasonCode>>('/inventory/api/reason-codes?category=ADJUSTMENT&page=1&pageSize=100');
  if (!r.live || r.data === null) return { live: false, status: r.status, kind: r.kind, data: null };
  return { live: true, status: r.status, kind: 'live', data: r.data.items };
}
export function createReasonCode(input: { code: string; category: string; description: string | null }) {
  return mutate<ReasonCode>('/inventory/api/reason-codes', { method: 'POST', body: JSON.stringify(input) });
}
