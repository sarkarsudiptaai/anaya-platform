// Server-only typed client for Returns (5010) + the POS sale lookup it
// needs, through the Gateway (port 5000). Response shapes are copied from
// the backend DTOs — see RETURNS_EXIT_CHECK.md and POS_EXIT_CHECK.md.
// JSON is camelCase (ASP.NET Core default).
//
// Every function returns { live, status, data } and NEVER throws on
// network failure: live=true only on a 2xx answer; status is the HTTP
// status (0 = gateway unreachable); data is the parsed body on 2xx,
// else null. A 404 on a lookup is live=false with status 404 — the
// caller decides whether that is "not found" or an error.
import 'server-only';

import { gatewayJson, getAccessToken } from './gateway';
import { todayPeriod } from './api';
import type { Paged, Sale } from './api';

export type ReturnApiResult<T> = {
  /** True only when the gateway answered 2xx with data. */
  live: boolean;
  /** HTTP status; 0 when the gateway could not be reached at all. */
  status: number;
  data: T | null;
};

/** Return, exactly as Returns returns it (ReturnResponse). */
export type ReturnItem = {
  id: string;
  returnNumber: string;
  sourceType: string;
  sourceId: string;
  storeId: string | null;
  customerId: string | null;
  status: string;
  reasonCode: string;
  returnDate: string;
  idempotencyKey: string;
  createdAt: string;
  updatedAt: string;
  version: number;
};

/** Return line, exactly as Returns returns it (ReturnLineResponse). */
export type ReturnLineItem = {
  id: string;
  returnId: string;
  skuId: string;
  qtyReturned: number;
  qtyRestocked: number;
  qtyDisposed: number;
  condition: string;
  createdAt: string;
  updatedAt: string;
  version: number;
};

/** Inspection, exactly as Returns returns it (InspectionResponse). */
export type InspectionItem = {
  id: string;
  returnId: string;
  inspector: string;
  result: string;
  remarks: string | null;
  createdAt: string;
  updatedAt: string;
  version: number;
};

/** Refund, exactly as Returns returns it (RefundResponse). */
export type RefundItem = {
  id: string;
  returnId: string;
  amount: number;
  method: string;
  status: string;
  processedAt: string | null;
  createdAt: string;
  updatedAt: string;
  version: number;
};

/** Exchange, exactly as Returns returns it (ExchangeResponse). */
export type ExchangeItem = {
  id: string;
  returnId: string;
  newSkuId: string;
  qty: number;
  priceDifference: number;
  createdAt: string;
  updatedAt: string;
  version: number;
};

/** A return with everything the screen needs, in one document. */
export type ReturnDoc = {
  return: ReturnItem;
  lines: ReturnLineItem[];
  inspections: InspectionItem[];
  refunds: RefundItem[];
  exchanges: ExchangeItem[];
};

/** POS sale line, exactly as POS returns it (SaleLineResponse). */
export type SaleLineItem = {
  id: string;
  saleId: string;
  skuId: string;
  qty: number;
  unitPrice: number;
  discount: number;
  taxRate: number;
  taxAmount: number;
  lineTotal: number;
  batchId: string | null;
  createdAt: string;
  updatedAt: string;
  version: number;
};

/** POS sale payment, exactly as POS returns it (SalePaymentResponse). */
export type SalePaymentItem = {
  id: string;
  saleId: string;
  method: string;
  amount: number;
  reference: string | null;
  status: string;
  createdAt: string;
  updatedAt: string;
  version: number;
};

/** A sale with its lines, payments and SKU names for display. */
export type SaleWithLines = {
  sale: Sale;
  lines: SaleLineItem[];
  payments: SalePaymentItem[];
  /** skuId → display name; falls back to a short id when unresolvable. */
  skuNames: Record<string, string>;
};

async function request<T>(
  path: string,
  init?: RequestInit,
): Promise<ReturnApiResult<T>> {
  let result: Awaited<ReturnType<typeof gatewayJson<T>>>;
  try {
    result = await gatewayJson<T>(path, init);
  } catch {
    return { live: false, status: 0, data: null };
  }
  return { live: result.ok, status: result.status, data: result.data };
}

function get<T>(path: string): Promise<ReturnApiResult<T>> {
  return request<T>(path);
}

function post<T>(path: string, body: unknown): Promise<ReturnApiResult<T>> {
  return request<T>(path, { method: 'POST', body: JSON.stringify(body) });
}

function postEmpty<T>(path: string): Promise<ReturnApiResult<T>> {
  return request<T>(path, { method: 'POST' });
}

function put<T>(path: string, body: unknown): Promise<ReturnApiResult<T>> {
  return request<T>(path, { method: 'PUT', body: JSON.stringify(body) });
}

