// The value of the goods coming back — the number the refund cap and the
// exchange working are both measured against.
//
// Today that value is read from the original bill, at the prices charged
// on it. The seam below is where a stored value plugs in: if Babi decides
// the value should be stored on the return (or its lines), that needs a
// DDL change — no SQL was changed here, and no value column was added.
// When the decision lands, add a StoredValueSource that reads the stored
// value and point `refundValueSource` at it; every screen that reads the
// value goes through this file, so nothing else changes.
import type { ReturnDoc, SaleWithLines } from './returns-api';

/** One way of valuing the goods coming back on a return. */
export interface IRefundValueSource {
  /** Plain name, shown on the refund panel so the cashier knows the source. */
  readonly name: string;
  /** Value (₹) of the goods coming back on this return. */
  valueFor(sale: SaleWithLines, doc: ReturnDoc): number;
}

/**
 * Today's implementation: the value is read from the original bill — each
 * returned line at the unit price charged on the bill. A return line with
 * no matching bill line contributes nothing.
 */
export class BillValueSource implements IRefundValueSource {
  readonly name = 'Original bill';

  valueFor(sale: SaleWithLines, doc: ReturnDoc): number {
    return doc.lines.reduce((sum, line) => {
      const saleLine = sale.lines.find((l) => l.skuId === line.skuId);
      return sum + (saleLine ? saleLine.unitPrice * line.qtyReturned : 0);
    }, 0);
  }
}

/** The source in use today: the original bill. */
export const refundValueSource: IRefundValueSource = new BillValueSource();

/**
 * The exchange working, as pure arithmetic: the replacement total less
 * the value coming back. Positive means the customer pays more; negative
 * means the customer is owed money. The replacement price itself comes
 * from Pricing (live) or the demo prices — never from here.
 */
export function exchangeWorking(
  replacementUnitPrice: number,
  replacementQty: number,
  returnedValue: number,
): { replacementTotal: number; difference: number } {
  const replacementTotal = replacementUnitPrice * replacementQty;
  return { replacementTotal, difference: replacementTotal - returnedValue };
}
