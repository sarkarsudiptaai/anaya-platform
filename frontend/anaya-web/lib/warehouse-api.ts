// Server-only typed client for Warehouse (5007) via Gateway /warehouse.
// Reads preserve status/kind (401/403/5xx honest, never demo); writes
// return plain-language errors. Shapes copied from backend DTOs.
import 'server-only';
import { gatewayFetch, gatewayJson } from './gateway';
import type { ApiResult, Paged } from './api';

export type Warehouse = {
  id: string; code: string; name: string; storeId: string | null;
  address: string | null; createdAt: string; updatedAt: string; version: number;
};
export type StorageLocation = {
  id: string; warehouseId: string; code: string; zone: string | null;
  capacity: number | null; createdAt: string; updatedAt: string; version: number;
};
export type StockTransfer = {
  id: string; transferNumber: string; fromStoreId: string; toStoreId: string;
  status: string; idempotencyKey: string | null;
  createdAt: string; updatedAt: string; version: number;
};
export type StockTransferLine = {
  id: string; transferId: string; skuId: string; qty: number; qtyReceived: number;
  createdAt: string; updatedAt: string; version: number;
};
export type Pick = {
  id: string; orderId: string; warehouseId: string; status: string;
  picker: string | null; createdAt: string; updatedAt: string; version: number;
};
export type WarehouseMutation<T> = { ok: boolean; status: number; data: T | null; error?: string };

async function get<T>(path: string): Promise<ApiResult<T>> {
  let result: Awaited<ReturnType<typeof gatewayJson<T>>>;
  try { result = await gatewayJson<T>(path); }
  catch { return { live: false, status: 0, kind: 'unreachable', data: null }; }
  if (!result.ok || result.data === null)
    return { live: false, status: result.status, kind: result.kind, data: null };
  return { live: true, status: result.status, kind: 'live', data: result.data };
}
async function list<T>(path: string): Promise<ApiResult<T[]>> {
  const r = await get<Paged<T>>(path);
  if (!r.live || r.data === null) return { live: false, status: r.status, kind: r.kind, data: null };
  return { live: true, status: r.status, kind: 'live', data: r.data.items };
}
async function mutate<T>(path: string, init: RequestInit): Promise<WarehouseMutation<T>> {
  let res: Response;
  try { res = await gatewayFetch(path, init); }
  catch { return { ok: false, status: 0, data: null, error: 'Could not reach the Anaya services.' }; }
  if (!res.ok) {
    let detail: string | undefined;
    try {
      const body = (await res.json()) as { detail?: unknown; title?: unknown };
      if (typeof body.detail === 'string') detail = body.detail;
      else if (typeof body.title === 'string') detail = body.title;
    } catch { /* fallback below */ }
    const fallback = res.status === 401 ? 'Your sign-in has expired — log in again.'
      : res.status === 403 ? 'You do not have permission for this step (warehouse.write).'
      : res.status === 404 ? 'Not found — it may have been changed elsewhere.'
      : res.status === 409 ? 'Already exists — try a different code/number.'
      : `The services answered ${res.status}.`;
    return { ok: false, status: res.status, data: null, error: detail ?? fallback };
  }
  if (res.status === 204) return { ok: true, status: 204, data: null };
  return { ok: true, status: res.status, data: (await res.json()) as T };
}

export const getWarehouses = () => list<Warehouse>('/warehouse/api/warehouses?page=1&pageSize=100');
export const getStorageLocations = () =>
  list<StorageLocation>('/warehouse/api/storage-locations?page=1&pageSize=100');
export const getStockTransfers = () =>
  list<StockTransfer>('/warehouse/api/stock-transfers?page=1&pageSize=50');
export const getPicks = () => list<Pick>('/warehouse/api/picks?page=1&pageSize=50');
export const getTransferLines = (id: string) =>
  list<StockTransferLine>(`/warehouse/api/stock-transfers/${id}/lines?page=1&pageSize=100`);

export function createWarehouse(input: {
  code: string; name: string; storeId: string | null; address: string | null;
}) {
  return mutate<Warehouse>('/warehouse/api/warehouses', {
    method: 'POST', body: JSON.stringify(input),
  });
}
export function createStorageLocation(input: {
  warehouseId: string; code: string; zone: string | null; capacity: number | null;
}) {
  return mutate<StorageLocation>('/warehouse/api/storage-locations', {
    method: 'POST', body: JSON.stringify(input),
  });
}
export function createStockTransfer(input: {
  transferNumber: string; fromStoreId: string; toStoreId: string; idempotencyKey: string;
}) {
  return mutate<StockTransfer>('/warehouse/api/stock-transfers', {
    method: 'POST', body: JSON.stringify(input),
  });
}
export function addStockTransferLine(id: string, input: { skuId: string; qty: number }) {
  return mutate<StockTransferLine>(`/warehouse/api/stock-transfers/${id}/lines`, {
    method: 'POST', body: JSON.stringify(input),
  });
}
export function dispatchStockTransfer(id: string) {
  return mutate<StockTransfer>(`/warehouse/api/stock-transfers/${id}/dispatch`, {
    method: 'POST', body: JSON.stringify({}),
  });
}
export function receiveStockTransfer(
  id: string, lines: { transferLineId: string; qtyReceived: number }[],
) {
  return mutate<StockTransfer>(`/warehouse/api/stock-transfers/${id}/receive`, {
    method: 'POST', body: JSON.stringify({ lines }),
  });
}
export function cancelStockTransfer(id: string) {
  return mutate<StockTransfer>(`/warehouse/api/stock-transfers/${id}/cancel`, { method: 'POST' });
}
