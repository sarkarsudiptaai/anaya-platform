// Demo return flow — the whole Handle-a-return flow in memory, for when
// the gateway is unreachable. Pure functions only: no fetch, no server
// imports (types only), so the client component can run them in the
// browser. The rules mirror the Returns service exactly (see
// RETURNS_EXIT_CHECK.md §6): one outcome, inspection before restock /
// dispose, every line fully accounted, refund approve-before-process with
// the caller-declared cap, no deletes. A demo return is marked as such
// everywhere it is shown — it is never a real return.
import type {
  ReturnDoc,
  ReturnLineItem,
  SaleWithLines,
} from '@/lib/returns-api';
import { DEMO } from '@/lib/demo-data';

export type DemoResult =
  | { ok: true; doc: ReturnDoc }
  | { ok: false; error: string };

/** The demo bill: INV-1001, 1 × Colgate at ₹99, paid by UPI. */
export const DEMO_SALE: SaleWithLines = {
  sale: {
    id: 'demo-sale-inv-1001',
    invoiceNumber: DEMO.invoice.number,
    storeId: 'demo-store-main-road',
    tillId: 'demo-till-1',
    daySessionId: null,
    customerId: null,
    status: 'COMPLETED',
    subtotal: 99,
    discountTotal: 0,
    taxTotal: 0,
    grandTotal: 99,
    offlineCreated: false,
    syncedAt: null,
    idempotencyKey: 'demo-key-1',
    createdAt: '2026-12-04T10:00:00.000Z',
    updatedAt: '2026-12-04T10:00:00.000Z',
    version: 1,
  },
  lines: [
    {
      id: 'demo-sale-line-1',
      saleId: 'demo-sale-inv-1001',
      skuId: 'demo-sku-colgate',
      qty: 1,
      unitPrice: 99,
      discount: 0,
      taxRate: 0,
      taxAmount: 0,
      lineTotal: 99,
      batchId: null,
      createdAt: '2026-12-04T10:00:00.000Z',
      updatedAt: '2026-12-04T10:00:00.000Z',
      version: 1,
    },
  ],
  payments: [
    {
      id: 'demo-payment-1',
      saleId: 'demo-sale-inv-1001',
      method: 'UPI',
      amount: 99,
      reference: null,
      status: 'CAPTURED',
      createdAt: '2026-12-04T10:00:00.000Z',
      updatedAt: '2026-12-04T10:00:00.000Z',
      version: 1,
    },
  ],
  skuNames: { 'demo-sku-colgate': 'Colgate' },
};

/** The customer on the demo bill. */
export const DEMO_SALE_CUSTOMER = DEMO.customer.name;

/** SKUs the demo exchange can offer — names only, from the demo figures. */
export const DEMO_EXCHANGE_SKUS = [
  { id: 'demo-sku-colgate', name: 'Colgate' },
  { id: 'demo-sku-toor-dal', name: 'Toor Dal' },
  { id: 'demo-sku-amul-milk', name: 'Amul Milk' },
] as const;

/** Demo prices for the exchange picker — the established demo figures. */
export const DEMO_SKU_PRICES: Record<string, number> = {
  'demo-sku-colgate': 99,
  'demo-sku-toor-dal': 165,
  'demo-sku-amul-milk': 66,
};

let demoCounter = 0;
function demoId(prefix: string): string {
  demoCounter += 1;
  return `demo-${prefix}-${demoCounter}`;
}

function nowIso(): string {
  return new Date().toISOString();
}

/** The store's day in Asia/Kolkata, YYYY-MM-DD. */
function todayDate(): string {
  return new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Asia/Kolkata',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).format(new Date());
}

function fail(error: string): { ok: false; error: string } {
  return { ok: false, error };
}

function allAccounted(lines: ReturnLineItem[]): boolean {
  return lines.every(
    (l) => l.qtyRestocked + l.qtyDisposed === l.qtyReturned,
  );
}

function somethingRestocked(lines: ReturnLineItem[]): boolean {
  return lines.some((l) => l.qtyRestocked > 0);
}

function outstandingRefund(doc: ReturnDoc): boolean {
  return doc.refunds.some(
    (r) => r.status === 'PENDING' || r.status === 'APPROVED',
  );
}

function hasInspection(doc: ReturnDoc, result: string): boolean {
  return doc.inspections.some((i) => i.result === result);
}

