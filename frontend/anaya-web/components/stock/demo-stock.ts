// In-memory demo backend for the stock screens (Receive stock + Check
// stock). Module-level state, resets on server restart — the same pattern
// as the till's demo-store.ts. Demo mode only: when the gateway is
// unreachable the pages run the whole flow against these figures.
//
// Figures are the established ones only (lib/demo-data.ts + the clean
// journey day pages): PO-2001 ₹1,780 from Anaya Wholesale; Colgate
// physical 28 (ATP 18 = 28−5−3−2), Toor Dal 6 (low), Amul Milk 41.
// The demo GRN in the journey counted Colgate 20, Toor Dal 10, Amul Milk
// 12 — those are the demo PO's ordered quantities. Unit costs are not
// established per line, so demo lines carry none in the UI (only the PO
// total ₹1,780 is shown).
import type {
  GoodsReceipt,
  GoodsReceiptLine,
  PurchaseOrder,
  PurchaseOrderLine,
} from '@/lib/procurement-api';
import type { StockBalance } from '@/lib/api';
import type { LedgerEntry } from '@/lib/inventory-api';

export const DEMO_SKU_COLGATE = '30000000-0000-4000-8000-000000000001';
export const DEMO_SKU_TOOR_DAL = '30000000-0000-4000-8000-000000000002';
export const DEMO_SKU_AMUL_MILK = '30000000-0000-4000-8000-000000000003';

export const DEMO_SKU_NAMES: Record<string, { name: string; code: string }> =
  {
    [DEMO_SKU_COLGATE]: { name: 'Colgate', code: 'COLGATE-100G' },
    [DEMO_SKU_TOOR_DAL]: { name: 'Toor Dal', code: 'TOOR-DAL-1KG' },
    [DEMO_SKU_AMUL_MILK]: { name: 'Amul Milk', code: 'AMUL-MILK-1L' },
  };

export function demoSkuName(skuId: string): string | null {
  return DEMO_SKU_NAMES[skuId]?.name ?? null;
}

const DEMO_PO_ID = '30000000-0000-4000-8000-000000000101';
const DEMO_SUPPLIER_ID = '30000000-0000-4000-8000-000000000201';

export const DEMO_SUPPLIERS: { id: string; name: string }[] = [
  { id: DEMO_SUPPLIER_ID, name: 'Anaya Wholesale' },
];

/** Base balances: the check-stock journey figures. */
const BASE_BALANCES: {
  skuId: string;
  physical: number;
  reserved: number;
  allocated: number;
  quarantined: number;
}[] = [
  {
    skuId: DEMO_SKU_COLGATE,
    physical: 28,
    reserved: 5,
    allocated: 3,
    quarantined: 2,
  },
  { skuId: DEMO_SKU_TOOR_DAL, physical: 6, reserved: 0, allocated: 0, quarantined: 0 },
  { skuId: DEMO_SKU_AMUL_MILK, physical: 41, reserved: 0, allocated: 0, quarantined: 0 },
];

/** PO lines: ordered quantities from the journey's receive example. */
const DEMO_PO_LINES: {
  id: string;
  skuId: string;
  qtyOrdered: number;
}[] = [
  {
    id: '30000000-0000-4000-8000-000000000301',
    skuId: DEMO_SKU_COLGATE,
    qtyOrdered: 20,
  },
  {
    id: '30000000-0000-4000-8000-000000000302',
    skuId: DEMO_SKU_TOOR_DAL,
    qtyOrdered: 10,
  },
  {
    id: '30000000-0000-4000-8000-000000000303',
    skuId: DEMO_SKU_AMUL_MILK,
    qtyOrdered: 12,
  },
];

// Mutable demo state — what a posted demo GRN changes.
const receivedByPoLine = new Map<string, number>();
const physicalDeltaBySku = new Map<string, number>();
const demoGrns = new Map<string, GoodsReceipt>();
const demoLedgerExtra: LedgerEntry[] = [];
let demoGrnCounter = 0;

function nowIso(): string {
  return new Date().toISOString();
}

function buildDemoPo(storeId: string): PurchaseOrder {
  const lines: PurchaseOrderLine[] = DEMO_PO_LINES.map((l) => ({
    id: l.id,
    poId: DEMO_PO_ID,
    skuId: l.skuId,
    uomId: null,
    qtyOrdered: l.qtyOrdered,
    qtyReceived: receivedByPoLine.get(l.id) ?? 0,
    // Unit costs are not established per line in demo — the PO total
    // (₹1,780) is the only established money figure.
    unitCost: 0,
    lineTotal: 0,
    createdAt: '2026-12-04T08:00:00Z',
  }));
  return {
    id: DEMO_PO_ID,
    poNumber: 'PO-2001',
    supplierId: DEMO_SUPPLIER_ID,
    storeId,
    status: 'SENT',
    orderDate: '2026-12-04',
    expectedDate: '2026-12-11',
    totalAmount: 1780,
    approvedBy: null,
    idempotencyKey: null,
    lines,
    createdAt: '2026-12-04T08:00:00Z',
    updatedAt: '2026-12-04T08:00:00Z',
    version: 1,
  };
}

/** The demo open purchase order(s) — PO-2001, still SENT. */
export function getDemoOpenPOs(storeId: string): PurchaseOrder[] {
  return [buildDemoPo(storeId)];
}

export function getDemoPO(storeId: string, id: string): PurchaseOrder | null {
  if (id !== DEMO_PO_ID) return null;
  return buildDemoPo(storeId);
}

