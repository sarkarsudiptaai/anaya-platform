// Server Actions for Handle a return. Every mutation runs here, on the
// server, so the platform JWT never reaches the browser — the client only
// ever sees plain results. Each action re-reads the return afterwards and
// returns the whole document, so the screen re-renders from one source.
// Errors are plain sentences, never stack traces or status dumps.
'use server';

import { getSkus, todayPeriod } from '@/lib/api';
import { getEffectivePrice } from '@/lib/pos-api';
import {
  addReturnLine,
  approveRefund,
  cancelReturn,
  closeReturn,
  createExchange,
  createRefund,
  createReturn,
  currentUserId,
  failRefund,
  fetchReturnDoc,
  findSaleByInvoice,
  getSaleById,
  getSaleLines,
  markDisposed,
  markRestocked,
  processRefund,
  recordInspection,
  removeReturnLine,
  startInspection,
  updateReturnLine,
  type ReturnDoc,
  type SaleWithLines,
} from '@/lib/returns-api';
import { DEMO_SALE } from './demo-return';

export type ActionResult = {
  ok: boolean;
  error?: string;
  /** The whole return document, refreshed after a successful step. */
  doc?: ReturnDoc;
  /** The bill found by a lookup. */
  sale?: SaleWithLines;
  /** True when the bill came from the demo fixture, not the services. */
  demo?: boolean;
  /** SKU matches for the exchange picker. */
  skus?: { id: string; name: string; skuCode: string }[];
};

function errorForStatus(status: number): string {
  if (status === 0) {
    return 'Could not reach the Anaya services. Check the Gateway is running and try again.';
  }
  if (status === 400) {
    return 'The services refused that step — the return is in the wrong state, or an amount is over the limit.';
  }
  if (status === 401) {
    return 'Your sign-in has run out — log in again and retry.';
  }
  if (status === 403) {
    return 'Your role cannot do this step — ask the shop owner.';
  }
  if (status === 404) {
    return 'That return (or bill) no longer exists on the services.';
  }
  if (status === 409) {
    return 'A return with that number already exists — try again.';
  }
  return 'The services answered with an error — try again.';
}

function fail(error: string): ActionResult {
  return { ok: false, error };
}

async function refreshedDoc(returnId: string): Promise<ActionResult> {
  const doc = await fetchReturnDoc(returnId);
  if (!doc) {
    return fail(
      'The step went through, but the return could not be read back — open it again from the bill.',
    );
  }
  return { ok: true, doc };
}

/** Step 1 — find the original bill by invoice number. */
export async function lookupBillAction(
  invoiceNumber: string,
): Promise<ActionResult> {
  const trimmed = invoiceNumber.trim();
  if (!trimmed) return fail('Type the bill number first.');
  const result = await findSaleByInvoice(trimmed);
  if (!result.live && result.status === 0) {
    // Backend unreachable: the demo bill is the only one available.
    if (trimmed.toUpperCase() === DEMO_SALE.sale.invoiceNumber) {
      return { ok: true, sale: DEMO_SALE, demo: true };
    }
    return fail(
      'The services cannot be reached, so only the demo bill INV-1001 is available right now.',
    );
  }
  if (!result.live) return fail(errorForStatus(result.status));
  if (!result.data) {
    return fail(`No bill ${trimmed} was found. Check the number and try again.`);
  }
  return { ok: true, sale: result.data, demo: false };
}

