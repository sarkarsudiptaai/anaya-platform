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
  completeSale,
  createSale,
  getCurrentUserId,
  getEffectivePrice,
  isGuid,
  openDaySession,
  refreshSaleState,
  removeSaleLine,
  searchProducts as searchProductsLive,
  validateVoidApproval,
  voidSale,
  type SaleLine,
  type TillSaleState,
} from '@/lib/pos-api';
import { getAllTodaySales, todayPeriod, type DaySession, type Sale } from '@/lib/api';
import { clampDiscount } from './totals';
import {
  DEMO_CASHIER,
  DEMO_PRODUCTS,
  addDemoLine,
  addDemoPayment,
  completeDemoSale,
  createDemoSale,
  getDemoTodaySales,
  openDemoSession,
  removeDemoLine,
  voidDemoSale,
} from './demo-store';

export type TillMode = 'live' | 'demo';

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
  /** Charged price — known only in demo mode; live prices come from Pricing at add time. */
  price?: number;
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

/** Open the day (Till 1, opening cash). Shown inline when no session is open. */
export async function openDay(
  mode: TillMode,
  openingCash: number,
): Promise<{ ok: boolean; error?: string }> {
  if (!Number.isFinite(openingCash) || openingCash < 0) {
    return { ok: false, error: 'Opening cash must be zero or more.' };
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
  const result = await openDaySession(openingCash, userId);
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
      items: DEMO_PRODUCTS.filter((p) =>
        p.name.toLowerCase().includes(lower),
      ).map((p) => ({ skuId: p.skuId, skuCode: p.skuId, name: p.name, price: p.price })),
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
    })),
  };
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

/** Add one line — price from Pricing at sale time (live) or demo prices. */
export async function addLine(
  mode: TillMode,
  saleId: string,
  input: { skuId: string; qty: number; discount: number },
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
  const added = await addSaleLine(saleId, {
    skuId: input.skuId,
    qty: input.qty,
    unitPrice,
    discount,
    taxRate: 0,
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
 * Change a line's quantity or discount. Lines are never edited — the old
 * line is removed and re-added with the same charged price (the charged
 * price stands even if master prices changed).
 */
export async function replaceLine(
  mode: TillMode,
  saleId: string,
  line: SaleLine,
  input: { qty: number; discount: number },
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

/** Take a payment — Cash, UPI or Card. Starts AUTHORISED. */
export async function addPayment(
  mode: TillMode,
  saleId: string,
  input: { method: string; amount: number },
): Promise<TillActionResult> {
  if (!Number.isFinite(input.amount) || input.amount <= 0) {
    return { ok: false, error: 'Payment must be more than zero.' };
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

/** Complete the sale — needs ≥1 line and payments covering the total. */
export async function completeSaleAction(
  mode: TillMode,
  saleId: string,
): Promise<TillActionResult> {
  if (mode === 'demo') {
    const state = completeDemoSale(saleId);
    if (!state) {
      return {
        ok: false,
        error: 'The sale needs at least one line and payment covering the total.',
      };
    }
    return { ok: true, state, todaySales: getDemoTodaySales() };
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
  return openDay(mode, openingCash);
}
