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