/** Create the demo return with its lines in one call (status RECEIVED). */
export function createDemoReturn(
  sale: SaleWithLines,
  reasonCode: string,
  lines: { skuId: string; qtyReturned: number; condition: string }[],
): DemoResult {
  const usable = lines.filter((l) => l.qtyReturned > 0);
  if (usable.length === 0) {
    return fail('Choose at least one item to return, with a quantity above zero.');
  }
  for (const line of usable) {
    const saleLine = sale.lines.find((l) => l.skuId === line.skuId);
    if (!saleLine) return fail('One of the items is not on this bill.');
    if (line.qtyReturned > saleLine.qty) {
      return fail(
        `You cannot return more than was bought — ${sale.skuNames[line.skuId] ?? 'this item'} was ${saleLine.qty} on the bill.`,
      );
    }
  }
  const createdAt = nowIso();
  const doc: ReturnDoc = {
    return: {
      id: 'demo-return-1',
      returnNumber: 'RET-DEMO-1001',
      sourceType: 'POS_SALE',
      sourceId: sale.sale.id,
      storeId: sale.sale.storeId,
      customerId: sale.sale.customerId,
      status: 'RECEIVED',
      reasonCode,
      returnDate: todayDate(),
      idempotencyKey: 'demo-key-return-1',
      createdAt,
      updatedAt: createdAt,
      version: 1,
    },
    lines: usable.map((l) => ({
      id: demoId('rline'),
      returnId: 'demo-return-1',
      skuId: l.skuId,
      qtyReturned: l.qtyReturned,
      qtyRestocked: 0,
      qtyDisposed: 0,
      condition: l.condition,
      createdAt,
      updatedAt: createdAt,
      version: 1,
    })),
    inspections: [],
    refunds: [],
    exchanges: [],
  };
  return { ok: true, doc };
}

/** One line of a return being created — the same shape the API takes. */
export type NewReturnLine = {
  skuId: string;
  qtyReturned: number;
  condition: string;
};

/** Create the demo return with its lines in one call, mirroring the API. */
export function demoCreateReturn(
  sale: SaleWithLines,
  input: { reasonCode: string; lines: NewReturnLine[] },
): DemoResult {
  const now = nowIso();
  const returnId = `demo-return-${now}`;
  return {
    ok: true,
    doc: {
      return: {
        id: returnId,
        returnNumber: 'RET-DEMO-1001',
        sourceType: 'POS_SALE',
        sourceId: sale.sale.id,
        storeId: sale.sale.storeId,
        customerId: sale.sale.customerId,
        status: 'RECEIVED',
        reasonCode: input.reasonCode,
        returnDate: todayDate(),
        idempotencyKey: `demo-${returnId}`,
        createdAt: now,
        updatedAt: now,
        version: 1,
      },
      lines: input.lines.map((line) => ({
        id: `demo-line-${line.skuId}-${now}`,
        returnId,
        skuId: line.skuId,
        qtyReturned: line.qtyReturned,
        condition: line.condition,
        qtyRestocked: 0,
        qtyDisposed: 0,
        createdAt: now,
        updatedAt: now,
        version: 1,
      })),
      inspections: [],
      refunds: [],
      exchanges: [],
    },
  };
}

/** Add a line while the demo return is RECEIVED. */
export function demoAddLine(
  doc: ReturnDoc,
  sale: SaleWithLines,
  line: { skuId: string; qtyReturned: number; condition: string },
): DemoResult {
  if (doc.return.status !== 'RECEIVED') {
    return fail('Lines can only be added while the return is still received.');
  }
  if (line.qtyReturned <= 0) {
    return fail('The quantity to return must be above zero.');
  }
  const saleLine = sale.lines.find((l) => l.skuId === line.skuId);
  if (!saleLine) return fail('That item is not on this bill.');
  const already = doc.lines
    .filter((l) => l.skuId === line.skuId)
    .reduce((sum, l) => sum + l.qtyReturned, 0);
  if (already + line.qtyReturned > saleLine.qty) {
    return fail('You cannot return more of this item than was bought.');
  }
  const createdAt = nowIso();
  return {
    ok: true,
    doc: {
      ...doc,
      lines: [
        ...doc.lines,
        {
          id: demoId('rline'),
          returnId: doc.return.id,
          skuId: line.skuId,
          qtyReturned: line.qtyReturned,
          qtyRestocked: 0,
          qtyDisposed: 0,
          condition: line.condition,
          createdAt,
          updatedAt: createdAt,
          version: 1,
        },
      ],
    },
  };
}

/** Remove a line while the demo return is RECEIVED (never the last line). */
export function demoRemoveLine(doc: ReturnDoc, lineId: string): DemoResult {
  if (doc.return.status !== 'RECEIVED') {
    return fail('Lines can only be removed while the return is still received.');
  }
  if (doc.lines.length <= 1) {
    return fail('A return needs at least one line — remove the whole return instead.');
  }
  return {
    ok: true,
    doc: { ...doc, lines: doc.lines.filter((l) => l.id !== lineId) },
  };
}

