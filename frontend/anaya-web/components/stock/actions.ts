// Server Actions for the stock screens (Receive stock + Check stock).
// 'use server' — the token never reaches the browser. Every action
// returns { ok, grn, error } with a plain-language error; the client
// keeps the returned GRN in state and the path is revalidated so the PO
// list progress refreshes behind it.
'use server';

import { revalidatePath } from 'next/cache';

import {
  createGoodsReceipt,
  getGoodsReceipt,
  postGoodsReceipt,
  recordGoodsReceiptQc,
  submitGoodsReceiptForQc,
  type CreateGrnLineInput,
  type GoodsReceipt,
} from '@/lib/procurement-api';
import {
  demoCreateGrn,
  demoPostGrn,
  demoRecordQc,
  demoSubmitForQc,
  getDemoGrn,
} from './demo-stock';

export type StockMode = 'live' | 'demo';

export type GrnActionResult = {
  ok: boolean;
  grn: GoodsReceipt | null;
  error?: string;
};

export type CreateGrnFormInput = {
  grnNumber: string;
  poId: string;
  storeId: string;
  receivedDate: string;
  lines: CreateGrnLineInput[];
};

function validateLines(lines: CreateGrnLineInput[]): string | null {
  if (lines.length === 0) return 'Add at least one line to receive.';
  let anyReceived = false;
  for (const line of lines) {
    if (line.qtyReceived < 0 || line.qtyAccepted < 0) {
      return 'Quantities cannot be below zero.';
    }
    if (line.qtyAccepted > line.qtyReceived) {
      return 'Accepted cannot be more than received on any line.';
    }
    if (line.qtyReceived > 0) anyReceived = true;
  }
  if (!anyReceived) return 'Receive at least one item — every line is zero.';
  return null;
}

/**
 * Create the GRN (DRAFT) and send it for checking (QC_PENDING) in one
 * step — the counting happens in the form, so sending it for checking is
 * the sign-off. The idempotency key is the GRN number, so retrying the
 * same GRN returns the original instead of creating a second.
 */
export async function createGrnAction(
  mode: StockMode,
  input: CreateGrnFormInput,
): Promise<GrnActionResult> {
  const grnNumber = input.grnNumber.trim();
  if (!grnNumber) return { ok: false, grn: null, error: 'Give the receipt a number.' };
  const lineError = validateLines(input.lines);
  if (lineError) return { ok: false, grn: null, error: lineError };

  if (mode === 'demo') {
    const grn = demoCreateGrn(input.storeId, {
      grnNumber,
      poId: input.poId,
      receivedDate: input.receivedDate,
      lines: input.lines,
    });
    const submitted = demoSubmitForQc(grn.id);
    revalidatePath('/app/stock/receive');
    return { ok: true, grn: submitted ?? grn };
  }

  const created = await createGoodsReceipt({
    grnNumber,
    poId: input.poId,
    storeId: input.storeId,
    receivedDate: input.receivedDate,
    idempotencyKey: `grn-${grnNumber}`,
    lines: input.lines,
  });
  if (!created.ok || created.data === null) {
    return { ok: false, grn: null, error: created.error };
  }
  let grn = created.data;
  if (grn.status === 'DRAFT') {
    const submitted = await submitGoodsReceiptForQc(grn.id);
    if (!submitted.ok) {
      // The GRN exists but could not be sent for checking — hand it back
      // so the screen can offer the retry instead of losing the receipt.
      return { ok: false, grn, error: submitted.error };
    }
    grn = submitted.data ?? grn;
  }
  const fresh = await getGoodsReceipt(grn.id);
  if (fresh.live && fresh.data !== null) grn = fresh.data;
  revalidatePath('/app/stock/receive');
  return { ok: true, grn };
}

/** Retry sending a DRAFT GRN for checking (QC_PENDING). */
export async function submitForQcAction(
  mode: StockMode,
  grnId: string,
): Promise<GrnActionResult> {
  if (mode === 'demo') {
    const grn = demoSubmitForQc(grnId) ?? getDemoGrn(grnId);
    if (grn === null) return { ok: false, grn: null, error: 'Receipt not found in demo.' };
    revalidatePath('/app/stock/receive');
    return { ok: true, grn };
  }
  const submitted = await submitGoodsReceiptForQc(grnId);
  if (!submitted.ok) {
    return { ok: false, grn: null, error: submitted.error };
  }
  const fresh = await getGoodsReceipt(grnId);
  revalidatePath('/app/stock/receive');
  return {
    ok: true,
    grn: fresh.live && fresh.data !== null ? fresh.data : submitted.data,
  };
}

