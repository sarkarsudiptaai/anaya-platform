// Server Actions for the till. The token never reaches the browser —
// every mutation runs here, through the gateway client, and returns plain
// data to the client component.
//
// `mode` comes from the page (live when the gateway answered at render,
// demo only on explicit opt-in — S-E5.13). Live failures surface as
// honest errors; they never silently fall back to demo figures.
'use server';

import { revalidatePath } from 'next/cache';

import {
  addSaleLine,
  addSalePayment,
  atpShortfallMessage,
  capturePayment,
  failPayment,
  getDraftSalesForSession,
  removeSalePayment,
  completeSale,
  createSale,
  findAtpShortfall,
  getAtpForSku,
  getCurrentUserId,
  getEffectivePrice,
  getSku,
  listBatches,
  listSyncConflicts,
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
import {
  closeShift as closeShiftApi,
  holdSale as holdSaleApi,
  listHeldSales,
  openShift as openShiftApi,
  recallSale as recallSaleApi,
  recordCashMovement,
} from '@/lib/pos-lifecycle-api';
import { getPaymentGateway } from '@/lib/payment-gateway';
import {
  debitCredit, getTillSummaryById, getTillSummaryByPhone,
  quickCreateCustomer, redeemCoupon, redeemPoints, validateCoupon,
} from '@/lib/customer-api';
import {
  normalizePhone, parsePointsTenderReference, requiresCustomer,
  type TillSummary,
} from '@/lib/customer-shared';
import { attachSaleCustomer } from '@/lib/pos-api';
import { DEMO } from '@/lib/demo-data';
import type { IngestDocument } from '@/lib/device-sync';
import {
  ackPack,
  enrolDevice,
  fetchIngestionStatus,
  fetchOfflinePolicy,
  fetchPackDelta,
  fetchPackSnapshot,
  heartbeat,
  ingestBatch,
} from '@/lib/ingestion-api';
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
  failDemoPayment,
  getDemoDraftSales,
  removeDemoPayment,
  completeDemoSale,
  createDemoSale,
  attachDemoCustomer,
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
  /** Pack tax rate — null when HSN unknown (fail closed, Slice 6). */
  taxRate?: number | null;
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
  const result = await openDaySession(openingCash, storeId, tillId);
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

/** Add one line — server resolves price + GST (Slice 6); client figures are claims. No HSN/rate fails closed, never silent 0%. `batchId` is the picked batch, or null when the product has no batches. */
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
  if (taxRate === null) {
    return {
      ok: false,
      error:
        'No GST rate for this product (HSN master missing) — it cannot be sold at silent 0%. Ask the manager to fix the HSN master.',
    };
  }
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

/** Take a payment — Cash, UPI, Card, Voucher, Credit (udhaar), Points or
 * Coupon. Starts AUTHORISED. CREDIT/POINTS/COUPON only against the
 * identified customer attached to the sale (Slice 10 Part B, fail-closed;
 * free-text credit reference retired — reference IS the customer id). */
export async function addPayment(
  mode: TillMode,
  saleId: string,
  input: { method: string; amount: number; reference?: string | null;
    dueDate?: string | null },
): Promise<TillActionResult> {
  if (!Number.isFinite(input.amount) || input.amount <= 0) {
    return { ok: false, error: 'Payment must be more than zero.' };
  }
  if (input.method === 'VOUCHER' && !input.reference?.trim()) {
    return { ok: false, error: 'Enter the voucher code.' };
  }
  if (requiresCustomer(input.method)) {
    if (mode === 'demo') {
      const demoState = getDemoSaleState(saleId);
      if (!demoState?.sale.customerId) {
        return { ok: false, error: 'Attach a customer first — credit, points and coupons need an identified customer.' };
      }
    } else {
      const current = await refreshSaleState(saleId);
      if (!current.ok || !current.state) {
        return { ok: false, error: current.error ?? 'Could not read the sale.' };
      }
      const customerId = current.state.sale.customerId;
      if (!customerId) {
        return { ok: false, error: 'Attach a customer first — credit, points and coupons need an identified customer.' };
      }
      if (input.method === 'CREDIT' && input.reference?.trim() !== customerId) {
        return { ok: false, error: 'Credit is booked against the attached customer only.' };
      }
      if (input.method === 'POINTS'
        && parsePointsTenderReference(input.reference ?? null, saleId) === null) {
        return { ok: false, error: 'Choose how many points to redeem.' };
      }
      if (input.method === 'COUPON' && !input.reference?.trim()) {
        return { ok: false, error: 'Enter the coupon code.' };
      }
    }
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
  if (requiresCustomer(payment.method)) {
    return { ok: false, error: 'Credit, points and coupon tenders settle against the customer when the sale completes — complete the sale to capture them.' };
  }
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


/** Remove an AUTHORISED tender entered in error (DRAFT sale only). */
export async function removePaymentAction(
  mode: TillMode, saleId: string, paymentId: string,
): Promise<TillActionResult> {
  if (mode === 'demo') {
    const state = removeDemoPayment(saleId, paymentId);
    return state ? { ok: true, state }
      : { ok: false, error: 'Only an authorised tender on an open sale can be removed.' };
  }
  const before = await refreshSaleState(saleId);
  if (!before.ok || !before.state) return { ok: false, error: before.error ?? 'Could not read the sale.' };
  const payment = before.state.payments.find((p) => p.id === paymentId);
  if (!payment) return { ok: false, error: 'Payment not found.' };
  if (payment.status !== 'AUTHORISED') {
    return { ok: false, error: 'Only an authorised tender can be removed — captured money is refunded, not deleted.' };
  }
  const removed = await removeSalePayment(saleId, paymentId);
  if (!removed.ok) return { ok: false, error: removed.error ?? 'Could not remove the tender.' };
  const refreshed = await refreshSaleState(saleId);
  return refreshed.ok && refreshed.state ? { ok: true, state: refreshed.state }
    : { ok: false, error: refreshed.error ?? 'Could not read the sale.' };
}

/** Mark an AUTHORISED tender FAILED (terminal declined / did not go through). */
export async function failPaymentAction(
  mode: TillMode, saleId: string, paymentId: string,
): Promise<TillActionResult> {
  if (mode === 'demo') {
    const state = failDemoPayment(saleId, paymentId);
    return state ? { ok: true, state }
      : { ok: false, error: 'Only an authorised payment can be marked failed.' };
  }
  const failed = await failPayment(paymentId);
  if (!failed.ok) return { ok: false, error: failed.error ?? 'Could not mark the payment failed.' };
  const refreshed = await refreshSaleState(saleId);
  return refreshed.ok && refreshed.state ? { ok: true, state: refreshed.state }
    : { ok: false, error: refreshed.error ?? 'Could not read the sale.' };
}

/** DRAFT sales for the open session — resume after refresh/navigation. */
export async function listDraftSalesAction(
  mode: TillMode, sessionId: string,
): Promise<{ ok: boolean; error?: string; items: Sale[] }> {
  if (mode === 'demo') return { ok: true, items: getDemoDraftSales(sessionId) };
  const r = await getDraftSalesForSession(sessionId);
  return r.live && r.data !== null ? { ok: true, items: r.data }
    : { ok: false, error: 'Could not load draft sales.', items: [] };
}

/** Resume one DRAFT sale (lines + payments) into the till. */
export async function resumeDraftSaleAction(
  mode: TillMode, saleId: string,
): Promise<TillActionResult> {
  if (mode === 'demo') {
    const state = getDemoSaleState(saleId);
    return state && state.sale.status === 'DRAFT' ? { ok: true, state }
      : { ok: false, error: 'That draft sale is no longer open.' };
  }
  const refreshed = await refreshSaleState(saleId);
  if (!refreshed.ok || !refreshed.state) {
    return { ok: false, error: refreshed.error ?? 'Could not read the sale.' };
  }
  if (refreshed.state.sale.status !== 'DRAFT') {
    return { ok: false, error: 'That sale is no longer a draft.' };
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
  // Slice 10 Part B: settle customer tenders against Customer BEFORE
  // capturing them and completing — udhaar debit (limit enforced there,
  // fail-closed), points redeem, coupon redeem. Idempotency keys make a
  // completion retry safe; a refusal leaves the sale draft and unpaid.
  const customerTenders = before.state.payments.filter(
    (p) => requiresCustomer(p.method) && p.status === 'AUTHORISED');
  if (customerTenders.length > 0) {
    const customerId = sale.customerId;
    if (!customerId) {
      return { ok: false, error: 'This sale carries a customer tender but no attached customer.' };
    }
    const summary = await getTillSummaryById(customerId);
    if (!summary.live || !summary.data) {
      return { ok: false, error: 'Could not reach the customer record — the sale cannot complete until credit/points are confirmed.' };
    }
    for (const tender of customerTenders) {
      if (tender.method === 'CREDIT') {
        const dueDays = 30;
        const debited = await debitCredit(customerId, tender.amount, saleId,
          dueDays, `pos-credit:${saleId}:${tender.id}`);
        if (!debited.ok) {
          return { ok: false, error: debited.error ?? 'Udhaar debit refused.' };
        }
      } else if (tender.method === 'POINTS') {
        const points = parsePointsTenderReference(tender.reference, saleId);
        const account = summary.data.loyaltyAccount;
        if (points === null || !account) {
          return { ok: false, error: 'Points tender is not readable or the customer has no loyalty account.' };
        }
        const redeemed = await redeemPoints(account.id, points, saleId,
          `pos-redeem:${saleId}:${tender.id}`);
        if (!redeemed.ok) {
          return { ok: false, error: redeemed.error ?? 'Points redemption refused.' };
        }
      } else if (tender.method === 'COUPON') {
        const redeemed = await redeemCoupon(tender.reference ?? '',
          sale.grandTotal, customerId, saleId);
        if (!redeemed.ok || !redeemed.data?.valid) {
          return { ok: false, error: redeemed.data?.reason ?? redeemed.error ?? 'Coupon redemption refused.' };
        }
        if (Math.abs(redeemed.data.discountAmount - tender.amount) > 0.01) {
          return { ok: false, error: `Coupon discount changed to ₹${redeemed.data.discountAmount} — remove the coupon tender and add it again.` };
        }
      }
      const captured = await capturePayment(tender.id);
      if (!captured.ok) {
        return { ok: false, error: captured.error ?? 'Could not capture the customer tender.' };
      }
    }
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
  if (!approvedBy.trim()) {
    return { ok: false, error: 'The manager must approve with their sign-in token.' };
  }
  const voided = await voidSale(saleId, {
    reasonCode: reasonCode.trim(),
    approverToken: approvedBy.trim(),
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
 * Slice 5 ingestion (S-E4.2): the whole document batch goes to the POS
 * ingestion endpoint bound to the enrolled device credential; the
 * server acks/rejects per document. No FE replay — sale+lines+payments
 * post atomically server-side or not at all.
 */
export async function ingestBatchAction(
  deviceId: string,
  credential: string,
  documents: IngestDocument[],
) {
  const result = await ingestBatch(deviceId, credential, documents);
  if (result.ok) revalidatePath('/app/pos/sell');
  return result;
}

export async function enrolDeviceAction(input: {
  deviceCode: string;
  enrolmentCode: string;
}) {
  return enrolDevice({
    ...input,
    appVersion: 'anaya-web',
    platform: 'web-pwa',
  });
}

export async function packSnapshotAction(deviceId: string, credential: string) {
  return fetchPackSnapshot(deviceId, credential);
}

export async function packDeltaAction(
  deviceId: string,
  credential: string,
  sinceVersion: number,
) {
  return fetchPackDelta(deviceId, credential, sinceVersion);
}

export async function packAckAction(
  deviceId: string,
  credential: string,
  packVersion: number,
) {
  return ackPack(deviceId, credential, packVersion);
}

export async function offlinePolicyAction(deviceId: string, credential: string) {
  return fetchOfflinePolicy(deviceId, credential);
}

export async function ingestionStatusAction(deviceId: string, credential: string) {
  return fetchIngestionStatus(deviceId, credential);
}

export async function heartbeatAction(
  deviceId: string,
  credential: string,
  queue: { queueDepth: number; queueOldestAt: string | null; queueValue: number },
) {
  return heartbeat(deviceId, credential, {
    appVersion: 'anaya-web',
    platform: 'web-pwa',
    ...queue,
  });
}

/** The server's OPEN sync conflicts, for the queue panel (live only). */
export async function listSyncConflictsAction(): Promise<{
  ok: boolean;
  error?: string;
  items: {
    id: string;
    status: string;
    documentType?: string | null;
    documentId?: string | null;
    conflictType?: string | null;
    detail?: string | null;
    deviceId?: string | null;
  }[];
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
        conflictType: c.conflictType ?? null,
        detail: c.detail ?? null,
        deviceId: c.deviceId ?? null,
      })),
  };
}

/**
 * Resolve a sync conflict by EXECUTING an action server-side (S-E4.3):
 * accept charged price / accept as late / repost to an open session /
 * reverse the sale (approver step-up token required). Server wins for
 * masters; the charged price on a bill never changes.
 */
export async function resolveSyncConflictAction(
  conflictId: string,
  action?: string,
  targetDaySessionId?: string | null,
  approverToken?: string,
): Promise<{ ok: boolean; error?: string }> {
  const userId = await getCurrentUserId();
  if (!userId) {
    return { ok: false, error: 'Your sign-in has expired — log in again.' };
  }
  const resolved = await resolveSyncConflict(
    conflictId,
    action ?? 'SERVER_WINS',
    action,
    targetDaySessionId,
    approverToken,
  );
  if (!resolved.ok) {
    return { ok: false, error: resolved.error ?? 'Could not resolve the conflict.' };
  }
  revalidatePath('/app/pos/sell');
  return { ok: true };
}

/** Slice 6 lifecycle actions (hold/recall, shift, drawer movements). */
export async function holdSaleAction(
  mode: TillMode, saleId: string, reason: string, recallCode: string,
): Promise<{ ok: boolean; error?: string }> {
  if (mode === 'demo') return { ok: false, error: 'Hold is live-only in demo.' };
  const r = await holdSaleApi(saleId, reason, recallCode);
  return r.ok ? { ok: true } : { ok: false, error: r.error };
}

export async function recallSaleAction(
  mode: TillMode, saleId: string, recallCode: string,
  targetDaySessionId: string | null,
): Promise<TillActionResult> {
  if (mode === 'demo') return { ok: false, error: 'Recall is live-only in demo.' };
  const r = await recallSaleApi(saleId, recallCode, targetDaySessionId);
  if (!r.ok) return { ok: false, error: r.error };
  const refreshed = await refreshSaleState(saleId);
  return refreshed.ok && refreshed.state
    ? { ok: true, state: refreshed.state }
    : { ok: false, error: refreshed.error ?? 'Could not read the sale.' };
}

export async function listHeldSalesAction(
  mode: TillMode, storeId: string,
): Promise<{ ok: boolean; error?: string; items: Sale[] }> {
  if (mode === 'demo') return { ok: true, items: [] };
  const r = await listHeldSales(storeId);
  return r.ok
    ? { ok: true, items: r.data ?? [] }
    : { ok: false, error: r.error, items: [] };
}

export async function openShiftAction(
  mode: TillMode, daySessionId: string, openingFloat: number,
): Promise<{ ok: boolean; error?: string; shiftId?: string }> {
  if (mode === 'demo') return { ok: false, error: 'Shift is live-only in demo.' };
  const r = await openShiftApi(daySessionId, openingFloat);
  return r.ok && r.data
    ? { ok: true, shiftId: r.data.id }
    : { ok: false, error: r.error };
}

export async function closeShiftAction(
  mode: TillMode, shiftId: string, handoverCount: number | null,
): Promise<{ ok: boolean; error?: string }> {
  if (mode === 'demo') return { ok: false, error: 'Shift is live-only in demo.' };
  const r = await closeShiftApi(shiftId, handoverCount, null);
  return r.ok ? { ok: true } : { ok: false, error: r.error };
}

export async function cashMovementAction(
  mode: TillMode, daySessionId: string, movementType: string,
  amount: number, reason: string,
): Promise<{ ok: boolean; error?: string }> {
  if (mode === 'demo') return { ok: false, error: 'Drawer movements are live-only in demo.' };
  const r = await recordCashMovement({ daySessionId, movementType, amount, reason });
  return r.ok ? { ok: true } : { ok: false, error: r.error };
}

// ---------------- Slice 10 Part B customer linking ----------------

export type CustomerLookupResult = {
  ok: boolean;
  error?: string;
  summary?: TillSummary;
  notFound?: boolean;
  demo?: boolean;
};

function demoSummary(phone: string): TillSummary {
  return {
    customer: {
      id: 'demo-meera', code: 'DEMO', fullName: DEMO.customer.name,
      phone, email: null, status: 'ACTIVE', marketingConsent: true,
      consentSource: 'DEMO', mergedIntoCustomerId: null,
      lastPurchaseAt: null, createdAt: new Date().toISOString(),
    },
    loyaltyAccount: {
      id: 'demo-loyalty', customerId: 'demo-meera',
      pointsBalance: DEMO.customer.points, tier: null,
      pointsDebt: 0, lifetimeEarned: DEMO.customer.points,
    },
    pointValueRupees: 0.25,
    creditAccount: null,
  };
}

/** Phone lookup at the till (D-3 phone-first identity). */
export async function lookupCustomerAction(
  mode: TillMode, phone: string,
): Promise<CustomerLookupResult> {
  const normalized = normalizePhone(phone);
  if (!normalized) {
    return { ok: false, error: 'Enter a valid 10-digit mobile number.' };
  }
  if (mode === 'demo') return { ok: true, summary: demoSummary(normalized), demo: true };
  const result = await getTillSummaryByPhone(normalized);
  if (result.live && result.data) return { ok: true, summary: result.data };
  if (result.kind === 'not-found') return { ok: true, notFound: true };
  return { ok: false, error: 'Could not reach the customer record.' };
}

/** Quick-create at the till with consent capture, then return summary. */
export async function quickCreateCustomerAction(
  mode: TillMode,
  input: { phone: string; fullName?: string; marketingConsent: boolean },
): Promise<CustomerLookupResult> {
  const normalized = normalizePhone(input.phone);
  if (!normalized) {
    return { ok: false, error: 'Enter a valid 10-digit mobile number.' };
  }
  if (mode === 'demo') return { ok: true, summary: demoSummary(normalized), demo: true };
  const created = await quickCreateCustomer({
    phone: normalized,
    fullName: input.fullName?.trim() || undefined,
    marketingConsent: input.marketingConsent,
    consentSource: 'TILL',
  });
  if (!created.ok || !created.data) {
    // Duplicate phone: the existing customer is the identity — look up.
    if (created.status === 409) return lookupCustomerAction(mode, normalized);
    return { ok: false, error: created.error ?? 'Could not create the customer.' };
  }
  const summary = await getTillSummaryById(created.data.id);
  if (summary.live && summary.data) return { ok: true, summary: summary.data };
  return { ok: false, error: 'Customer created but the till summary could not be read.' };
}

/** Attach/change/clear (walk-in) the sale customer; afterCompletion is
 * the permission-gated attach-after path for a completed walk-in sale. */
export async function attachCustomerAction(
  mode: TillMode,
  saleId: string,
  customerId: string | null,
  customerPhone: string | null,
  afterCompletion = false,
): Promise<TillActionResult> {
  if (mode === 'demo') {
    const state = attachDemoCustomer(saleId, customerId, customerPhone);
    if (!state) return { ok: false, error: 'The sale is no longer open.' };
    return { ok: true, state };
  }
  const attached = await attachSaleCustomer(
    saleId, { customerId, customerPhone }, afterCompletion);
  if (!attached.ok) {
    return { ok: false, error: attached.error ?? 'Could not attach the customer.' };
  }
  const refreshed = await refreshSaleState(saleId);
  if (!refreshed.ok || !refreshed.state) {
    return { ok: false, error: refreshed.error ?? 'Could not read the sale.' };
  }
  return { ok: true, state: refreshed.state };
}

/** Validate a coupon against the attached customer + bill (no mutation).
 * Single coupon only — pricing-engine stacking is Slice 11 (S-E9.7). */
export async function validateCouponAction(
  mode: TillMode, code: string, billAmount: number, customerId: string,
): Promise<{ ok: boolean; error?: string; discountAmount?: number }> {
  if (mode === 'demo') {
    return { ok: false, error: 'Coupons are not part of the demo till.' };
  }
  const result = await validateCoupon(code.trim(), billAmount, customerId);
  if (!result.ok || !result.data) {
    return { ok: false, error: result.error ?? 'Coupon check failed.' };
  }
  if (!result.data.valid) {
    return { ok: false, error: result.data.reason ?? 'This coupon is not valid for this bill.' };
  }
  return { ok: true, discountAmount: result.data.discountAmount };
}
