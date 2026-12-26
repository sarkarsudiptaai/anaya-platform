// Server-only typed client for Procurement (service 5004), through the
// Gateway (port 5000). Every read returns { live, data } and NEVER throws
// on network failure; every write returns a MutationResult with a
// plain-language error. Pages render the DEMO figures with a badge
// whenever live=false.
//
// Response shapes are copied from the backend DTOs — see
// PROCUREMENT_EXIT_CHECK.md (PO approve-then-submit, GRN create →
// submit-for-qc → QC per line → post; over-receipt is refused, 400, and
// nothing is saved). List responses pass EMPTY lines — GetById is needed
// for the line set. JSON is camelCase (ASP.NET Core default).
import 'server-only';

import { gatewayFetch, gatewayJson } from './gateway';
import {
  type ApiResult,
  type Paged,
  type Sku,
} from './api';

export type PurchaseOrderLine = {
  id: string;
  poId: string;
  skuId: string;
  uomId: string | null;
  qtyOrdered: number;
  qtyReceived: number;
  unitCost: number;
  lineTotal: number;
  createdAt: string;
};

export type PurchaseOrder = {
  id: string;
  poNumber: string;
  supplierId: string;
  storeId: string;
  status: string;
  orderDate: string;
  expectedDate: string | null;
  totalAmount: number;
  approvedBy: string | null;
  idempotencyKey: string | null;
  lines: PurchaseOrderLine[];
  createdAt: string;
  updatedAt: string;
  version: number;
};

export type Supplier = {
  id: string;
  code: string;
  name: string;
  gstin: string | null;
  contactJson: string | null;
  paymentTerms: string | null;
  status: string;
  createdAt: string;
  updatedAt: string;
  version: number;
};

export type GoodsReceiptLine = {
  id: string;
  grnId: string;
  poLineId: string;
  skuId: string;
  qtyReceived: number;
  qtyAccepted: number;
  qtyRejected: number;
  batchId: string | null;
  qcStatus: string;
  createdAt: string;
};

export type GoodsReceipt = {
  id: string;
  grnNumber: string;
  poId: string;
  storeId: string;
  receivedDate: string;
  status: string;
  idempotencyKey: string | null;
  lines: GoodsReceiptLine[];
  createdAt: string;
  updatedAt: string;
  version: number;
};

export type MutationResult<T> = {
  ok: boolean;
  status: number;
  data: T | null;
  /** Plain-language error for the UI; absent when ok. */
  error?: string;
};

export type CreateGrnLineInput = {
  poLineId: string;
  skuId: string;
  qtyReceived: number;
  qtyAccepted: number;
  batchId: string | null;
};