/** Record QC for one GRN line. A failed line rejects everything on it. */
export async function recordQcAction(
  mode: StockMode,
  grnId: string,
  lineId: string,
  passed: boolean,
): Promise<GrnActionResult> {
  if (mode === 'demo') {
    const grn = demoRecordQc(grnId, lineId, passed);
    if (grn === null) {
      return { ok: false, grn: null, error: 'That line cannot be checked now.' };
    }
    revalidatePath('/app/stock/receive');
    return { ok: true, grn };
  }
  const recorded = await recordGoodsReceiptQc(grnId, lineId, passed);
  if (!recorded.ok) {
    return { ok: false, grn: null, error: recorded.error };
  }
  const fresh = await getGoodsReceipt(grnId);
  revalidatePath('/app/stock/receive');
  return { ok: true, grn: fresh.live && fresh.data !== null ? fresh.data : null };
}

/**
 * Post the GRN (QC_PENDING → POSTED). Posting is what moves the stock:
 * the accepted quantities go into the store and a ledger row is written
 * per line. Every line needs a QC decision first.
 */
export async function postGrnAction(
  mode: StockMode,
  grnId: string,
): Promise<GrnActionResult> {
  if (mode === 'demo') {
    const grn = demoPostGrn(grnId);
    if (grn === null) {
      return {
        ok: false,
        grn: getDemoGrn(grnId),
        error: 'Every line needs a pass or fail before the receipt can be posted.',
      };
    }
    revalidatePath('/app/stock/receive');
    revalidatePath('/app/stock/check');
    return { ok: true, grn };
  }
  const posted = await postGoodsReceipt(grnId);
  if (!posted.ok) {
    return { ok: false, grn: null, error: posted.error };
  }
  const fresh = await getGoodsReceipt(grnId);
  revalidatePath('/app/stock/receive');
  revalidatePath('/app/stock/check');
  return {
    ok: true,
    grn: fresh.live && fresh.data !== null ? fresh.data : posted.data,
  };
}

import {
  approvePurchaseOrder,
  cancelPurchaseOrder,
  closePurchaseOrder,
  createPurchaseOrder,
  createSupplier,
  deactivateSupplier,
  rejectGoodsReceipt,
  submitPurchaseOrder,
  updateSupplier,
  type PurchaseOrder,
  type Supplier,
} from '@/lib/procurement-api';

export type SupplierActionResult = {
  ok: boolean;
  supplier: Supplier | null;
  error?: string;
};

export type PoActionResult = {
  ok: boolean;
  po: PurchaseOrder | null;
  error?: string;
};

/** Create a supplier (live only — write actions never fall back to demo). */
export async function createSupplierAction(input: {
  code: string;
  name: string;
  gstin: string;
  paymentTerms: string;
}): Promise<SupplierActionResult> {
  const code = input.code.trim();
  const name = input.name.trim();
  if (!code || !name) {
    return { ok: false, supplier: null, error: 'Supplier code and name are required.' };
  }
  const created = await createSupplier({
    code,
    name,
    gstin: input.gstin.trim() || null,
    contactJson: null,
    paymentTerms: input.paymentTerms.trim() || null,
  });
  if (!created.ok || created.data === null) {
    return { ok: false, supplier: null, error: created.error };
  }
  revalidatePath('/app/stock/receive');
  return { ok: true, supplier: created.data };
}

