// Server-only typed client for the POS till (service 5008), through the
// Gateway (port 5000). Every function returns a result object and NEVER
// throws on network failure. Pages render the DEMO figures with a badge
// whenever live=false.
//
// Response shapes are copied from the backend DTOs — see POS_EXIT_CHECK.md
// (day sessions, sales, lines, payments, complete, void) and
// PRICING_EXIT_CHECK.md (effective price). List endpoints return
// PagedResult<T> = { items, page, pageSize, total }. JSON is camelCase
// (ASP.NET Core default).
//
// Till identity: the till is "Till 1" at the Main Road store. Shops and
// tills have no master screen yet, so the store/till ids below are fixed
// placeholder Guids — the same till every time, which is also what the
// "one OPEN session per till" rule needs. Replace them with real master
// ids when the shops/tills screen lands.
import 'server-only';

import { gatewayFetch, gatewayJson, getAccessToken } from './gateway';
import {
  getPosDaySessions,
  getSkus,
  type ApiResult,
  type DaySession,
  type Paged,
  type Sale,
  type Sku,
} from './api';

/** The Main Road store (placeholder id — see the note above). */
export const MAIN_ROAD_STORE_ID = '10000000-0000-4000-8000-000000000001';
/** Till 1 (placeholder id — see the note above). */
export const TILL_1_ID = '20000000-0000-4000-8000-000000000001';
export const TILL_LABEL = 'Till 1';
export const STORE_LABEL = 'Main Road';

