// Pure till math — no server imports, so the client component and the
// unit tests can both use it. Money is worked in paise (integers) so
// displayed totals never carry float dust; the API derives its own totals
// server-side, this is only for what the till shows while selling.
//
// POS rules (POS_EXIT_CHECK.md §3): totals are DERIVED from lines, never
// typed. Slice 6: selling prices are tax-INCLUSIVE (MRP retail) — tax
// per line is extracted: gross − round(gross×100/(100+rate)), matching
// the server's back-calculation. GrandTotal = Σ (qty×price − discount).
// Discount must never exceed the line value.
export type TillLineInput = {
  qty: number;
  unitPrice: number;
  discount: number;
  taxRate: number;
};

export type TillTotals = {
  subtotal: number;
  discountTotal: number;
  taxTotal: number;
  grandTotal: number;
};

/** Rupees → paise, rounded to the nearest paise. */
export function toPaise(rupees: number): number {
  return Math.round(rupees * 100);
}

/** Paise → rupees. */
export function toRupees(paise: number): number {
  return paise / 100;
}

const inr = new Intl.NumberFormat('en-IN', {
  style: 'currency',
  currency: 'INR',
  maximumFractionDigits: 0,
});
const inrWithPaise = new Intl.NumberFormat('en-IN', {
  style: 'currency',
  currency: 'INR',
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

/** Whole-rupee display (₹330); use formatInrExact when paise matter. */
export function formatInr(rupees: number): string {
  return inr.format(rupees);
}

export function formatInrExact(rupees: number): string {
  return inrWithPaise.format(rupees);
}

/** Tax extracted from one tax-inclusive line, in paise. */
export function lineTaxPaise(line: TillLineInput): number {
  const grossPaise = toPaise(line.qty * line.unitPrice - line.discount);
  if (line.taxRate === 0) return 0;
  const taxablePaise = Math.round((grossPaise * 100) / (100 + line.taxRate));
  return grossPaise - taxablePaise;
}

/** One line's total, in paise: the inclusive value − discount. */
export function lineTotalPaise(line: TillLineInput): number {
  return toPaise(line.qty * line.unitPrice - line.discount);
}

/** The bill totals for a set of lines, in rupees. */
export function saleTotals(lines: TillLineInput[]): TillTotals {
  let subtotalPaise = 0;
  let discountPaise = 0;
  let taxPaise = 0;
  let grandPaise = 0;
  for (const line of lines) {
    subtotalPaise += toPaise(line.qty * line.unitPrice);
    discountPaise += toPaise(line.discount);
    taxPaise += lineTaxPaise(line);
    grandPaise += lineTotalPaise(line);
  }
  return {
    subtotal: toRupees(subtotalPaise),
    discountTotal: toRupees(discountPaise),
    taxTotal: toRupees(taxPaise),
    grandTotal: toRupees(grandPaise),
  };
}

/** Discount clamp: never more than the line's value. */
export function clampDiscount(
  qty: number,
  unitPrice: number,
  discount: number,
): number {
  const value = qty * unitPrice;
  if (discount < 0) return 0;
  if (discount > value) return value;
  return discount;
}

/** Total paid across AUTHORISED/CAPTURED payments, in rupees. */
export function paidTotal(
  payments: { amount: number; status: string }[],
): number {
  return payments
    .filter((p) => p.status === 'AUTHORISED' || p.status === 'CAPTURED')
    .reduce((sum, p) => sum + p.amount, 0);
}

/** Change owed: what was paid over the grand total (0 when not overpaid). */
export function changeDue(grandTotal: number, paid: number): number {
  return Math.max(0, toRupees(toPaise(paid) - toPaise(grandTotal)));
}