function del<T>(path: string): Promise<ReturnApiResult<T>> {
  return request<T>(path, { method: 'DELETE' });
}

/** Cheap liveness probe for the Returns service: any HTTP answer counts. */
export async function probeReturnsBackend(): Promise<boolean> {
  const result = await get<unknown>('/returns/api/returns?page=1&pageSize=1');
  return result.status !== 0;
}

/** The signed-in user's id, read from the platform JWT's `sub` claim. */
export async function currentUserId(): Promise<string | null> {
  const token = await getAccessToken();
  if (!token) return null;
  const parts = token.split('.');
  if (parts.length !== 3) return null;
  try {
    const payload = JSON.parse(
      Buffer.from(
        parts[1].replace(/-/g, '+').replace(/_/g, '/'),
        'base64',
      ).toString('utf-8'),
    ) as { sub?: unknown };
    return typeof payload.sub === 'string' && payload.sub.length > 0
      ? payload.sub
      : null;
  } catch {
    return null;
  }
}

/** GET /pos/api/sales/{id} — POS 5008. */
export function getSaleById(saleId: string): Promise<ReturnApiResult<Sale>> {
  return get<Sale>(`/pos/api/sales/${encodeURIComponent(saleId)}`);
}

/** GET /pos/api/sales/{id}/lines — POS 5008. */
export function getSaleLines(
  saleId: string,
): Promise<ReturnApiResult<Paged<SaleLineItem>>> {
  return get<Paged<SaleLineItem>>(
    `/pos/api/sales/${encodeURIComponent(saleId)}/lines?page=1&pageSize=100`,
  );
}

/** GET /pos/api/sales/{id}/payments — POS 5008. */
export function getSalePayments(
  saleId: string,
): Promise<ReturnApiResult<Paged<SalePaymentItem>>> {
  return get<Paged<SalePaymentItem>>(
    `/pos/api/sales/${encodeURIComponent(saleId)}/payments?page=1&pageSize=100`,
  );
}

/** GET /catalog/api/skus/{id} — Catalog 5002, name only. */
async function getSkuName(skuId: string): Promise<string> {
  const result = await get<{ name: string }>(
    `/catalog/api/skus/${encodeURIComponent(skuId)}`,
  );
  if (!result.live || !result.data) return `SKU ${skuId.slice(0, 8)}`;
  return result.data.name;
}

async function getSkuNames(skuIds: string[]): Promise<Record<string, string>> {
  const unique = [...new Set(skuIds)];
  const entries = await Promise.all(
    unique.map(async (id) => [id, await getSkuName(id)] as const),
  );
  return Object.fromEntries(entries);
}

/**
 * Find a sale by invoice number. POS has no invoice search, so this pages
 * the sales list (most recent first, 100/page, at most 10 pages) and
 * matches server-side. data null + live true = no such bill; live false
 * = the gateway could not be reached (status 0) or answered non-2xx.
 */
export async function findSaleByInvoice(
  invoiceNumber: string,
): Promise<ReturnApiResult<SaleWithLines>> {
  const wanted = invoiceNumber.trim().toUpperCase();
  for (let page = 1; page <= 10; page++) {
    const list = await get<Paged<Sale>>(
      `/pos/api/sales?page=${page}&pageSize=100`,
    );
    if (!list.live || list.data === null) {
      return { live: false, status: list.status, data: null };
    }
    const sale = list.data.items.find(
      (s) => s.invoiceNumber.toUpperCase() === wanted,
    );
    if (sale) {
      const [lines, payments] = await Promise.all([
        getSaleLines(sale.id),
        getSalePayments(sale.id),
      ]);
      if (!lines.live || lines.data === null) {
        return { live: false, status: lines.status, data: null };
      }
      if (!payments.live || payments.data === null) {
        return { live: false, status: payments.status, data: null };
      }
      const skuNames = await getSkuNames(
        lines.data.items.map((l) => l.skuId),
      );
      return {
        live: true,
        status: 200,
        data: {
          sale,
          lines: lines.data.items,
          payments: payments.data.items,
          skuNames,
        },
      };
    }
    if (list.data.items.length < 100) break;
  }
  return { live: true, status: 200, data: null };
}

export type CreateReturnInput = {
  returnNumber: string;
  sourceId: string;
  storeId: string | null;
  customerId: string | null;
  customerPhone?: string | null;
  reasonCode: string;
  /** YYYY-MM-DD — the store day in Asia/Kolkata. */
  returnDate: string;
  idempotencyKey: string;
  lines: { skuId: string; qtyReturned: number; condition: string }[];
};