/** RECEIVED → UNDER_INSPECTION. */
export function demoStartInspection(doc: ReturnDoc): DemoResult {
  if (doc.return.status !== 'RECEIVED') {
    return fail('Inspection has already started on this return.');
  }
  return {
    ok: true,
    doc: {
      ...doc,
      return: { ...doc.return, status: 'UNDER_INSPECTION', updatedAt: nowIso() },
    },
  };
}

/** Account one line: condition + how much goes back / is written off. */
export function demoUpdateLine(
  doc: ReturnDoc,
  lineId: string,
  input: { condition: string; qtyRestocked: number; qtyDisposed: number },
): DemoResult {
  if (doc.return.status !== 'UNDER_INSPECTION') {
    return fail('Lines can only be accounted for while the return is being inspected.');
  }
  const line = doc.lines.find((l) => l.id === lineId);
  if (!line) return fail('That line is not on this return.');
  if (input.qtyRestocked + input.qtyDisposed > line.qtyReturned) {
    return fail('Restocked plus disposed cannot be more than was returned.');
  }
  return {
    ok: true,
    doc: {
      ...doc,
      lines: doc.lines.map((l) =>
        l.id === lineId
          ? {
              ...l,
              condition: input.condition,
              qtyRestocked: input.qtyRestocked,
              qtyDisposed: input.qtyDisposed,
              updatedAt: nowIso(),
            }
          : l,
      ),
    },
  };
}

/** Record the inspection decision (RESTOCK / REFURBISH / DISPOSE). */
export function demoRecordInspection(
  doc: ReturnDoc,
  input: { result: string; remarks: string | null },
): DemoResult {
  if (doc.return.status !== 'UNDER_INSPECTION') {
    return fail('Start the inspection first.');
  }
  if (!['RESTOCK', 'REFURBISH', 'DISPOSE'].includes(input.result)) {
    return fail('The inspection must say restock, refurbish or dispose.');
  }
  const createdAt = nowIso();
  return {
    ok: true,
    doc: {
      ...doc,
      inspections: [
        ...doc.inspections,
        {
          id: demoId('inspection'),
          returnId: doc.return.id,
          inspector: 'demo-user',
          result: input.result,
          remarks: input.remarks,
          createdAt,
          updatedAt: createdAt,
          version: 1,
        },
      ],
    },
  };
}

/** UNDER_INSPECTION → RESTOCKED (needs a RESTOCK inspection, full accounting, something restocked). */
export function demoMarkRestocked(doc: ReturnDoc): DemoResult {
  if (doc.return.status !== 'UNDER_INSPECTION') {
    return fail('Only a return being inspected can be restocked.');
  }
  if (!hasInspection(doc, 'RESTOCK')) {
    return fail('No restock without inspection — record a RESTOCK inspection first.');
  }
  if (!allAccounted(doc.lines)) {
    return fail('Every line must be fully accounted for first — restocked plus disposed must equal returned.');
  }
  if (!somethingRestocked(doc.lines)) {
    return fail('Nothing was marked to go back on the shelf.');
  }
  if (outstandingRefund(doc)) {
    return fail('A refund is still open on this return — finish or fail it first.');
  }
  return {
    ok: true,
    doc: {
      ...doc,
      return: { ...doc.return, status: 'RESTOCKED', updatedAt: nowIso() },
    },
  };
}

/** UNDER_INSPECTION → DISPOSED (needs a DISPOSE inspection, full accounting, nothing restocked). */
export function demoMarkDisposed(doc: ReturnDoc): DemoResult {
  if (doc.return.status !== 'UNDER_INSPECTION') {
    return fail('Only a return being inspected can be disposed of.');
  }
  if (!hasInspection(doc, 'DISPOSE')) {
    return fail('Record a DISPOSE inspection first.');
  }
  if (!allAccounted(doc.lines)) {
    return fail('Every line must be fully accounted for first — restocked plus disposed must equal returned.');
  }
  if (somethingRestocked(doc.lines)) {
    return fail('Something was marked to go back on the shelf — a disposal cannot restock anything.');
  }
  if (outstandingRefund(doc)) {
    return fail('A refund is still open on this return — finish or fail it first.');
  }
  return {
    ok: true,
    doc: {
      ...doc,
      return: { ...doc.return, status: 'DISPOSED', updatedAt: nowIso() },
    },
  };
}

