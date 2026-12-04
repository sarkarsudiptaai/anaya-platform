// Server Actions for the till. The token never reaches the browser —
// every mutation runs here, through the gateway client, and returns plain
// data to the client component.
//
// `mode` comes from the page (live when the gateway answered at render,
// demo when it did not). Live failures surface as honest errors; they
// never silently fall back to demo figures.
'use server';

import { revalidatePath } from 'next/cache';

import {
  addSaleLine,
  addSalePayment,
  atpShortfallMessage,
  capturePayment,
  completeSale,
  createSale,
  enqueueOfflineSync,
  findAtpShortfall,
  getAtpForSku,
  getCurrentUserId,
  getEffectivePrice,
  getSku,
  isGuid,
  listBatches,
  listSyncConflicts,
  markOfflineSyncSynced,
  openDaySession,
  refreshSaleState,
  removeSaleLine,
  resolveSyncConflict,
  searchProducts as searchProductsLive,
  validateVoidApproval,
  voidSale,
  type Batch,
  type SaleLine,
  type TillSaleState,
} from '@/lib/pos-api';
import { getTaxRateSource } from '@/lib/tax-rates';
import { getPaymentGateway } from '@/lib/payment-gateway';
import { DEMO } from '@/lib/demo-data';
import type { OfflineSaleDraft } from '@/lib/offline-queue';
import {
  getAllTodaySales,
  getSkus,
  todayPeriod,
  type DaySession,
  type Sale,
} from '@/lib/api';
import { clampDiscount } from './totals';
import {
  DEMO_CASHIER,
  DEMO_PRODUCTS,
  addDemoLine,
  addDemoPayment,
  captureDemoPayment,
  completeDemoSale,
  createDemoSale,
  getDemoSaleState,
  getDemoTodaySales,
  openDemoSession,
  removeDemoLine,
  voidDemoSale,
} from './demo-store';

export type TillMode = 'live' | 'demo';

/**
 * Demo ATP by demo SKU id — the established figures: Colgate 18 (DEMO
 * ATP worked example 28 − 5 − 3 − 2) and the low-stock figures Toor Dal 6,
 * Amul Milk 41 (DEMO.lowStock). Nothing here is invented.
 */
const DEMO_ATP: Record<string, number> = {
  'demo-colgate': DEMO.atpColgate.available,
  'demo-toor-dal': 6,
  'demo-amul-milk': 41,
};

export type TillActionResult = {
  ok: boolean;
  error?: string;
  state?: TillSaleState;
  todaySales?: Sale[];
};

export type ProductHit = {
  skuId: string;
  skuCode: string;
  name: string;
  /** HSN code, when the SKU carries one — the tax rate comes from it. */
  hsnCode: string | null;
  /** Barcode, when the SKU carries one — the scan resolves against it. */
  barcode: string | null;
  /** Charged price — known only in demo mode; live prices come from Pricing at add time. */
  price?: number;
  /** Last-known tax rate — set only for cached offline hits. */
  taxRate?: number;
};

function dayOf(iso: string): string {
  return new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Asia/Kolkata',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).format(new Date(iso));
}

async function todaysSales(mode: TillMode): Promise<Sale[]> {
  if (mode === 'demo') return getDemoTodaySales();
  const result = await getAllTodaySales();
  if (!result.live || !result.data) return [];
  const today = todayPeriod();
  return result.data.filter(
    (s) =>
      (s.status === 'COMPLETED' || s.status === 'VOIDED') &&
      dayOf(s.createdAt) === today,
  );
}

/** Open the day at the chosen store + till. Shown inline when no session is open. */
export async function openDay(
  mode: TillMode,
  openingCash: number,
  storeId: string,
  tillId: string,
): Promise<{ ok: boolean; error?: string }> {
  if (!Number.isFinite(openingCash) || openingCash < 0) {
    return { ok: false, error: 'Opening cash must be zero or more.' };
  }
  if (!storeId.trim() || !tillId.trim()) {
    return { ok: false, error: 'Pick the till to open.' };
  }
  if (mode === 'demo') {
    openDemoSession(openingCash);
    revalidatePath('/app/pos/sell');
    return { ok: true };
  }
  const userId = await getCurrentUserId();
  if (!userId) {
    return { ok: false, error: 'Your sign-in has expired — log in again.' };
  }
  const result = await openDaySession(openingCash, userId, storeId, tillId);
  if (!result.ok) return { ok: false, error: result.error };
  revalidatePath('/app/pos/sell');
  return { ok: true };
}