/** POST /returns/api/returns — create with lines in one call. */
export function createReturn(
  input: CreateReturnInput,
): Promise<ReturnApiResult<ReturnItem>> {
  return post<ReturnItem>('/returns/api/returns', {
    returnNumber: input.returnNumber,
    sourceType: 'POS_SALE',
    sourceId: input.sourceId,
    storeId: input.storeId,
    customerId: input.customerId,
    customerPhone: input.customerPhone ?? null,
    reasonCode: input.reasonCode,
    returnDate: input.returnDate,
    idempotencyKey: input.idempotencyKey,
    lines: input.lines,
  });
}

/** GET /returns/api/returns/{id} — Returns 5010. */
export function getReturn(
  returnId: string,
): Promise<ReturnApiResult<ReturnItem>> {
  return get<ReturnItem>(`/returns/api/returns/${encodeURIComponent(returnId)}`);
}

/** GET /returns/api/returns/{id}/lines — Returns 5010. */
export function getReturnLines(
  returnId: string,
): Promise<ReturnApiResult<Paged<ReturnLineItem>>> {
  return get<Paged<ReturnLineItem>>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/lines?page=1&pageSize=100`,
  );
}

/** GET /returns/api/returns/{id}/inspections — Returns 5010. */
export function getInspections(
  returnId: string,
): Promise<ReturnApiResult<Paged<InspectionItem>>> {
  return get<Paged<InspectionItem>>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/inspections?page=1&pageSize=100`,
  );
}

/** GET /returns/api/returns/{id}/refunds — Returns 5010. */
export function getRefunds(
  returnId: string,
): Promise<ReturnApiResult<Paged<RefundItem>>> {
  return get<Paged<RefundItem>>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/refunds?page=1&pageSize=100`,
  );
}

/** GET /returns/api/returns/{id}/exchanges — Returns 5010. */
export function getExchanges(
  returnId: string,
): Promise<ReturnApiResult<Paged<ExchangeItem>>> {
  return get<Paged<ExchangeItem>>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/exchanges?page=1&pageSize=100`,
  );
}

/** The whole return document, refreshed from the service. Null when any part fails. */
export async function fetchReturnDoc(
  returnId: string,
): Promise<ReturnDoc | null> {
  const [ret, lines, inspections, refunds, exchanges] = await Promise.all([
    getReturn(returnId),
    getReturnLines(returnId),
    getInspections(returnId),
    getRefunds(returnId),
    getExchanges(returnId),
  ]);
  if (
    !ret.live ||
    ret.data === null ||
    !lines.live ||
    lines.data === null ||
    !inspections.live ||
    inspections.data === null ||
    !refunds.live ||
    refunds.data === null ||
    !exchanges.live ||
    exchanges.data === null
  ) {
    return null;
  }
  return {
    return: ret.data,
    lines: lines.data.items,
    inspections: inspections.data.items,
    refunds: refunds.data.items,
    exchanges: exchanges.data.items,
  };
}

/** POST /returns/api/returns/{id}/lines — add a line (RECEIVED only). */
export function addReturnLine(
  returnId: string,
  line: { skuId: string; qtyReturned: number; condition: string },
): Promise<ReturnApiResult<ReturnLineItem>> {
  return post<ReturnLineItem>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/lines`,
    line,
  );
}

/** DELETE /returns/api/returns/{id}/lines/{lineId} — remove a line (RECEIVED only). */
export function removeReturnLine(
  returnId: string,
  lineId: string,
): Promise<ReturnApiResult<unknown>> {
  return del<unknown>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/lines/${encodeURIComponent(lineId)}`,
  );
}

/** PUT /returns/api/returns/{id}/lines/{lineId} — account a line (UNDER_INSPECTION only). */
export function updateReturnLine(
  returnId: string,
  lineId: string,
  input: { condition: string; qtyRestocked: number; qtyDisposed: number },
): Promise<ReturnApiResult<ReturnLineItem>> {
  return put<ReturnLineItem>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/lines/${encodeURIComponent(lineId)}`,
    input,
  );
}

/** POST /returns/api/returns/{id}/start-inspection. */
export function startInspection(
  returnId: string,
): Promise<ReturnApiResult<ReturnItem>> {
  return postEmpty<ReturnItem>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/start-inspection`,
  );
}

/** POST /returns/api/returns/{id}/inspections — record the inspection decision. */
export function recordInspection(
  returnId: string,
  input: { inspector: string; result: string; remarks: string | null },
): Promise<ReturnApiResult<InspectionItem>> {
  return post<InspectionItem>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/inspections`,
    input,
  );
}

/** POST /returns/api/returns/{id}/mark-restocked. */
export function markRestocked(
  returnId: string,
): Promise<ReturnApiResult<ReturnItem>> {
  return postEmpty<ReturnItem>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/mark-restocked`,
  );
}