export function getDemoBalances(storeId: string): StockBalance[] {
  return BASE_BALANCES.map((b) => {
    const physical = b.physical + (physicalDeltaBySku.get(b.skuId) ?? 0);
    return {
      id: `demo-balance-${b.skuId}`,
      skuId: b.skuId,
      storeId,
      physicalQty: physical,
      reservedQty: b.reserved,
      allocatedQty: b.allocated,
      quarantinedQty: b.quarantined,
      availableQty: physical - b.reserved - b.allocated - b.quarantined,
      updatedAt: nowIso(),
    };
  });
}

function baseLedger(storeId: string, skuId: string): LedgerEntry[] {
  if (skuId !== DEMO_SKU_COLGATE) return [];
  return [
    {
      id: 'demo-ledger-colgate-1',
      skuId,
      storeId,
      documentType: 'GRN',
      documentId: '30000000-0000-4000-8000-000000000401',
      documentNumber: 'GRN-1001',
      movementType: 'IN',
      qty: 28,
      uomId: null,
      batchId: null,
      idempotencyKey: null,
      createdAt: '2026-12-04T09:00:00Z',
    },
  ];
}

/** Demo ledger rows for one SKU, most recent first. */
export function getDemoLedger(storeId: string, skuId: string): LedgerEntry[] {
  const rows = [
    ...demoLedgerExtra.filter((e) => e.storeId === storeId && e.skuId === skuId),
    ...baseLedger(storeId, skuId),
  ];
  return rows.sort((a, b) => (a.createdAt < b.createdAt ? 1 : -1));
}

export function getDemoGrn(id: string): GoodsReceipt | null {
  return demoGrns.get(id) ?? null;
}

export type DemoGrnLineInput = {
  poLineId: string;
  skuId: string;
  qtyReceived: number;
  qtyAccepted: number;
  batchId: string | null;
};

export function demoCreateGrn(
  storeId: string,
  input: {
    grnNumber: string;
    poId: string;
    receivedDate: string;
    lines: DemoGrnLineInput[];
  },
): GoodsReceipt {
  demoGrnCounter += 1;
  const id = `demo-grn-${demoGrnCounter}`;
  const lines: GoodsReceiptLine[] = input.lines.map((l, i) => ({
    id: `${id}-line-${i + 1}`,
    grnId: id,
    poLineId: l.poLineId,
    skuId: l.skuId,
    qtyReceived: l.qtyReceived,
    qtyAccepted: l.qtyAccepted,
    qtyRejected: l.qtyReceived - l.qtyAccepted,
    batchId: l.batchId,
    qcStatus: 'QC_PENDING',
    createdAt: nowIso(),
  }));
  const grn: GoodsReceipt = {
    id,
    grnNumber: input.grnNumber,
    poId: input.poId,
    storeId,
    receivedDate: input.receivedDate,
    status: 'DRAFT',
    idempotencyKey: null,
    lines,
    createdAt: nowIso(),
    updatedAt: nowIso(),
    version: 1,
  };
  demoGrns.set(id, grn);
  return grn;
}

export function demoSubmitForQc(id: string): GoodsReceipt | null {
  const grn = demoGrns.get(id);
  if (!grn || grn.status !== 'DRAFT') return null;
  const next: GoodsReceipt = { ...grn, status: 'QC_PENDING' };
  demoGrns.set(id, next);
  return next;
}

export function demoRecordQc(
  id: string,
  lineId: string,
  passed: boolean,
): GoodsReceipt | null {
  const grn = demoGrns.get(id);
  if (!grn || grn.status !== 'QC_PENDING') return null;
  const lines = grn.lines.map((l) => {
    if (l.id !== lineId || l.qcStatus !== 'QC_PENDING') return l;
    // A failed line rejects everything received on it — it goes back to
    // the supplier, not into stock. Same rule as the backend.
    return passed
      ? { ...l, qcStatus: 'QC_PASS' }
      : {
          ...l,
          qcStatus: 'QC_FAIL',
          qtyAccepted: 0,
          qtyRejected: l.qtyReceived,
        };
  });
  const next: GoodsReceipt = { ...grn, lines };
  demoGrns.set(id, next);
  return next;
}

export function demoPostGrn(id: string): GoodsReceipt | null {
  const grn = demoGrns.get(id);
  if (!grn || grn.status !== 'QC_PENDING') return null;
  if (grn.lines.some((l) => l.qcStatus === 'QC_PENDING')) return null;
  const next: GoodsReceipt = { ...grn, status: 'POSTED' };
  demoGrns.set(id, next);
  // Posting moves the stock: accepted quantities go up, the PO's received
  // quantities move, and a ledger IN row is written per accepted line.
  for (const line of grn.lines) {
    if (line.qtyAccepted <= 0) continue;
    receivedByPoLine.set(
      line.poLineId,
      (receivedByPoLine.get(line.poLineId) ?? 0) + line.qtyAccepted,
    );
    physicalDeltaBySku.set(
      line.skuId,
      (physicalDeltaBySku.get(line.skuId) ?? 0) + line.qtyAccepted,
    );
    demoLedgerExtra.push({
      id: `demo-ledger-${id}-${line.id}`,
      skuId: line.skuId,
      storeId: grn.storeId,
      documentType: 'GRN',
      documentId: id,
      documentNumber: grn.grnNumber,
      movementType: 'IN',
      qty: line.qtyAccepted,
      uomId: null,
      batchId: line.batchId,
      idempotencyKey: null,
      createdAt: nowIso(),
    });
  }
  return next;
}