/** Product search for the till. Live prices are looked up at add time. */
export async function searchProductsAction(
  mode: TillMode,
  query: string,
): Promise<{ ok: boolean; error?: string; items: ProductHit[] }> {
  const q = query.trim();
  if (!q) return { ok: true, items: [] };
  if (mode === 'demo') {
    const lower = q.toLowerCase();
    return {
      ok: true,
      items: DEMO_PRODUCTS.filter(
        (p) =>
          p.name.toLowerCase().includes(lower) ||
          p.barcode.toLowerCase() === lower,
      ).map((p) => ({
        skuId: p.skuId,
        skuCode: p.skuId,
        name: p.name,
        hsnCode: null,
        barcode: p.barcode,
        price: p.price,
      })),
    };
  }
  const result = await searchProductsLive(q);
  if (!result.live) {
    return { ok: false, error: 'Could not reach the Anaya services.', items: [] };
  }
  return {
    ok: true,
    items: (result.data?.items ?? []).map((s) => ({
      skuId: s.id,
      skuCode: s.skuCode,
      name: s.name,
      hsnCode: s.hsnCode,
      barcode: s.barcode,
    })),
  };
}

/**
 * Resolve a scanned code to one product. Order: SKU barcode first, then
 * SKU code, then name. The Catalog search endpoint matches only sku_code
 * and name — never barcode — so the barcode step lists the SKUs (first
 * 100) and matches client-side on the response's `barcode` field. A
 * catalogue larger than 100 SKUs can miss a barcode this way; a barcode
 * lookup on the Catalog API is the follow-up.
 */
export async function resolveBarcodeAction(
  mode: TillMode,
  code: string,
): Promise<{ ok: boolean; error?: string; hit: ProductHit | null }> {
  const scanned = code.trim();
  if (!scanned) return { ok: true, hit: null };
  if (mode === 'demo') {
    const lower = scanned.toLowerCase();
    const product = DEMO_PRODUCTS.find(
      (p) => p.barcode.toLowerCase() === lower,
    );
    if (product) {
      return {
        ok: true,
        hit: {
          skuId: product.skuId,
          skuCode: product.skuId,
          name: product.name,
          hsnCode: null,
          barcode: product.barcode,
          price: product.price,
        },
      };
    }
    const byName = await searchProductsAction('demo', scanned);
    return { ok: true, hit: byName.items[0] ?? null };
  }
  const lower = scanned.toLowerCase();
  const list = await getSkus('', 1, 100);
  if (list.live && list.data) {
    const byBarcode = (list.data.items ?? []).find(
      (s) => s.barcode !== null && s.barcode.trim().toLowerCase() === lower,
    );
    if (byBarcode) {
      return {
        ok: true,
        hit: {
          skuId: byBarcode.id,
          skuCode: byBarcode.skuCode,
          name: byBarcode.name,
          hsnCode: byBarcode.hsnCode,
          barcode: byBarcode.barcode,
        },
      };
    }
  }
  const searched = await searchProductsAction('live', scanned);
  if (!searched.ok) return { ok: false, error: searched.error, hit: null };
  return { ok: true, hit: searched.items[0] ?? null };
}

/** Start a new DRAFT sale for the open session. */
export async function startSale(
  mode: TillMode,
  session: DaySession,
): Promise<TillActionResult> {
  if (mode === 'demo') {
    const state = createDemoSale(session);
    return { ok: true, state };
  }
  const created = await createSale(session);
  if (!created.ok || !created.data) {
    return { ok: false, error: created.error ?? 'Could not start the sale.' };
  }
  const refreshed = await refreshSaleState(created.data.id);
  if (!refreshed.ok || !refreshed.state) {
    return { ok: false, error: refreshed.error ?? 'Could not read the sale.' };
  }
  return { ok: true, state: refreshed.state };
}