/** POST /returns/api/returns/{id}/mark-disposed. */
export function markDisposed(
  returnId: string,
): Promise<ReturnApiResult<ReturnItem>> {
  return postEmpty<ReturnItem>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/mark-disposed`,
  );
}

/** POST /returns/api/returns/{id}/close. */
export function closeReturn(
  returnId: string,
): Promise<ReturnApiResult<ReturnItem>> {
  return postEmpty<ReturnItem>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/close`,
  );
}

/** POST /returns/api/returns/{id}/refunds — create a PENDING refund. */
export function createRefund(
  returnId: string,
  input: { amount: number; method: string; returnedValue: number },
): Promise<ReturnApiResult<RefundItem>> {
  return post<RefundItem>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/refunds`,
    input,
  );
}

/** POST /returns/api/returns/{id}/refunds/{refundId}/approve. */
export function approveRefund(
  returnId: string,
  refundId: string,
): Promise<ReturnApiResult<RefundItem>> {
  return postEmpty<RefundItem>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/refunds/${encodeURIComponent(refundId)}/approve`,
  );
}

/** POST /returns/api/returns/{id}/refunds/{refundId}/process. */
export function processRefund(
  returnId: string,
  refundId: string,
): Promise<ReturnApiResult<RefundItem>> {
  return postEmpty<RefundItem>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/refunds/${encodeURIComponent(refundId)}/process`,
  );
}

/** POST /returns/api/returns/{id}/refunds/{refundId}/fail. */
export function failRefund(
  returnId: string,
  refundId: string,
): Promise<ReturnApiResult<RefundItem>> {
  return postEmpty<RefundItem>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/refunds/${encodeURIComponent(refundId)}/fail`,
  );
}

/** POST /returns/api/returns/{id}/exchanges — record the replacement. */
export function createExchange(
  returnId: string,
  input: { newSkuId: string; qty: number; priceDifference: number },
): Promise<ReturnApiResult<ExchangeItem>> {
  return post<ExchangeItem>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/exchanges`,
    input,
  );
}

/** Today's date in Asia/Kolkata, YYYY-MM-DD — the returnDate for a new return. */
export function todayDate(): string {
  return todayPeriod();
}

export type OpenReturn = { doc: ReturnDoc; sale: SaleWithLines };

/** Resumable returns incl. outcome statuses, so Close stays reachable
 * after a refresh (RESTOCKED/EXCHANGED/REFUNDED/DISPOSED → close). */
export const RESUMABLE_RETURN_STATUSES = [
  'RECEIVED', 'UNDER_INSPECTION', 'RESTOCKED', 'EXCHANGED', 'REFUNDED', 'DISPOSED',
] as const;
export async function getOpenReturns(): Promise<OpenReturn[]> {
  const lists = await Promise.all([...RESUMABLE_RETURN_STATUSES].map((status) =>
    get<Paged<ReturnItem>>(`/returns/api/returns?status=${status}&page=1&pageSize=20`)));
  if (lists.some((l) => !l.live || l.data === null)) return [];
  const items = lists.flatMap((l) => l.data?.items ?? []);
  const out: OpenReturn[] = [];
  for (const item of items) {
    const doc = await fetchReturnDoc(item.id);
    if (doc === null) continue;
    const [sale, lines, payments] = await Promise.all([
      getSaleById(item.sourceId), getSaleLines(item.sourceId), getSalePayments(item.sourceId)]);
    if (!sale.live || sale.data === null || !lines.live || lines.data === null || !payments.live || payments.data === null) continue;
    const skuNames = await getSkuNames(lines.data.items.map((l) => l.skuId));
    out.push({ doc, sale: { sale: sale.data, lines: lines.data.items, payments: payments.data.items, skuNames } });
  }
  return out;
}

/** Recent returns history (all statuses, most recent page) for the list. */
export async function getReturnsHistory(): Promise<ReturnItem[]> {
  const r = await get<Paged<ReturnItem>>('/returns/api/returns?page=1&pageSize=20');
  return r.live && r.data !== null ? r.data.items : [];
}

/** Slice B: POST /returns/api/returns/{id}/cancel (Slice A endpoint).
 * Backend refuses once outcome/refund has moved — error surfaces honestly. */
export function cancelReturn(
  returnId: string,
): Promise<ReturnApiResult<ReturnItem>> {
  return postEmpty<ReturnItem>(
    `/returns/api/returns/${encodeURIComponent(returnId)}/cancel`,
  );
}
