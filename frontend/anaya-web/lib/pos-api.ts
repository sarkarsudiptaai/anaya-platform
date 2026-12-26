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
// Till identity: store and till come from the store directory
// (lib/store-directory.ts) — config-backed, swappable when the shops/tills
// master service lands. Nothing in this file hardcodes a store or till id.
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
  // Slice 6 money-authority snapshot.
  hsnCode?: string | null;
  taxableValue?: number;
  cgstAmount?: number;
  sgstAmount?: number;
  igstAmount?: number;
  cessAmount?: number;
  taxInclusive?: boolean;
  priceSource?: string;
  promotionCode?: string | null;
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

/** One inventory batch (Inventory 5006, BatchResponse). */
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

/** Available-to-promise for one SKU at one store (Inventory 5006). */
export type AvailableToPromise = {
  skuId: string;
  storeId: string;
  physicalQty: number;
  reservedQty: number;
  allocatedQty: number;
  quarantinedQty: number;
  /** Physical − Reserved − Allocated − Quarantined; in-transit never promised. */
  availableQty: number;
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

export type AtpShortfall = {
  skuId: string;
  name: string;
  needed: number;
  available: number;
};

/**
 * Pure ATP gate: given the sale's lines and the available qty per SKU,
 * return the first shortfall, or null when every line is covered.
 * Quantities are summed per SKU first — two lines of the same product
 * count together. Negative stock is disallowed (Gate G1), so a shortfall
 * blocks the sale.
 */
export function findAtpShortfall(
  lines: { skuId: string; qty: number }[],
  availableBySku: Record<string, number>,
  namesBySku: Record<string, string>,
): AtpShortfall | null {
  const neededBySku = new Map<string, number>();
  for (const line of lines) {
    neededBySku.set(line.skuId, (neededBySku.get(line.skuId) ?? 0) + line.qty);
  }
  for (const [skuId, needed] of neededBySku) {
    const available = availableBySku[skuId] ?? 0;
    if (needed > available) {
      return {
        skuId,
        name: namesBySku[skuId] ?? skuId,
        needed,
        available,
      };
    }
  }
  return null;
}

/** Plain-language block message for an ATP shortfall, naming the Gate G1 reason. */
export function atpShortfallMessage(shortfall: AtpShortfall): string {
  return (
    `Only ${shortfall.available} ${shortfall.name} available — this sale ` +
    `needs ${shortfall.needed}. Negative stock is not allowed, so reduce ` +
    `the quantity before completing the sale.`
  );
}

import { newInvoiceNumber } from './invoice';

export { newInvoiceNumber };

/**
 * The current user's id, read from the platform JWT's `sub` claim. The
 * token is never logged or rendered — only the id is used, as the audit
 * display/audit. Actor ids are no longer sent to the API (Slice 3). The gateway and the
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

/** The OPEN day session for one of the given tills, if one exists. */
export async function getOpenSession(tillIds?: string[]): Promise<{
  live: boolean;
  status: number;
  kind: import('./session').GatewayKind;
  session: DaySession | null;
}> {
  const result = await getPosDaySessions(1, 20);
  if (!result.live) {
    return { live: false, status: result.status, kind: result.kind, session: null };
  }
  const session =
    (result.data?.items ?? []).find(
      (s) =>
        s.status === 'OPEN' &&
        (tillIds === undefined || tillIds.includes(s.tillId)),
    ) ?? null;
  return { live: true, status: result.status, kind: 'live', session };
}

/**
 * POST /pos/api/day-sessions — open the day. One OPEN session per till;
 * a second open on the same till is a 400. Store and till come from the
 * store directory (lib/store-directory.ts), never from constants here.
 */
export async function openDaySession(
  openingCash: number,
  storeId: string,
  tillId: string,
): Promise<MutationResult<DaySession>> {
  // OpenedBy is the JWT actor server-side (Slice 3) — not sent.
  return mutate<DaySession>('/pos/api/day-sessions', {
    method: 'POST',
    body: JSON.stringify({ storeId, tillId, openingCash }),
  });
}

/**
 * POST /pos/api/sales — start a DRAFT sale for the open session. The
 * session is the minimal identity the API needs (id, store, till) — the
 * live till passes the open session, the offline replay passes the
 * draft's stored ids. Without explicit options it mints a fresh invoice
 * number + idempotency key and retries once with a fresh number on a 409.
 * With explicit options (the offline replay) it tries exactly once and
 * returns the result as-is: a 200 is the idempotent replay of the
 * original sale, a 409 means another sale already holds that invoice
 * number.
 */
export async function createSale(
  session: { id: string; storeId: string; tillId: string },
  options?: {
    offlineCreated?: boolean;
    invoiceNumber?: string;
    idempotencyKey?: string;
  },
): Promise<MutationResult<Sale>> {
  const explicit = options?.invoiceNumber !== undefined;
  const attempts = explicit ? 1 : 2;
  for (let attempt = 0; attempt < attempts; attempt++) {
    const result = await mutate<Sale>('/pos/api/sales', {
      method: 'POST',
      body: JSON.stringify({
        // Slice 6: server allocates the invoice serial at completion.
        invoiceNumber: options?.invoiceNumber ?? 'AUTO',
        storeId: session.storeId,
        tillId: session.tillId,
        daySessionId: session.id,
        customerId: null,
        offlineCreated: options?.offlineCreated ?? false,
        idempotencyKey: options?.idempotencyKey ?? crypto.randomUUID(),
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
    status: r.status,
    kind: r.kind,
    data: r.data,
  }));
}

/** GET /pos/api/sales/{id}/lines — the sale's lines (page 1, 100). */
export function getSaleLines(
  saleId: string,
): Promise<ApiResult<Paged<SaleLine>>> {
  return gatewayJson<Paged<SaleLine>>(
    `/pos/api/sales/${saleId}/lines?page=1&pageSize=100`,
  ).then((r) => ({ live: r.ok && r.data !== null, status: r.status, kind: r.kind, data: r.data }));
}

/** GET /pos/api/sales/{id}/payments — the sale's payments. */
export function getSalePayments(
  saleId: string,
): Promise<ApiResult<Paged<SalePayment>>> {
  return gatewayJson<Paged<SalePayment>>(
    `/pos/api/sales/${saleId}/payments?page=1&pageSize=100`,
  ).then((r) => ({ live: r.ok && r.data !== null, status: r.status, kind: r.kind, data: r.data }));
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
 * POST /pos/api/sales/{id}/lines — add one line. Slice 6: unitPrice and
 * taxRate are client claims only; the server resolves price from the
 * store price list and GST from the HSN master (fail-closed).
 */
export async function addSaleLine(
  saleId: string,
  input: {
    skuId: string;
    qty: number;
    unitPrice: number;
    discount: number;
    taxRate: number;
    batchId?: string | null;
    discountReasonCode?: string | null;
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
      batchId: input.batchId ?? null,
      discountReasonCode:
        input.discount > 0 ? (input.discountReasonCode ?? 'TILL_DISCOUNT') : null,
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
 * CARD / VOUCHER / CREDIT / POINTS / COUPON. A new payment starts AUTHORISED.
 * `reference` carries the voucher/coupon code, the PTS claim (POINTS) or
 * the customer id (CREDIT — free-text credit reference retired);
 * it is null for the other methods.
 */
export async function addSalePayment(
  saleId: string,
  input: { method: string; amount: number; reference?: string | null;
    dueDate?: string | null },
): Promise<MutationResult<SalePayment>> {
  return mutate<SalePayment>(`/pos/api/sales/${saleId}/payments`, {
    method: 'POST',
    body: JSON.stringify({
      method: input.method,
      amount: input.amount,
      reference: input.reference ?? null,
      status: null,
      dueDate: input.dueDate ?? null,
    }),
  });
}

/** Attach/change/clear the sale customer (Slice 10 Part B). Null = walk-in.
 * After completion only a walk-in sale may gain a customer, via the
 * permission-gated attach-after endpoint (pos.customer.attach). */
export async function attachSaleCustomer(
  saleId: string,
  input: { customerId: string | null; customerPhone?: string | null },
  afterCompletion = false,
): Promise<MutationResult<Sale>> {
  return mutate<Sale>(
    afterCompletion
      ? `/pos/api/sales/${saleId}/customer/attach-after`
      : `/pos/api/sales/${saleId}/customer`,
    {
      method: afterCompletion ? 'POST' : 'PUT',
      body: JSON.stringify({
        customerId: input.customerId,
        customerPhone: input.customerPhone ?? null,
      }),
    },
  );
}

/**
 * PUT /pos/api/sale-payments/{id}/status — capture an AUTHORISED payment.
 * Capturing a second time is a 400 (AUTHORISED → CAPTURED only). The
 * caller confirms the gateway first for UPI/Card (see lib/payment-gateway);
 * Cash needs no gateway confirmation.
 */
export async function capturePayment(
  paymentId: string,
): Promise<MutationResult<SalePayment>> {
  return mutate<SalePayment>(`/pos/api/sale-payments/${paymentId}/status`, {
    method: 'PUT',
    body: JSON.stringify({ status: 'CAPTURED' }),
  });
}

/** PUT /pos/api/sale-payments/{id}/status FAILED — AUTHORISED tender that
 * did not go through (terminal declined etc.); terminal, never counts. */
export function failPayment(paymentId: string): Promise<MutationResult<SalePayment>> {
  return mutate<SalePayment>(`/pos/api/sale-payments/${paymentId}/status`, {
    method: 'PUT', body: JSON.stringify({ status: 'FAILED' }),
  });
}

/** DELETE /pos/api/sales/{id}/payments/{paymentId} — remove a tender
 * entered in error from a DRAFT sale (backend-guarded). */
export function removeSalePayment(
  saleId: string, paymentId: string,
): Promise<MutationResult<null>> {
  return mutate<null>(`/pos/api/sales/${saleId}/payments/${paymentId}`, { method: 'DELETE' });
}

/** DRAFT sales for one day session, so a refresh can resume them. */
export async function getDraftSalesForSession(
  daySessionId: string,
): Promise<ApiResult<Sale[]>> {
  const r = await gatewayJson<Paged<Sale>>(
    `/pos/api/sales?daySessionId=${encodeURIComponent(daySessionId)}&status=DRAFT&page=1&pageSize=50`);
  if (!r.ok || r.data === null) return { live: false, status: r.status, kind: r.kind, data: null };
  return { live: true, status: r.status, kind: 'live', data: r.data.items };
}

/** One offline-sync queue entry (POS_EXIT_CHECK.md §5). */
export type OfflineSyncEntry = {
  id: string;
  documentType: string;
  documentId: string;
  status: string;
};

/**
 * POST /pos/api/offline-sync — record a document in the POS offline-sync
 * queue. A second QUEUED entry for the same document is a 409.
 */
export async function enqueueOfflineSync(
  documentType: string,
  documentId: string,
  payload: string,
): Promise<MutationResult<OfflineSyncEntry>> {
  return mutate<OfflineSyncEntry>('/pos/api/offline-sync', {
    method: 'POST',
    body: JSON.stringify({ documentType, documentId, payload }),
  });
}

/**
 * POST /pos/api/offline-sync/{id}/mark-synced — the queue entry is done.
 * Only a QUEUED entry can be marked synced; retry first if it failed.
 */
export async function markOfflineSyncSynced(
  entryId: string,
): Promise<MutationResult<OfflineSyncEntry>> {
  return mutate<OfflineSyncEntry>(
    `/pos/api/offline-sync/${entryId}/mark-synced`,
    { method: 'POST' },
  );
}

/**
 * POST /pos/api/offline-sync/{id}/retry — re-queue a FAILED or CONFLICT
 * entry (a QUEUED entry cannot retry — that is a 400).
 */
export async function retryOfflineSync(
  entryId: string,
): Promise<MutationResult<OfflineSyncEntry>> {
  return mutate<OfflineSyncEntry>(`/pos/api/offline-sync/${entryId}/retry`, {
    method: 'POST',
  });
}

/**
 * A sync conflict opened on the server. The shape beyond id/status is
 * read defensively — the exit check proves only that the list returns
 * OPEN rows; the panel shows whatever document detail the API returns.
 */
export type SyncConflict = {
  id: string;
  status: string;
  documentType?: string | null;
  documentId?: string | null;
  localPayload?: string | null;
  serverPayload?: string | null;
  createdAt?: string | null;
  conflictType?: string | null;
  deviceId?: string | null;
  detail?: string | null;
  executedAction?: string | null;
  executedAt?: string | null;
};

/** GET /pos/api/sync-conflicts — the server's OPEN conflicts. */
export async function listSyncConflicts(): Promise<
  ApiResult<Paged<SyncConflict>>
> {
  const result = await gatewayJson<Paged<SyncConflict>>(
    '/pos/api/sync-conflicts?page=1&pageSize=100',
  );
  return { live: result.ok && result.data !== null, status: result.status, kind: result.kind, data: result.data };
}

/**
 * POST /pos/api/sync-conflicts/{id}/resolve — a person resolves the
 * conflict. Server wins for masters; the charged price on a bill never
 * changes (POS_EXIT_CHECK.md §5).
 */
export async function resolveSyncConflict(
  conflictId: string,
  resolution: string,
  action?: string,
  targetDaySessionId?: string | null,
  approverToken?: string,
): Promise<MutationResult<SyncConflict>> {
  // ResolvedBy is the JWT actor server-side (Slice 3) — not sent.
  // Slice 5: resolution EXECUTES an action (accept charged price /
  // accept as late / repost to session / reverse sale with approver).
  return mutate<SyncConflict>(
    `/pos/api/sync-conflicts/${conflictId}/resolve`,
    {
      method: 'POST',
      headers: approverToken
        ? { 'X-Approver-Authorization': `Bearer ${approverToken}` }
        : undefined,
      body: JSON.stringify({
        resolution,
        action: action ?? null,
        targetDaySessionId: targetDaySessionId ?? null,
      }),
    },
  );
}

/** GET /catalog/api/skus/{id} — one SKU, with barcode and hsnCode. */
export async function getSku(skuId: string): Promise<ApiResult<Sku>> {
  const result = await gatewayJson<Sku>(`/catalog/api/skus/${skuId}`);
  return { live: result.ok && result.data !== null, status: result.status, kind: result.kind, data: result.data };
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
  input: { reasonCode: string; approverToken: string },
): Promise<MutationResult<unknown>> {
  // Approver authenticates with their own token (manager step-up, Slice 3);
  // no approver GUID is accepted in the body.
  return mutate<unknown>(`/pos/api/sales/${saleId}/void`, {
    method: 'POST',
    headers: { 'X-Approver-Authorization': `Bearer ${input.approverToken}` },
    body: JSON.stringify({ reasonCode: input.reasonCode }),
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
  return { live: result.ok && result.data !== null, status: result.status, kind: result.kind, data: result.data };
}

/** GET /catalog/api/skus?search= — product search for the till. */
export function searchProducts(
  query: string,
): Promise<ApiResult<Paged<Sku>>> {
  return getSkus(query, 1, 20);
}

/**
 * GET /inventory/api/batches?skuId=&status=ACTIVE — the SKU's live
 * batches, for the batch picker on a sale line. Batches are per SKU
 * (tenant-wide), not per store. An empty list means the product has no
 * batches and the line keeps batchId null.
 */
export async function listBatches(
  skuId: string,
): Promise<ApiResult<Paged<Batch>>> {
  const result = await gatewayJson<Paged<Batch>>(
    `/inventory/api/batches?skuId=${encodeURIComponent(skuId)}&status=ACTIVE&page=1&pageSize=100`,
  );
  return { live: result.ok && result.data !== null, status: result.status, kind: result.kind, data: result.data };
}

/**
 * GET /inventory/api/stock-balances/atp?skuId=&storeId= — ATP for one SKU
 * at one store (Inventory 5006). ATP = Physical − Reserved − Allocated −
 * Quarantined; a SKU with no stock at all answers ATP 0, not 404.
 */
export async function getAtpForSku(
  skuId: string,
  storeId: string,
): Promise<ApiResult<AvailableToPromise>> {
  const result = await gatewayJson<AvailableToPromise>(
    `/inventory/api/stock-balances/atp?skuId=${encodeURIComponent(skuId)}&storeId=${encodeURIComponent(storeId)}`,
  );
  return { live: result.ok && result.data !== null, status: result.status, kind: result.kind, data: result.data };
}