/** Create a DRAFT purchase order (live only). */
export async function createPurchaseOrderAction(input: {
  poNumber: string;
  supplierId: string;
  storeId: string;
  orderDate: string;
  expectedDate: string;
  lines: { skuId: string; uomId: string | null; qtyOrdered: number; unitCost: number }[];
}): Promise<PoActionResult> {
  const poNumber = input.poNumber.trim();
  if (!poNumber) return { ok: false, po: null, error: 'Give the order a number.' };
  if (!input.supplierId) return { ok: false, po: null, error: 'Choose a supplier.' };
  if (!input.storeId) return { ok: false, po: null, error: 'Choose a store.' };
  const lines = input.lines.filter((l) => l.skuId && l.qtyOrdered > 0);
  if (lines.length === 0) {
    return { ok: false, po: null, error: 'Add at least one line with quantity above zero.' };
  }
  if (lines.some((l) => l.unitCost < 0)) {
    return { ok: false, po: null, error: 'Unit cost cannot be below zero.' };
  }
  const created = await createPurchaseOrder({
    poNumber,
    supplierId: input.supplierId,
    storeId: input.storeId,
    orderDate: input.orderDate,
    expectedDate: input.expectedDate || null,
    idempotencyKey: `po-${poNumber}`,
    lines,
  });
  if (!created.ok || created.data === null) {
    return { ok: false, po: null, error: created.error };
  }
  revalidatePath('/app/stock/receive');
  return { ok: true, po: created.data };
}

/** Approve then submit a DRAFT PO in one step (approve-then-submit lifecycle). */
export async function approveSubmitPoAction(poId: string): Promise<PoActionResult> {
  const approved = await approvePurchaseOrder(poId);
  if (!approved.ok) return { ok: false, po: null, error: approved.error };
  const submitted = await submitPurchaseOrder(poId);
  if (!submitted.ok || submitted.data === null) {
    return { ok: false, po: approved.data, error: submitted.error };
  }
  revalidatePath('/app/stock/receive');
  return { ok: true, po: submitted.data };
}

/** Cancel a DRAFT/SENT PO (e.g. a ₹0 mistake). Never a hard delete; backend refuses once received. */
export async function cancelPoAction(poId: string): Promise<PoActionResult> {
  const cancelled = await cancelPurchaseOrder(poId);
  if (!cancelled.ok || cancelled.data === null) {
    return { ok: false, po: null, error: cancelled.error };
  }
  revalidatePath('/app/stock/receive');
  return { ok: true, po: cancelled.data };
}

/** Edit a supplier (live only). Code is immutable in the backend DTO. */
export async function updateSupplierAction(id: string, input: {
  name: string; gstin: string; paymentTerms: string; contactJson?: string | null;
}): Promise<SupplierActionResult> {
  if (!input.name.trim()) return { ok: false, supplier: null, error: 'Supplier name is required.' };
  const updated = await updateSupplier(id, {
    name: input.name.trim(),
    gstin: input.gstin.trim() || null,
    contactJson: input.contactJson ?? null,
    paymentTerms: input.paymentTerms.trim() || null,
  });
  if (!updated.ok || updated.data === null) return { ok: false, supplier: null, error: updated.error };
  revalidatePath('/app/stock/receive');
  return { ok: true, supplier: updated.data };
}

/** Deactivate a supplier — it leaves the PO dropdown (ACTIVE-only). */
export async function deactivateSupplierAction(id: string): Promise<SupplierActionResult> {
  const r = await deactivateSupplier(id);
  if (!r.ok || r.data === null) return { ok: false, supplier: null, error: r.error };
  revalidatePath('/app/stock/receive');
  return { ok: true, supplier: r.data };
}

/** Reject a DRAFT/QC_PENDING GRN (whole receipt refused; no stock moves). */
export async function rejectGrnAction(mode: StockMode, grnId: string): Promise<GrnActionResult> {
  if (mode === 'demo') return { ok: false, grn: null, error: 'Rejecting a receipt is live-only in demo.' };
  const r = await rejectGoodsReceipt(grnId);
  if (!r.ok || r.data === null) return { ok: false, grn: null, error: r.error };
  revalidatePath('/app/stock/receive');
  return { ok: true, grn: r.data };
}

/** Close a RECEIVED PO (backend refuses any other status). */
export async function closePoAction(poId: string): Promise<PoActionResult> {
  const r = await closePurchaseOrder(poId);
  if (!r.ok || r.data === null) return { ok: false, po: null, error: r.error };
  revalidatePath('/app/stock/receive');
  return { ok: true, po: r.data };
}