/** Add one line — price from Pricing at sale time (live) or demo prices. The tax rate comes from the SKU's HSN master (lib/tax-rates); no HSN or no rate means 0, never an invented rate. `batchId` is the picked batch, or null when the product has no batches. */
export async function addLine(
  mode: TillMode,
  saleId: string,
  input: { skuId: string; qty: number; discount: number; hsnCode?: string | null; batchId?: string | null },
): Promise<TillActionResult> {
  if (!Number.isFinite(input.qty) || input.qty <= 0) {
    return { ok: false, error: 'Quantity must be at least 1.' };
  }
  if (mode === 'demo') {
    const product = DEMO_PRODUCTS.find((p) => p.skuId === input.skuId);
    if (!product) return { ok: false, error: 'Unknown product.' };
    const discount = clampDiscount(input.qty, product.price, input.discount);
    const state = addDemoLine(saleId, {
      skuId: product.skuId,
      name: product.name,
      qty: input.qty,
      unitPrice: product.price,
      discount,
    });
    if (!state) return { ok: false, error: 'The sale is no longer open.' };
    return { ok: true, state };
  }
  const price = await getEffectivePrice(input.skuId);
  if (!price.live || !price.data) {
    return {
      ok: false,
      error: 'No price set for this product — ask the manager.',
    };
  }
  const unitPrice = price.data.finalPrice;
  const discount = clampDiscount(input.qty, unitPrice, input.discount);
  const taxRate = await getTaxRateSource().getTaxRate({
    id: input.skuId,
    hsnCode: input.hsnCode ?? null,
  });
  const added = await addSaleLine(saleId, {
    skuId: input.skuId,
    qty: input.qty,
    unitPrice,
    discount,
    taxRate,
    batchId: input.batchId ?? null,
  });
  if (!added.ok) {
    return { ok: false, error: added.error ?? 'Could not add the line.' };
  }
  const refreshed = await refreshSaleState(saleId);
  if (!refreshed.ok || !refreshed.state) {
    return { ok: false, error: refreshed.error ?? 'Could not read the sale.' };
  }
  return { ok: true, state: refreshed.state };
}

/**
 * The live batches for one SKU, for the batch picker on a sale line.
 * Demo mode has no batches — none are invented, so the list is empty and
 * the picker never appears.
 */
export async function listBatchesAction(
  mode: TillMode,
  skuId: string,
): Promise<{ ok: boolean; error?: string; items: Batch[] }> {
  if (mode === 'demo') return { ok: true, items: [] };
  const result = await listBatches(skuId);
  if (!result.live) {
    return { ok: false, error: 'Could not reach the Anaya services.', items: [] };
  }
  return { ok: true, items: result.data?.items ?? [] };
}

/**
 * Change a line's quantity, discount or batch. Lines are never edited —
 * the old line is removed and re-added with the same charged price (the
 * charged price stands even if master prices changed). A batchId the
 * caller does not name keeps the line's current batch.
 */