/** Step 2 — receive the return with its lines, in one call. */
export async function createReturnAction(input: {
  saleId: string;
  reasonCode: string;
  lines: { skuId: string; qtyReturned: number; condition: string }[];
}): Promise<ActionResult> {
  const wanted = input.lines.filter((l) => l.qtyReturned > 0);
  if (wanted.length === 0) {
    return fail('Choose at least one item to return, with a quantity above zero.');
  }
  if (!input.reasonCode) return fail('Choose a reason for the return.');
  const [saleResult, linesResult] = await Promise.all([
    getSaleById(input.saleId),
    getSaleLines(input.saleId),
  ]);
  if (!saleResult.live || saleResult.data === null) {
    return fail(errorForStatus(saleResult.status));
  }
  if (!linesResult.live || linesResult.data === null) {
    return fail(errorForStatus(linesResult.status));
  }
  for (const line of wanted) {
    const saleLine = linesResult.data.items.find(
      (l) => l.skuId === line.skuId,
    );
    if (!saleLine) return fail('One of the items is not on this bill.');
    if (line.qtyReturned > saleLine.qty) {
      return fail(
        'You cannot return more than was bought on that bill.',
      );
    }
  }
  const sale = saleResult.data;
  const day = todayPeriod().replaceAll('-', '');
  const returnNumber = `RET-${day}-${crypto.randomUUID().slice(0, 6).toUpperCase()}`;
  const created = await createReturn({
    returnNumber,
    sourceId: sale.id,
    storeId: sale.storeId,
    customerId: sale.customerId,
    customerPhone: sale.customerPhone ?? null,
    reasonCode: input.reasonCode,
    returnDate: todayPeriod(),
    idempotencyKey: crypto.randomUUID(),
    lines: wanted,
  });
  if (!created.live || created.data === null) {
    return fail(errorForStatus(created.status));
  }
  return refreshedDoc(created.data.id);
}

/** Add a line while the return is RECEIVED. */
export async function addReturnLineAction(
  returnId: string,
  line: { skuId: string; qtyReturned: number; condition: string },
): Promise<ActionResult> {
  if (line.qtyReturned <= 0) {
    return fail('The quantity to return must be above zero.');
  }
  const added = await addReturnLine(returnId, line);
  if (!added.live) return fail(errorForStatus(added.status));
  return refreshedDoc(returnId);
}

/** Remove a line while the return is RECEIVED. */
export async function removeReturnLineAction(
  returnId: string,
  lineId: string,
): Promise<ActionResult> {
  const removed = await removeReturnLine(returnId, lineId);
  if (!removed.live) return fail(errorForStatus(removed.status));
  return refreshedDoc(returnId);
}

/** RECEIVED → UNDER_INSPECTION. */
export async function startInspectionAction(
  returnId: string,
): Promise<ActionResult> {
  const started = await startInspection(returnId);
  if (!started.live) return fail(errorForStatus(started.status));
  return refreshedDoc(returnId);
}

/**
 * Record the inspection decision and account the lines. The inspection is
 * recorded first (as in the exit check), then each line's restock/dispose
 * split. If a line update fails, the inspection is already on record and
 * the returned document shows it — fix the split and submit again.
 */
export async function recordInspectionAction(
  returnId: string,
  input: {
    result: string;
    remarks: string | null;
    accounting: {
      lineId: string;
      condition: string;
      qtyRestocked: number;
      qtyDisposed: number;
    }[];
  },
): Promise<ActionResult> {
  const inspector = await currentUserId();
  if (!inspector) {
    return fail('Could not tell who is inspecting — sign in again and retry.');
  }
  const recorded = await recordInspection(returnId, {
    inspector,
    result: input.result,
    remarks: input.remarks,
  });
  if (!recorded.live) return fail(errorForStatus(recorded.status));
  for (const line of input.accounting) {
    const updated = await updateReturnLine(returnId, line.lineId, {
      condition: line.condition,
      qtyRestocked: line.qtyRestocked,
      qtyDisposed: line.qtyDisposed,
    });
    if (!updated.live) {
      const doc = await fetchReturnDoc(returnId);
      return {
        ok: false,
        error:
          'The inspection was recorded, but one line could not be accounted for — ' +
          errorForStatus(updated.status),
        doc: doc ?? undefined,
      };
    }
  }
  return refreshedDoc(returnId);
}

/** UNDER_INSPECTION → RESTOCKED. */
export async function markRestockedAction(
  returnId: string,
): Promise<ActionResult> {
  const marked = await markRestocked(returnId);
  if (!marked.live) return fail(errorForStatus(marked.status));
  return refreshedDoc(returnId);
}

/** UNDER_INSPECTION → DISPOSED. */
export async function markDisposedAction(
  returnId: string,
): Promise<ActionResult> {
  const marked = await markDisposed(returnId);
  if (!marked.live) return fail(errorForStatus(marked.status));
  return refreshedDoc(returnId);
}