export type SaleLine = {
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

export type SalePayment = {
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

/** The price a till should charge right now (Pricing 5003). */
export type EffectivePrice = {
  skuId: string;
  priceListId: string | null;
  priceListCode: string | null;
  mrp: number | null;
  sellingPrice: number;
  discountAmount: number;
  finalPrice: number;
  appliedPromotionCode: string | null;
  asOf: string;
};

export type MutationResult<T> = {
  ok: boolean;
  status: number;
  data: T | null;
  /** Plain-language error for the till UI; absent when ok. */
  error?: string;
};

/** The till's working state for one sale, refreshed after every mutation. */
export type TillSaleState = {
  sale: Sale;
  lines: SaleLine[];
  payments: SalePayment[];
};

const GUID_RE =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function isGuid(value: string): boolean {
  return GUID_RE.test(value.trim());
}

/**
 * The void rule, as a pure check: the approver must be named and must
 * differ from the person who voided it. The API enforces the same rule
 * (400) — this only gives the till a friendly message first.
 */
export function validateVoidApproval(
  voidedBy: string,
  approvedBy: string,
): string | null {
  if (!approvedBy.trim()) return 'Name the person approving this void.';
  if (approvedBy.trim() === voidedBy.trim()) {
    return 'A person cannot approve their own void — ask someone else.';
  }
  return null;
}

/**
 * Invoice numbers are client-supplied and must be unique (a duplicate is
 * a 409). Timestamp + 3 random digits keeps collisions away in practice;
 * createSale retries once with a fresh number on a 409.
 */
export function newInvoiceNumber(
  now: Date = new Date(),
  randomDigits?: string,
): string {
  const pad = (n: number, len = 2) => String(n).padStart(len, '0');
  const stamp =
    `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}` +
    `-${pad(now.getHours())}${pad(now.getMinutes())}${pad(now.getSeconds())}`;
  const suffix =
    randomDigits ?? String(Math.floor(Math.random() * 900) + 100);
  return `INV-${stamp}-${suffix}`;
}

/**
 * The current user's id, read from the platform JWT's `sub` claim. The
 * token is never logged or rendered — only the id is used, as the audit
 * ids the POS API requires (openedBy, voidedBy). The gateway and the
 * services already validated the token; this only reads its subject.
 */
export async function getCurrentUserId(): Promise<string | null> {
  const token = await getAccessToken();
  if (!token) return null;
  const parts = token.split('.');
  if (parts.length !== 3) return null;
  try {
    const payload = JSON.parse(
      Buffer.from(
        parts[1].replace(/-/g, '+').replace(/_/g, '/'),
        'base64',
      ).toString('utf8'),
    ) as { sub?: unknown };
    return typeof payload.sub === 'string' ? payload.sub : null;
  } catch {
    return null;
  }
}

/** Plain-language error for a failed mutation, from the HTTP status. */
function mutationError(status: number, detail?: string): string {
  if (status === 0) return 'Could not reach the Anaya services.';
  if (detail) return detail;
  switch (status) {
    case 400:
      return 'The till refused this step — check the figures and try again.';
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
 * POST/PUT/DELETE through the gateway with a ProblemDetails-aware result.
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

/** The OPEN day session for Till 1, if one exists. */
export async function getOpenSession(): Promise<{
  live: boolean;
  session: DaySession | null;
}> {
  const result = await getPosDaySessions(1, 20);
  if (!result.live) return { live: false, session: null };
  const session =
    (result.data?.items ?? []).find(
      (s) => s.status === 'OPEN' && s.tillId === TILL_1_ID,
    ) ?? null;
  return { live: true, session };
}

/**
 * POST /pos/api/day-sessions — open the day. One OPEN session per till;
 * a second open on the same till is a 400.
 */
export async function openDaySession(
  openingCash: number,
  openedBy: string,
): Promise<MutationResult<DaySession>> {
  return mutate<DaySession>('/pos/api/day-sessions', {
    method: 'POST',
    body: JSON.stringify({
      storeId: MAIN_ROAD_STORE_ID,
      tillId: TILL_1_ID,
      openedBy,
      openingCash,
    }),
  });
}

/**
 * POST /pos/api/sales — start a DRAFT sale for the open session.
 * Retries once with a fresh invoice number on a 409.
 */
export async function createSale(
  session: DaySession,
): Promise<MutationResult<Sale>> {
  for (let attempt = 0; attempt < 2; attempt++) {
    const result = await mutate<Sale>('/pos/api/sales', {
      method: 'POST',
      body: JSON.stringify({
        invoiceNumber: newInvoiceNumber(),
        storeId: session.storeId,
        tillId: session.tillId,
        daySessionId: session.id,
        customerId: null,
        offlineCreated: false,
        idempotencyKey: crypto.randomUUID(),
      }),
    });
    if (result.ok || result.status !== 409) return result;
  }
  return {
    ok: false,
    status: 409,
    data: null,
    error: mutationError(409),
  };
}

/** GET /pos/api/sales/{id} — one sale. */
export function getSale(saleId: string): Promise<ApiResult<Sale>> {
  return gatewayJson<Sale>(`/pos/api/sales/${saleId}`).then((r) => ({
    live: r.ok && r.data !== null,
    data: r.data,
  }));
}

/** GET /pos/api/sales/{id}/lines — the sale's lines (page 1, 100). */
export function getSaleLines(
  saleId: string,
): Promise<ApiResult<Paged<SaleLine>>> {
  return gatewayJson<Paged<SaleLine>>(
    `/pos/api/sales/${saleId}/lines?page=1&pageSize=100`,
  ).then((r) => ({ live: r.ok && r.data !== null, data: r.data }));
}

/** GET /pos/api/sales/{id}/payments — the sale's payments. */
export function getSalePayments(
  saleId: string,
): Promise<ApiResult<Paged<SalePayment>>> {
  return gatewayJson<Paged<SalePayment>>(
    `/pos/api/sales/${saleId}/payments?page=1&pageSize=100`,
  ).then((r) => ({ live: r.ok && r.data !== null, data: r.data }));
}

/** Re-read a sale with its lines and payments — one refresh after a mutation. */
export async function refreshSaleState(saleId: string): Promise<{
  ok: boolean;
  error?: string;
  state?: TillSaleState;
}> {
  const [sale, lines, payments] = await Promise.all([
    getSale(saleId),
    getSaleLines(saleId),
    getSalePayments(saleId),
  ]);
  if (!sale.live || !sale.data || !lines.live || !payments.live) {
    return { ok: false, error: mutationError(0) };
  }
  return {
    ok: true,
    state: {
      sale: sale.data,
      lines: lines.data?.items ?? [],
      payments: payments.data?.items ?? [],
    },
  };
}

/**
 * POST /pos/api/sales/{id}/lines — add one line. The price is already the
 * charged price (from Pricing at sale time); the API derives the totals.
 * Discount must not exceed the line value; taxRate is 0 in v1 (no rate
 * lookup in scope — GST wiring is a later step).
 */
export async function addSaleLine(
  saleId: string,
  input: {
    skuId: string;
    qty: number;
    unitPrice: number;
    discount: number;
    taxRate: number;
  },
): Promise<MutationResult<SaleLine>> {
  return mutate<SaleLine>(`/pos/api/sales/${saleId}/lines`, {
    method: 'POST',
    body: JSON.stringify({
      skuId: input.skuId,
      qty: input.qty,
      unitPrice: input.unitPrice,
      discount: input.discount,
      taxRate: input.taxRate,
      batchId: null,
    }),
  });
}

/** DELETE /pos/api/sales/{id}/lines/{lineId} — lines are removed, never edited. */
export async function removeSaleLine(
  saleId: string,
  lineId: string,
): Promise<MutationResult<null>> {
  return mutate<null>(`/pos/api/sales/${saleId}/lines/${lineId}`, {
    method: 'DELETE',
  });
}

/**
 * POST /pos/api/sales/{id}/payments — take a payment. Methods CASH / UPI /
 * CARD. A new payment starts AUTHORISED; capturing it is a back-office
 * step, not part of selling.
 */
export async function addSalePayment(
  saleId: string,
  input: { method: string; amount: number },
): Promise<MutationResult<SalePayment>> {
  return mutate<SalePayment>(`/pos/api/sales/${saleId}/payments`, {
    method: 'POST',
    body: JSON.stringify({
      method: input.method,
      amount: input.amount,
      reference: null,
      status: null,
    }),
  });
}

/**
 * POST /pos/api/sales/{id}/complete — complete the sale. Requires ≥1 line
 * and AUTHORISED/CAPTURED payments covering the grand total; overpayment
 * is allowed (the excess is change).
 */
export async function completeSale(
  saleId: string,
): Promise<MutationResult<Sale>> {
  return mutate<Sale>(`/pos/api/sales/${saleId}/complete`, { method: 'POST' });
}

/**
 * POST /pos/api/sales/{id}/void — void a COMPLETED sale. The approver must
 * differ from the voider (the API returns 400 on a self-approved void).
 */
export async function voidSale(
  saleId: string,
  input: { reasonCode: string; voidedBy: string; approvedBy: string },
): Promise<MutationResult<unknown>> {
  return mutate<unknown>(`/pos/api/sales/${saleId}/void`, {
    method: 'POST',
    body: JSON.stringify({
      reasonCode: input.reasonCode,
      voidedBy: input.voidedBy,
      approvedBy: input.approvedBy,
    }),
  });
}

/**
 * GET /pricing/api/Prices/effective?skuId= — the price to charge right
 * now. Uses finalPrice (selling price less any promotion discount).
 * A 404 means no price is set for this product.
 */
export async function getEffectivePrice(
  skuId: string,
): Promise<ApiResult<EffectivePrice>> {
  const result = await gatewayJson<EffectivePrice>(
    `/pricing/api/Prices/effective?skuId=${encodeURIComponent(skuId)}`,
  );
  return { live: result.ok && result.data !== null, data: result.data };
}

/** GET /catalog/api/skus?search= — product search for the till. */
export function searchProducts(
  query: string,
): Promise<ApiResult<Paged<Sku>>> {
  return getSkus(query, 1, 20);
}