export async function replaceLine(
  mode: TillMode,
  saleId: string,
  line: SaleLine,
  input: { qty: number; discount: number; batchId?: string | null },
): Promise<TillActionResult> {
  if (!Number.isFinite(input.qty) || input.qty <= 0) {
    return { ok: false, error: 'Quantity must be at least 1.' };
  }
  const discount = clampDiscount(input.qty, line.unitPrice, input.discount);
  if (mode === 'demo') {
    const removed = removeDemoLine(saleId, line.id);
    if (!removed) return { ok: false, error: 'The sale is no longer open.' };
    const product = DEMO_PRODUCTS.find((p) => p.skuId === line.skuId);
    const state = addDemoLine(saleId, {
      skuId: line.skuId,
      name: product?.name ?? line.skuId,
      qty: input.qty,
      unitPrice: line.unitPrice,
      discount,
    });
    if (!state) return { ok: false, error: 'The sale is no longer open.' };
    return { ok: true, state };
  }
  const removed = await removeSaleLine(saleId, line.id);
  if (!removed.ok) {
    return { ok: false, error: removed.error ?? 'Could not change the line.' };
  }
  const added = await addSaleLine(saleId, {
    skuId: line.skuId,
    qty: input.qty,
    unitPrice: line.unitPrice,
    discount,
    taxRate: line.taxRate,
    batchId: input.batchId ?? line.batchId,
  });
  if (!added.ok) {
    return { ok: false, error: added.error ?? 'Could not change the line.' };
  }
  const refreshed = await refreshSaleState(saleId);
  if (!refreshed.ok || !refreshed.state) {
    return { ok: false, error: refreshed.error ?? 'Could not read the sale.' };
  }
  return { ok: true, state: refreshed.state };
}

/** Remove a line from the DRAFT sale. */
export async function removeLine(
  mode: TillMode,
  saleId: string,
  lineId: string,
): Promise<TillActionResult> {
  if (mode === 'demo') {
    const state = removeDemoLine(saleId, lineId);
    if (!state) return { ok: false, error: 'The sale is no longer open.' };
    return { ok: true, state };
  }
  const removed = await removeSaleLine(saleId, lineId);
  if (!removed.ok) {
    return { ok: false, error: removed.error ?? 'Could not remove the line.' };
  }
  const refreshed = await refreshSaleState(saleId);
  if (!refreshed.ok || !refreshed.state) {
    return { ok: false, error: refreshed.error ?? 'Could not read the sale.' };
  }
  return { ok: true, state: refreshed.state };
}

/** Take a payment — Cash, UPI, Card, Voucher or Credit. Starts AUTHORISED. `reference` is the voucher code (VOUCHER) or the customer reference (CREDIT). */
export async function addPayment(
  mode: TillMode,
  saleId: string,
  input: { method: string; amount: number; reference?: string | null },
): Promise<TillActionResult> {
  if (!Number.isFinite(input.amount) || input.amount <= 0) {
    return { ok: false, error: 'Payment must be more than zero.' };
  }
  if (input.method === 'VOUCHER' && !input.reference?.trim()) {
    return { ok: false, error: 'Enter the voucher code.' };
  }
  if (input.method === 'CREDIT' && !input.reference?.trim()) {
    return { ok: false, error: 'Enter the customer reference for this credit sale.' };
  }
  if (mode === 'demo') {
    const state = addDemoPayment(saleId, input);
    if (!state) return { ok: false, error: 'The sale is no longer open.' };
    return { ok: true, state };
  }
  const added = await addSalePayment(saleId, input);
  if (!added.ok) {
    return { ok: false, error: added.error ?? 'Could not take the payment.' };
  }
  const refreshed = await refreshSaleState(saleId);
  if (!refreshed.ok || !refreshed.state) {
    return { ok: false, error: refreshed.error ?? 'Could not read the sale.' };
  }
  return { ok: true, state: refreshed.state };
}

/**
 * Capture an AUTHORISED payment. UPI/Card go through the payment gateway
 * first (lib/payment-gateway — today the cashier's terminal confirmation;
 * when a provider is frozen its adapter verifies the transaction here).
 * Cash needs no gateway confirmation and is captured directly.
 */
