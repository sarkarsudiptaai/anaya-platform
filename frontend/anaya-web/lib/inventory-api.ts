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

import { gatewayJson } from './gateway';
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
      return { live: false, status: 0, kind: 'unreachable', data: null };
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