/** Create a PENDING refund. The backend enforces the cap. */
export async function createRefundAction(
  returnId: string,
  input: { amount: number; method: string; returnedValue: number },
): Promise<ActionResult> {
  if (input.amount <= 0) {
    return fail('The refund amount must be above zero.');
  }
  if (input.amount > input.returnedValue) {
    return fail(
      'The refund cannot be more than the value of the goods coming back.',
    );
  }
  const created = await createRefund(returnId, input);
  if (!created.live) return fail(errorForStatus(created.status));
  return refreshedDoc(returnId);
}

/** PENDING → APPROVED. */
export async function approveRefundAction(
  returnId: string,
  refundId: string,
): Promise<ActionResult> {
  const approved = await approveRefund(returnId, refundId);
  if (!approved.live) return fail(errorForStatus(approved.status));
  return refreshedDoc(returnId);
}

/** APPROVED → PROCESSED. This is what marks the return REFUNDED. */
export async function processRefundAction(
  returnId: string,
  refundId: string,
): Promise<ActionResult> {
  const processed = await processRefund(returnId, refundId);
  if (!processed.live) return fail(errorForStatus(processed.status));
  return refreshedDoc(returnId);
}

/** PENDING/APPROVED → FAILED. A failed refund frees the return. */
export async function failRefundAction(
  returnId: string,
  refundId: string,
): Promise<ActionResult> {
  const failed = await failRefund(returnId, refundId);
  if (!failed.live) return fail(errorForStatus(failed.status));
  return refreshedDoc(returnId);
}

/** Record the replacement — this marks the return EXCHANGED. */
export async function createExchangeAction(
  returnId: string,
  input: { newSkuId: string; qty: number; priceDifference: number },
): Promise<ActionResult> {
  if (input.qty <= 0) {
    return fail('The replacement quantity must be above zero.');
  }
  const created = await createExchange(returnId, input);
  if (!created.live) return fail(errorForStatus(created.status));
  return refreshedDoc(returnId);
}

/** RESTOCKED / EXCHANGED / REFUNDED / DISPOSED → CLOSED. */
export async function closeReturnAction(
  returnId: string,
): Promise<ActionResult> {
  const closed = await closeReturn(returnId);
  if (!closed.live) return fail(errorForStatus(closed.status));
  return refreshedDoc(returnId);
}

/** Slice B: cancel a RECEIVED/UNDER_INSPECTION return (Slice A endpoint).
 * Backend refuses once lines are restocked/disposed or a refund is
 * pending/approved — that refusal is shown, not masked. */
export async function cancelReturnAction(
  returnId: string,
): Promise<ActionResult> {
  const cancelled = await cancelReturn(returnId);
  if (!cancelled.live) return fail(errorForStatus(cancelled.status));
  return refreshedDoc(returnId);
}

export type PriceResult = {
  ok: boolean;
  /** The price to charge for one unit (Pricing finalPrice). */
  unitPrice?: number;
  error?: string;
};

/**
 * Look up the price of a replacement item, from Pricing at this moment.
 * A missing price and an unreachable service both come back as not-ok —
 * the panel says so plainly instead of guessing a price.
 */
export async function getReplacementPriceAction(
  skuId: string,
): Promise<PriceResult> {
  const result = await getEffectivePrice(skuId);
  if (!result.live || result.data === null) {
    return {
      ok: false,
      error:
        'Could not get a price for that item — it may have no price set yet, or the services may be unreachable.',
    };
  }
  return { ok: true, unitPrice: result.data.finalPrice };
}

/** Search goods by name for the exchange picker (Catalog). */
export async function searchSkusAction(query: string): Promise<ActionResult> {
  const trimmed = query.trim();
  if (!trimmed) return fail('Type part of the item name first.');
  const result = await getSkus(trimmed, 1, 20);
  if (!result.live || result.data === null) {
    return fail('Could not search the goods — try again.');
  }
  return {
    ok: true,
    skus: result.data.items.map((s) => ({
      id: s.id,
      name: s.name,
      skuCode: s.skuCode,
    })),
  };
}