export async function capturePaymentAction(
  mode: TillMode,
  saleId: string,
  paymentId: string,
): Promise<TillActionResult> {
  if (mode === 'demo') {
    const state = captureDemoPayment(saleId, paymentId);
    if (!state) {
      return { ok: false, error: 'Only an authorised payment can be captured.' };
    }
    return { ok: true, state };
  }
  const before = await refreshSaleState(saleId);
  if (!before.ok || !before.state) {
    return { ok: false, error: before.error ?? 'Could not read the sale.' };
  }
  const payment = before.state.payments.find((p) => p.id === paymentId);
  if (!payment) return { ok: false, error: 'Payment not found.' };
  if (payment.status !== 'AUTHORISED') {
    return { ok: false, error: 'Only an authorised payment can be captured.' };
  }
  if (payment.method === 'UPI' || payment.method === 'CARD') {
    const gateway = getPaymentGateway();
    const confirmed = await gateway.confirmCapture({
      paymentId: payment.id,
      saleId,
      method: payment.method as 'UPI' | 'CARD',
      amount: payment.amount,
      reference: payment.reference,
    });
    if (!confirmed.confirmed) {
      return {
        ok: false,
        error:
          confirmed.message ??
          'The payment gateway did not confirm this payment.',
      };
    }
  }
  const captured = await capturePayment(paymentId);
  if (!captured.ok) {
    return { ok: false, error: captured.error ?? 'Could not capture the payment.' };
  }
  const refreshed = await refreshSaleState(saleId);
  if (!refreshed.ok || !refreshed.state) {
    return { ok: false, error: refreshed.error ?? 'Could not read the sale.' };
  }
  return { ok: true, state: refreshed.state };
}

/**
 * Complete the sale — needs ≥1 line and payments covering the total, and
 * every line's quantity within the stock available to promise (ATP).
 * Negative stock is disallowed (Gate G1), so a line over ATP blocks the
 * sale with a plain message naming the product and what is available.
 * Live mode reads ATP from Inventory per SKU; demo mode uses the DEMO
 * ATP figures (Colgate 18, Toor Dal 6, Amul Milk 41). Offline sales
 * cannot check stock — no connection — so the check does not run there;
 * the synced sale is completed by the server as before.
 */
export async function completeSaleAction(
  mode: TillMode,
  saleId: string,
): Promise<TillActionResult> {
  if (mode === 'demo') {
    const state = getDemoSaleState(saleId);
    if (!state) {
      return { ok: false, error: 'The sale is no longer open.' };
    }
    const shortfall = findAtpShortfall(
      state.lines,
      DEMO_ATP,
      Object.fromEntries(DEMO_PRODUCTS.map((p) => [p.skuId, p.name])),
    );
    if (shortfall) {
      return { ok: false, error: atpShortfallMessage(shortfall) };
    }
    const completed = completeDemoSale(saleId);
    if (!completed) {
      return {
        ok: false,
        error: 'The sale needs at least one line and payment covering the total.',
      };
    }
    return { ok: true, state: completed, todaySales: getDemoTodaySales() };
  }
  const before = await refreshSaleState(saleId);
  if (!before.ok || !before.state) {
    return { ok: false, error: before.error ?? 'Could not read the sale.' };
  }
  const sale = before.state.sale;
  if (sale.status !== 'DRAFT') {
    return { ok: false, error: 'Only a draft sale can be completed.' };
  }
  const distinctSkus = [...new Set(before.state.lines.map((l) => l.skuId))];
  const atpBySku: Record<string, number> = {};
  const namesBySku: Record<string, string> = {};
  for (const skuId of distinctSkus) {
    const [atp, sku] = await Promise.all([
      getAtpForSku(skuId, sale.storeId),
      getSku(skuId),
    ]);
    if (sku.live && sku.data) namesBySku[skuId] = sku.data.name;
    if (!atp.live || !atp.data) {
      return {
        ok: false,
        error: `Could not check the stock for ${namesBySku[skuId] ?? 'this product'} — the sale cannot complete until stock is confirmed.`,
      };
    }
    atpBySku[skuId] = atp.data.availableQty;
  }
  const shortfall = findAtpShortfall(before.state.lines, atpBySku, namesBySku);
  if (shortfall) {
    return { ok: false, error: atpShortfallMessage(shortfall) };
  }
  const completed = await completeSale(saleId);
  if (!completed.ok) {
    return { ok: false, error: completed.error ?? 'Could not complete the sale.' };
  }
  const refreshed = await refreshSaleState(saleId);
  if (!refreshed.ok || !refreshed.state) {
    return { ok: false, error: refreshed.error ?? 'Could not read the sale.' };
  }
  return { ok: true, state: refreshed.state, todaySales: await todaysSales('live') };
}

