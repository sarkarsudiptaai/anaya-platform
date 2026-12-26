// In-memory demo till — used only when the gateway is unreachable, so the
// whole sell flow still works end to end with the established demo figures.
// Module-level state lives in the running server process and resets when it
// restarts; nothing here is ever presented as live.
//
// Demo products and prices come from the clean journey (day/sell.html):
// Colgate ₹99, Toor Dal ₹165, Amul Milk ₹66 — one of each is the ₹330 bill.
// The demo invoice is INV-1001, the established invoice number.
import type { Sale, DaySession } from '@/lib/api';
import { DEFAULT_STORE, DEFAULT_TILL } from '@/lib/store-directory';
import type { SaleLine, SalePayment } from '@/lib/pos-api';
import { DEMO } from '@/lib/demo-data';

export type DemoProduct = {
  skuId: string;
  name: string;
  price: number;
  /** Demo barcode — the demo sku id, so a scan of it resolves the product. */
  barcode: string;
};

export const DEMO_PRODUCTS: DemoProduct[] = [
  { skuId: 'demo-colgate', name: 'Colgate', price: 99, barcode: 'demo-colgate' },
  { skuId: 'demo-toor-dal', name: 'Toor Dal', price: 165, barcode: 'demo-toor-dal' },
  { skuId: 'demo-amul-milk', name: 'Amul Milk', price: 66, barcode: 'demo-amul-milk' },
];

/** The person at the till in demo mode (DEMO.user). */
export const DEMO_CASHIER = DEMO.user.name;

export type DemoSaleState = {
  sale: Sale;
  lines: SaleLine[];
  payments: SalePayment[];
};

type DemoStore = {
  session: DaySession | null;
  sales: Map<string, DemoSaleState>;
  invoiceCounter: number;
  lineCounter: number;
  paymentCounter: number;
};

const store: DemoStore = {
  session: null,
  sales: new Map(),
  invoiceCounter: 1001,
  lineCounter: 0,
  paymentCounter: 0,
};

function nowIso(): string {
  return new Date().toISOString();
}

function demoSession(openingCash: number): DaySession {
  return {
    id: 'demo-session',
    storeId: DEFAULT_STORE.id,
    tillId: DEFAULT_TILL.id,
    openedBy: DEMO_CASHIER,
    businessDate: nowIso().slice(0, 10),
    closedBy: null,
    closeOverrideReason: null,
    closeApprovedBy: null,
    reopenOfSessionId: null,
    reopenReason: null,
    reopenApprovedBy: null,
    openedAt: nowIso(),
    openingCash,
    status: 'OPEN',
    closedAt: null,
    closingCash: null,
    expectedCash: null,
    variance: null,
    createdAt: nowIso(),
    updatedAt: nowIso(),
    version: 1,
  };
}

export function getDemoSession(): DaySession | null {
  return store.session;
}

export function openDemoSession(openingCash: number): DaySession {
  store.session = demoSession(openingCash);
  return store.session;
}

export function getDemoTodaySales(): Sale[] {
  return [...store.sales.values()]
    .map((s) => s.sale)
    .sort((a, b) => b.createdAt.localeCompare(a.createdAt));
}

export function createDemoSale(session: DaySession): DemoSaleState {
  const invoiceNumber = `INV-${store.invoiceCounter++}`;
  const sale: Sale = {
    id: `demo-sale-${store.invoiceCounter}`,
    invoiceNumber,
    storeId: session.storeId,
    tillId: session.tillId,
    daySessionId: session.id,
    customerId: null,
    status: 'DRAFT',
    subtotal: 0,
    discountTotal: 0,
    taxTotal: 0,
    grandTotal: 0,
    offlineCreated: false,
    syncedAt: null,
    idempotencyKey: `demo-key-${store.invoiceCounter}`,
    createdAt: nowIso(),
    updatedAt: nowIso(),
    version: 1,
  };
  const state: DemoSaleState = { sale, lines: [], payments: [] };
  store.sales.set(sale.id, state);
  return state;
}

function retotal(state: DemoSaleState): void {
  const subtotal = state.lines.reduce(
    (sum, l) => sum + l.qty * l.unitPrice,
    0,
  );
  const discountTotal = state.lines.reduce((sum, l) => sum + l.discount, 0);
  const taxTotal = state.lines.reduce((sum, l) => sum + l.taxAmount, 0);
  const grandTotal = state.lines.reduce((sum, l) => sum + l.lineTotal, 0);
  state.sale = {
    ...state.sale,
    subtotal,
    discountTotal,
    taxTotal,
    grandTotal,
    updatedAt: nowIso(),
    version: state.sale.version + 1,
  };
}