export type CreateGrnInput = {
  grnNumber: string;
  poId: string;
  storeId: string;
  receivedDate: string;
  idempotencyKey: string;
  lines: CreateGrnLineInput[];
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

function mutationError(status: number, detail?: string): string {
  if (status === 0) return 'Could not reach the Anaya services.';
  if (detail) return detail;
  switch (status) {
    case 400:
      return 'The service refused this step — check the figures and try again.';
    case 401:
      return 'Your sign-in has expired — log in again.';
    case 403:
      return 'You do not have permission for this step.';
    case 404:
      return 'Not found — it may have been changed elsewhere.';
    case 409:
      return 'Already exists — try again.';
    default:
      return `The services answered ${status}.`;
  }
}

/**
 * POST/PUT through the gateway with a ProblemDetails-aware result.
 * Reads the failure body for its `detail`/`title` when the API gives one.
 */
async function mutate<T>(
  path: string,
  init: RequestInit,
): Promise<MutationResult<T>> {
  let res: Response;
  try {
    res = await gatewayFetch(path, init);
  } catch {
    return { ok: false, status: 0, data: null, error: mutationError(0) };
  }
  if (!res.ok) {
    let detail: string | undefined;
    try {
      const body = (await res.json()) as {
        detail?: unknown;
        title?: unknown;
      };
      if (typeof body.detail === 'string') detail = body.detail;
      else if (typeof body.title === 'string') detail = body.title;
    } catch {
      // No JSON error body — fall back to the status message.
    }
    return {
      ok: false,
      status: res.status,
      data: null,
      error: mutationError(res.status, detail),
    };
  }
  if (res.status === 204) return { ok: true, status: 204, data: null };
  const data = (await res.json()) as T;
  return { ok: true, status: res.status, data };
}

/** Statuses that can still be received against (partial receipt stays open). */
export const RECEIVABLE_PO_STATUSES = ['SENT', 'PARTIALLY_RECEIVED'] as const;

async function listPurchaseOrdersByStatuses(
  statuses: readonly string[],
): Promise<ApiResult<PurchaseOrder[]>> {
  // Slice B: page through each status (100/page, up to 10 pages) so
  // lists are not silently capped at the first 20.
  const lists: ApiResult<Paged<PurchaseOrder>>[] = [];
  for (const status of statuses) {
    const items: PurchaseOrder[] = [];
    let total = 0; let failed: ApiResult<Paged<PurchaseOrder>> | null = null;
    for (let page = 1; page <= 10; page += 1) {
      const r = await get<Paged<PurchaseOrder>>(
        `/procurement/api/purchase-orders?status=${status}&page=${page}&pageSize=100`);
      if (!r.live || r.data === null) { failed = r; break; }
      total = r.data.total;
      items.push(...r.data.items);
      if (items.length >= total || r.data.items.length < 100) break;
    }
    lists.push(failed ?? { live: true, status: 200, kind: 'live',
      data: { items, total, page: 1, pageSize: items.length } });
  }
  const failed = lists.find((l) => !l.live || l.data === null);
  if (failed) return { live: false, status: failed.status, kind: failed.kind, data: null };
  const items = lists.flatMap((l) => l.data?.items ?? []);
  const detailed = await Promise.all(
    items.map(async (po) => {
      const detail = await getPurchaseOrder(po.id);
      return detail.live && detail.data !== null
        ? detail.data
        : { ...po, lines: [] };
    }),
  );
  return { live: true, status: 200, kind: 'live', data: detailed };
}

/**
 * Open orders = SENT + PARTIALLY_RECEIVED: a partly received order must
 * stay receivable for the balance. List responses carry no lines, so each
 * order is fetched by id (received progress). A detail fetch that fails
 * leaves that order's lines empty — progress unknown, not zero. Failure
 * kind/status of the first failed list is preserved (never masked as
 * unreachable).
 */
export function getOpenPurchaseOrders(): Promise<ApiResult<PurchaseOrder[]>> {
  return listPurchaseOrdersByStatuses(RECEIVABLE_PO_STATUSES);
}

/** RECEIVED orders — the only status the backend allows closing. */
export function getReceivedPurchaseOrders(): Promise<ApiResult<PurchaseOrder[]>> {
  return listPurchaseOrdersByStatuses(['RECEIVED']);
}

/** GET /procurement/api/purchase-orders/{id} — lines included. */
export function getPurchaseOrder(id: string): Promise<ApiResult<PurchaseOrder>> {
  return get<PurchaseOrder>(`/procurement/api/purchase-orders/${id}`);
}

/** GET /procurement/api/suppliers — one page, for id → name. */
export async function getSuppliers(): Promise<ApiResult<Supplier[]>> {
  const items: Supplier[] = [];
  for (let page = 1; page <= 10; page += 1) {
    const result = await get<Paged<Supplier>>(
      `/procurement/api/suppliers?page=${page}&pageSize=100`,
    );
    if (!result.live || result.data === null)
      return { live: false, status: result.status, kind: result.kind, data: null };
    items.push(...result.data.items);
    if (items.length >= result.data.total || result.data.items.length < 100) break;
  }
  return { live: true, status: 200, kind: 'live', data: items };
}

/** GET /catalog/api/skus/{id} — Catalog 5002, for the SKU name on a line. */
export function getSkuById(id: string): Promise<ApiResult<Sku>> {
  return get<Sku>(`/catalog/api/skus/${id}`);
}

/** POST /procurement/api/goods-receipts — creates a DRAFT GRN. */
export function createGoodsReceipt(
  input: CreateGrnInput,
): Promise<MutationResult<GoodsReceipt>> {
  return mutate<GoodsReceipt>('/procurement/api/goods-receipts', {
    method: 'POST',
    body: JSON.stringify(input),
  });
}

/** GET /procurement/api/goods-receipts/{id} — lines included. */
export function getGoodsReceipt(id: string): Promise<ApiResult<GoodsReceipt>> {
  return get<GoodsReceipt>(`/procurement/api/goods-receipts/${id}`);
}

export { isQcDecided, isQcPassed } from './qc-status';

/** GRNs waiting for QC/posting (DRAFT + QC_PENDING), lines included, so a refresh can resume. */
export async function getPendingGoodsReceipts(): Promise<ApiResult<GoodsReceipt[]>> {
  const lists = await Promise.all(['QC_PENDING','DRAFT'].map((status) =>
    get<Paged<GoodsReceipt>>(`/procurement/api/goods-receipts?status=${status}&page=1&pageSize=20`)));
  const failed = lists.find((l)=>!l.live || l.data===null); if (failed) return { live:false, status:failed.status, kind:failed.kind, data:null };
  const items = lists.flatMap((l)=>l.data?.items ?? []);
  const detailed = await Promise.all(items.map(async (g)=>{
    const d = await getGoodsReceipt(g.id);
    return d.live && d.data !== null ? d.data : g;
  }));
  return { live:true, status:200, kind:'live', data:detailed };
}

/** POST /procurement/api/goods-receipts/{id}/submit-for-qc — DRAFT → QC_PENDING. */
export function submitGoodsReceiptForQc(
  id: string,
): Promise<MutationResult<GoodsReceipt>> {
  return mutate<GoodsReceipt>(
    `/procurement/api/goods-receipts/${id}/submit-for-qc`,
    { method: 'POST' },
  );
}

/**
 * POST /procurement/api/goods-receipts/{id}/lines/{lineId}/qc —
 * {"passed": true/false}. A failed line has its accepted qty set to 0 and
 * everything received on it rejected — it goes back to the supplier, not
 * into stock.
 */
export function recordGoodsReceiptQc(
  id: string,
  lineId: string,
  passed: boolean,
): Promise<MutationResult<GoodsReceiptLine>> {
  return mutate<GoodsReceiptLine>(
    `/procurement/api/goods-receipts/${id}/lines/${lineId}/qc`,
    { method: 'POST', body: JSON.stringify({ passed }) },
  );
}

/**
 * POST /procurement/api/goods-receipts/{id}/post — QC_PENDING → POSTED.
 * Posting is what moves the stock: the ProcurementGoodsReceived event
 * carries the accepted lines and Inventory posts them into the ledger.
 */
export function postGoodsReceipt(
  id: string,
): Promise<MutationResult<GoodsReceipt>> {
  return mutate<GoodsReceipt>(`/procurement/api/goods-receipts/${id}/post`, {
    method: 'POST',
  });
}

export type CreateSupplierInput = {
  code: string;
  name: string;
  gstin: string | null;
  contactJson: string | null;
  paymentTerms: string | null;
};

export type CreatePurchaseOrderLineInput = {
  skuId: string;
  uomId: string | null;
  qtyOrdered: number;
  unitCost: number;
};

export type CreatePurchaseOrderInput = {
  poNumber: string;
  supplierId: string;
  storeId: string;
  orderDate: string;
  expectedDate: string | null;
  idempotencyKey: string;
  lines: CreatePurchaseOrderLineInput[];
};

/** POST /procurement/api/suppliers — procurement.write. */
export function createSupplier(
  input: CreateSupplierInput,
): Promise<MutationResult<Supplier>> {
  return mutate<Supplier>('/procurement/api/suppliers', {
    method: 'POST',
    body: JSON.stringify(input),
  });
}

/** GET /procurement/api/purchase-orders?status=DRAFT — orders not yet sent. */
export function getDraftPurchaseOrders(): Promise<ApiResult<PurchaseOrder[]>> {
  return listPurchaseOrdersByStatuses(['DRAFT']);
}

/** POST /procurement/api/purchase-orders — creates a DRAFT PO. */
export function createPurchaseOrder(
  input: CreatePurchaseOrderInput,
): Promise<MutationResult<PurchaseOrder>> {
  return mutate<PurchaseOrder>('/procurement/api/purchase-orders', {
    method: 'POST',
    body: JSON.stringify(input),
  });
}

/** POST /procurement/api/purchase-orders/{id}/approve — records approval (stays DRAFT). */
export function approvePurchaseOrder(
  id: string,
): Promise<MutationResult<PurchaseOrder>> {
  return mutate<PurchaseOrder>(
    `/procurement/api/purchase-orders/${id}/approve`,
    { method: 'POST' },
  );
}

/** POST /procurement/api/purchase-orders/{id}/submit — DRAFT (approved) → SENT. */
export function submitPurchaseOrder(
  id: string,
): Promise<MutationResult<PurchaseOrder>> {
  return mutate<PurchaseOrder>(
    `/procurement/api/purchase-orders/${id}/submit`,
    { method: 'POST' },
  );
}

/** POST /procurement/api/purchase-orders/{id}/cancel — DRAFT/SENT → CANCELLED (backend-guarded; posted receipts move PO out of SENT). */
export function cancelPurchaseOrder(id: string): Promise<MutationResult<PurchaseOrder>> {
  return mutate<PurchaseOrder>(`/procurement/api/purchase-orders/${id}/cancel`, { method: 'POST' });
}

/** PUT /procurement/api/suppliers/{id} — edit name/GSTIN/contact/terms. */
export function updateSupplier(
  id: string,
  input: { name: string; gstin: string | null; contactJson: string | null; paymentTerms: string | null },
): Promise<MutationResult<Supplier>> {
  return mutate<Supplier>(`/procurement/api/suppliers/${id}`, {
    method: 'PUT', body: JSON.stringify(input),
  });
}

/** POST /procurement/api/suppliers/{id}/deactivate — ACTIVE → INACTIVE. */
export function deactivateSupplier(id: string): Promise<MutationResult<Supplier>> {
  return mutate<Supplier>(`/procurement/api/suppliers/${id}/deactivate`, { method: 'POST' });
}

/** POST /procurement/api/goods-receipts/{id}/reject — DRAFT/QC_PENDING → REJECTED. */
export function rejectGoodsReceipt(id: string): Promise<MutationResult<GoodsReceipt>> {
  return mutate<GoodsReceipt>(`/procurement/api/goods-receipts/${id}/reject`, { method: 'POST' });
}

/** POST /procurement/api/purchase-orders/{id}/close — RECEIVED → CLOSED only. */
export function closePurchaseOrder(id: string): Promise<MutationResult<PurchaseOrder>> {
  return mutate<PurchaseOrder>(`/procurement/api/purchase-orders/${id}/close`, { method: 'POST' });
}