/**
 * Void a COMPLETED sale. The approver must differ from the voider — the
 * API returns 400 on a self-approved void, and this checks first so the
 * till can say so plainly. Live: the approver is a user id (Guid);
 * demo: the approver is a name.
 */
export async function voidSaleAction(
  mode: TillMode,
  saleId: string,
  reasonCode: string,
  approvedBy: string,
): Promise<TillActionResult> {
  if (!reasonCode.trim()) {
    return { ok: false, error: 'Pick a reason for the void.' };
  }
  if (mode === 'demo') {
    const problem = validateVoidApproval(DEMO_CASHIER, approvedBy);
    if (problem) return { ok: false, error: problem };
    const state = voidDemoSale(saleId, approvedBy);
    if (!state) {
      return { ok: false, error: 'Only a completed sale can be voided.' };
    }
    return { ok: true, state, todaySales: getDemoTodaySales() };
  }
  const voidedBy = await getCurrentUserId();
  if (!voidedBy) {
    return { ok: false, error: 'Your sign-in has expired — log in again.' };
  }
  if (!isGuid(approvedBy.trim())) {
    return { ok: false, error: 'The approver must be a user ID.' };
  }
  const problem = validateVoidApproval(voidedBy, approvedBy.trim());
  if (problem) return { ok: false, error: problem };
  const voided = await voidSale(saleId, {
    reasonCode: reasonCode.trim(),
    voidedBy,
    approvedBy: approvedBy.trim(),
  });
  if (!voided.ok) {
    return { ok: false, error: voided.error ?? 'Could not void the sale.' };
  }
  const refreshed = await refreshSaleState(saleId);
  const sales = await todaysSales('live');
  return {
    ok: true,
    state: refreshed.ok ? refreshed.state : undefined,
    todaySales: sales,
  };
}

/** Today's completed + voided bills, for the "Bills today" list. */
export async function getBillsToday(mode: TillMode): Promise<Sale[]> {
  return todaysSales(mode);
}

/** Form version of openDay — (mode, prevState, formData) for useActionState. */
export async function openDayForm(
  mode: TillMode,
  _prevState: { ok: boolean; error?: string },
  formData: FormData,
): Promise<{ ok: boolean; error?: string }> {
  const raw = formData.get('openingCash');
  const openingCash = typeof raw === 'string' ? Number(raw) : NaN;
  const storeId = formData.get('storeId');
  const tillId = formData.get('tillId');
  return openDay(
    mode,
    openingCash,
    typeof storeId === 'string' ? storeId : '',
    typeof tillId === 'string' ? tillId : '',
  );
}

/**
 * Replay one offline-queued sale against the live POS API. The sale is
 * created with the draft's own invoice number + idempotency key and
 * offlineCreated: true, so a replay of a half-synced sale returns the
 * original (200) instead of a duplicate. Lines/payments already on the
 * server are matched and not re-added; a DRAFT sale is completed once
 * covered. The sale is then recorded in the POS offline-sync queue and
 * marked synced. A 409 on the queue record means the queue already holds
 * the document — the sale itself is confirmed, so the draft still counts
 * as synced.
 */