export function addDemoLine(
  saleId: string,
  input: { skuId: string; name: string; qty: number; unitPrice: number; discount: number },
): DemoSaleState | null {
  const state = store.sales.get(saleId);
  if (!state || state.sale.status !== 'DRAFT') return null;
  const line: SaleLine = {
    id: `demo-line-${++store.lineCounter}`,
    saleId,
    skuId: input.skuId,
    qty: input.qty,
    unitPrice: input.unitPrice,
    discount: input.discount,
    taxRate: 0,
    taxAmount: 0,
    lineTotal: input.qty * input.unitPrice - input.discount,
    batchId: null,
    createdAt: nowIso(),
    updatedAt: nowIso(),
    version: 1,
  };
  state.lines.push(line);
  retotal(state);
  return state;
}

export function removeDemoLine(
  saleId: string,
  lineId: string,
): DemoSaleState | null {
  const state = store.sales.get(saleId);
  if (!state || state.sale.status !== 'DRAFT') return null;
  state.lines = state.lines.filter((l) => l.id !== lineId);
  retotal(state);
  return state;
}

export function addDemoPayment(
  saleId: string,
  input: { method: string; amount: number; reference?: string | null },
): DemoSaleState | null {
  const state = store.sales.get(saleId);
  if (!state || state.sale.status !== 'DRAFT') return null;
  const payment: SalePayment = {
    id: `demo-payment-${++store.paymentCounter}`,
    saleId,
    method: input.method,
    amount: input.amount,
    reference: input.reference ?? null,
    status: 'AUTHORISED',
    createdAt: nowIso(),
    updatedAt: nowIso(),
    version: 1,
  };
  state.payments.push(payment);
  return state;
}

/** Capture an AUTHORISED demo payment. Returns null when it cannot capture. */
export function captureDemoPayment(
  saleId: string,
  paymentId: string,
): DemoSaleState | null {
  const state = store.sales.get(saleId);
  if (!state) return null;
  const payment = state.payments.find((p) => p.id === paymentId);
  if (!payment || payment.status !== 'AUTHORISED') return null;
  payment.status = 'CAPTURED';
  payment.updatedAt = nowIso();
  payment.version += 1;
  return state;
}

export function completeDemoSale(saleId: string): DemoSaleState | null {
  const state = store.sales.get(saleId);
  if (!state || state.sale.status !== 'DRAFT') return null;
  if (state.lines.length === 0) return null;
  const paid = state.payments
    .filter((p) => p.status === 'AUTHORISED' || p.status === 'CAPTURED')
    .reduce((sum, p) => sum + p.amount, 0);
  if (paid < state.sale.grandTotal) return null;
  state.sale = {
    ...state.sale,
    status: 'COMPLETED',
    updatedAt: nowIso(),
    version: state.sale.version + 1,
  };
  return state;
}

/** Void a completed demo sale. Returns null when the rule blocks it. */
export function voidDemoSale(
  saleId: string,
  approvedBy: string,
): DemoSaleState | null {
  const state = store.sales.get(saleId);
  if (!state || state.sale.status !== 'COMPLETED') return null;
  if (!approvedBy.trim() || approvedBy.trim() === DEMO_CASHIER) return null;
  state.sale = {
    ...state.sale,
    status: 'VOIDED',
    updatedAt: nowIso(),
    version: state.sale.version + 1,
  };
  return state;
}

export function getDemoSaleState(saleId: string): DemoSaleState | null {
  return store.sales.get(saleId) ?? null;
}

/** Till label for the demo session header. */
export function demoTillLabel(): string {
  return DEFAULT_TILL.label;
}

/** Attach/clear the demo sale customer (Slice 10 Part B demo till). */
export function attachDemoCustomer(
  saleId: string, customerId: string | null, customerPhone: string | null,
): DemoSaleState | null {
  const state = store.sales.get(saleId);
  if (!state) return null;
  state.sale = { ...state.sale, customerId, customerPhone };
  return state;
}

/** Remove an AUTHORISED demo tender entered in error (DRAFT only). */
export function removeDemoPayment(saleId: string, paymentId: string): DemoSaleState | null {
  const state = store.sales.get(saleId);
  if (!state || state.sale.status !== 'DRAFT') return null;
  const payment = state.payments.find((p) => p.id === paymentId);
  if (!payment || payment.status !== 'AUTHORISED') return null;
  state.payments = state.payments.filter((p) => p.id !== paymentId);
  return state;
}

/** Mark an AUTHORISED demo tender FAILED (terminal, never counts). */
export function failDemoPayment(saleId: string, paymentId: string): DemoSaleState | null {
  const state = store.sales.get(saleId);
  if (!state) return null;
  const payment = state.payments.find((p) => p.id === paymentId);
  if (!payment || payment.status !== 'AUTHORISED') return null;
  payment.status = 'FAILED';
  payment.updatedAt = nowIso();
  payment.version += 1;
  return state;
}

/** DRAFT demo sales for a session (resume after refresh). */
export function getDemoDraftSales(sessionId: string): Sale[] {
  return getDemoTodaySales().filter(
    (s) => s.daySessionId === sessionId && s.status === 'DRAFT');
}