/** Create a PENDING refund. The cap is the caller-declared returned value, cumulative across non-FAILED refunds. */
export function demoCreateRefund(
  doc: ReturnDoc,
  input: { amount: number; method: string; returnedValue: number },
): DemoResult {
  if (doc.return.status !== 'UNDER_INSPECTION') {
    return fail('Refunds are made while the return is being inspected.');
  }
  if (doc.inspections.length === 0) {
    return fail('Record an inspection first — a refund needs the goods to have been looked at.');
  }
  if (input.amount <= 0) {
    return fail('The refund amount must be above zero.');
  }
  if (input.amount > input.returnedValue) {
    return fail('The refund cannot be more than the value of the goods coming back.');
  }
  const already = doc.refunds
    .filter((r) => r.status !== 'FAILED')
    .reduce((sum, r) => sum + r.amount, 0);
  if (already + input.amount > input.returnedValue) {
    return fail('That would take refunds on this return past the declared value.');
  }
  const createdAt = nowIso();
  return {
    ok: true,
    doc: {
      ...doc,
      refunds: [
        ...doc.refunds,
        {
          id: demoId('refund'),
          returnId: doc.return.id,
          amount: input.amount,
          method: input.method,
          status: 'PENDING',
          processedAt: null,
          createdAt,
          updatedAt: createdAt,
          version: 1,
        },
      ],
    },
  };
}

/** PENDING → APPROVED. */
export function demoApproveRefund(doc: ReturnDoc, refundId: string): DemoResult {
  const refund = doc.refunds.find((r) => r.id === refundId);
  if (!refund) return fail('That refund is not on this return.');
  if (refund.status !== 'PENDING') {
    return fail('Only a pending refund can be approved.');
  }
  return {
    ok: true,
    doc: {
      ...doc,
      refunds: doc.refunds.map((r) =>
        r.id === refundId ? { ...r, status: 'APPROVED', updatedAt: nowIso() } : r,
      ),
    },
  };
}

/** APPROVED → PROCESSED. Processing is what marks the return REFUNDED. */
export function demoProcessRefund(doc: ReturnDoc, refundId: string): DemoResult {
  const refund = doc.refunds.find((r) => r.id === refundId);
  if (!refund) return fail('That refund is not on this return.');
  if (refund.status !== 'APPROVED') {
    return fail('A refund must be approved before it can be processed — approval is the fraud check.');
  }
  const processedAt = nowIso();
  return {
    ok: true,
    doc: {
      ...doc,
      return: { ...doc.return, status: 'REFUNDED', updatedAt: processedAt },
      refunds: doc.refunds.map((r) =>
        r.id === refundId
          ? { ...r, status: 'PROCESSED', processedAt, updatedAt: processedAt }
          : r,
      ),
    },
  };
}

/** PENDING/APPROVED → FAILED. A failed refund frees its amount and frees the return. */
export function demoFailRefund(doc: ReturnDoc, refundId: string): DemoResult {
  const refund = doc.refunds.find((r) => r.id === refundId);
  if (!refund) return fail('That refund is not on this return.');
  if (refund.status !== 'PENDING' && refund.status !== 'APPROVED') {
    return fail('Only a pending or approved refund can be marked failed.');
  }
  return {
    ok: true,
    doc: {
      ...doc,
      refunds: doc.refunds.map((r) =>
        r.id === refundId ? { ...r, status: 'FAILED', updatedAt: nowIso() } : r,
      ),
    },
  };
}

/** Record the replacement — this marks the return EXCHANGED. */
export function demoCreateExchange(
  doc: ReturnDoc,
  input: { newSkuId: string; qty: number; priceDifference: number },
): DemoResult {
  if (doc.return.status !== 'UNDER_INSPECTION') {
    return fail('Exchanges are made while the return is being inspected.');
  }
  if (doc.inspections.length === 0) {
    return fail('Record an inspection first — an exchange needs the goods to have been looked at.');
  }
  if (input.qty <= 0) {
    return fail('The replacement quantity must be above zero.');
  }
  const createdAt = nowIso();
  return {
    ok: true,
    doc: {
      ...doc,
      return: { ...doc.return, status: 'EXCHANGED', updatedAt: createdAt },
      exchanges: [
        ...doc.exchanges,
        {
          id: demoId('exchange'),
          returnId: doc.return.id,
          newSkuId: input.newSkuId,
          qty: input.qty,
          priceDifference: input.priceDifference,
          createdAt,
          updatedAt: createdAt,
          version: 1,
        },
      ],
    },
  };
}

/** RESTOCKED / EXCHANGED / REFUNDED / DISPOSED → CLOSED. */
export function demoCloseReturn(doc: ReturnDoc): DemoResult {
  if (
    !['RESTOCKED', 'EXCHANGED', 'REFUNDED', 'DISPOSED'].includes(
      doc.return.status,
    )
  ) {
    return fail('A return can only be closed after its one outcome is done.');
  }
  return {
    ok: true,
    doc: {
      ...doc,
      return: { ...doc.return, status: 'CLOSED', updatedAt: nowIso() },
    },
  };
}