export async function syncOfflineSaleAction(
  draft: OfflineSaleDraft,
): Promise<{ ok: boolean; error?: string; serverSaleId?: string }> {
  if (draft.lines.length === 0) {
    return { ok: false, error: 'Nothing to sync — the queued sale has no lines.' };
  }
  const created = await createSale(
    { id: draft.daySessionId, storeId: draft.storeId, tillId: draft.tillId },
    {
      offlineCreated: true,
      invoiceNumber: draft.invoiceNumber,
      idempotencyKey: draft.idempotencyKey,
    },
  );
  if (!created.ok || !created.data) {
    return {
      ok: false,
      error: created.error ?? 'Could not sync the sale.',
    };
  }
  const sale = created.data;
  const fresh = created.status === 201;
  let state = await refreshSaleState(sale.id);
  if (!state.ok || !state.state) {
    return { ok: false, error: state.error ?? 'Could not read the sale.' };
  }
  if (fresh || state.state.sale.status === 'DRAFT') {
    for (const line of draft.lines) {
      const present = state.state.lines.some(
        (l) =>
          l.skuId === line.skuId &&
          l.qty === line.qty &&
          l.unitPrice === line.unitPrice &&
          l.discount === line.discount &&
          l.taxRate === line.taxRate &&
          (l.batchId ?? null) === (line.batchId ?? null),
      );
      if (present) continue;
      const added = await addSaleLine(sale.id, {
        skuId: line.skuId,
        qty: line.qty,
        unitPrice: line.unitPrice,
        discount: line.discount,
        taxRate: line.taxRate,
        batchId: line.batchId ?? null,
      });
      if (!added.ok) {
        return { ok: false, error: added.error ?? 'Could not sync a line.' };
      }
    }
    for (const payment of draft.payments) {
      const present = state.state.payments.some(
        (p) =>
          p.method === payment.method &&
          p.amount === payment.amount &&
          (p.reference ?? null) === (payment.reference ?? null),
      );
      if (present) continue;
      const added = await addSalePayment(sale.id, {
        method: payment.method,
        amount: payment.amount,
        reference: payment.reference ?? null,
      });
      if (!added.ok) {
        return { ok: false, error: added.error ?? 'Could not sync a payment.' };
      }
    }
    state = await refreshSaleState(sale.id);
    if (!state.ok || !state.state) {
      return { ok: false, error: state.error ?? 'Could not read the sale.' };
    }
    if (state.state.sale.status === 'DRAFT') {
      const completed = await completeSale(sale.id);
      if (!completed.ok) {
        return {
          ok: false,
          error: completed.error ?? 'Could not complete the synced sale.',
        };
      }
    }
  }
  const payload = JSON.stringify({
    invoiceNumber: draft.invoiceNumber,
    total: draft.lines.reduce(
      (sum, l) => sum + l.qty * l.unitPrice - l.discount,
      0,
    ),
  });
  const queued = await enqueueOfflineSync('SALE', sale.id, payload);
  if (queued.ok && queued.data) {
    const synced = await markOfflineSyncSynced(queued.data.id);
    if (!synced.ok) {
      return {
        ok: false,
        error: 'Sale is on the server but the sync record failed — retry.',
        serverSaleId: sale.id,
      };
    }
  } else if (!queued.ok && queued.status !== 409) {
    return {
      ok: false,
      error: 'Sale is on the server but the sync record failed — retry.',
      serverSaleId: sale.id,
    };
  }
  revalidatePath('/app/pos/sell');
  return { ok: true, serverSaleId: sale.id };
}

/** The server's OPEN sync conflicts, for the queue panel (live only). */
export async function listSyncConflictsAction(): Promise<{
  ok: boolean;
  error?: string;
  items: { id: string; status: string; documentType?: string | null; documentId?: string | null }[];
}> {
  const result = await listSyncConflicts();
  if (!result.live || !result.data) {
    return { ok: false, error: 'Could not reach the Anaya services.', items: [] };
  }
  return {
    ok: true,
    items: (result.data.items ?? [])
      .filter((c) => c.status === 'OPEN')
      .map((c) => ({
        id: c.id,
        status: c.status,
        documentType: c.documentType ?? null,
        documentId: c.documentId ?? null,
      })),
  };
}

/**
 * Resolve a sync conflict with SERVER_WINS. Server wins for masters; the
 * charged price on a bill never changes — the panel says so next to the
 * button.
 */
export async function resolveSyncConflictAction(
  conflictId: string,
): Promise<{ ok: boolean; error?: string }> {
  const userId = await getCurrentUserId();
  if (!userId) {
    return { ok: false, error: 'Your sign-in has expired — log in again.' };
  }
  const resolved = await resolveSyncConflict(conflictId, userId, 'SERVER_WINS');
  if (!resolved.ok) {
    return { ok: false, error: resolved.error ?? 'Could not resolve the conflict.' };
  }
  revalidatePath('/app/pos/sell');
  return { ok: true };
}
