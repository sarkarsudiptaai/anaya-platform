// Unit tests for the till math (components/pos/totals.ts): pure functions,
// no mocks. The ₹330 bill (Colgate 99 + Toor Dal 165 + Amul Milk 66) is
// the worked example from day/sell.html and the POS exit check.
// (Lives in lib/ because vitest only collects lib/**/*.test.ts.)
import { describe, expect, it } from 'vitest';

import {
  changeDue,
  clampDiscount,
  lineTaxPaise,
  lineTotalPaise,
  paidTotal,
  saleTotals,
} from '../components/pos/totals';

describe('lineTaxPaise', () => {
  it('is zero at a 0% tax rate', () => {
    expect(
      lineTaxPaise({ qty: 1, unitPrice: 330, discount: 0, taxRate: 0 }),
    ).toBe(0);
  });

  it('extracts tax from the inclusive price (₹105 at 5% → ₹5 tax)', () => {
    expect(
      lineTaxPaise({ qty: 1, unitPrice: 105, discount: 0, taxRate: 5 }),
    ).toBe(500);
  });

  it('extracts tax after discount (₹180 inclusive at 5% → 857 paise)', () => {
    expect(
      lineTaxPaise({ qty: 2, unitPrice: 99, discount: 18, taxRate: 5 }),
    ).toBe(18000 - Math.round((18000 * 100) / 105));
  });
});

describe('lineTotalPaise', () => {
  it('is the inclusive value minus discount (tax already inside)', () => {
    expect(
      lineTotalPaise({ qty: 2, unitPrice: 99, discount: 18, taxRate: 5 }),
    ).toBe(19800 - 1800);
  });
});

describe('saleTotals', () => {
  it('derives the ₹330 bill from its three lines', () => {
    const totals = saleTotals([
      { qty: 1, unitPrice: 99, discount: 0, taxRate: 0 },
      { qty: 1, unitPrice: 165, discount: 0, taxRate: 0 },
      { qty: 1, unitPrice: 66, discount: 0, taxRate: 0 },
    ]);
    expect(totals).toEqual({
      subtotal: 330,
      discountTotal: 0,
      taxTotal: 0,
      grandTotal: 330,
    });
  });
});

describe('clampDiscount', () => {
  it('never lets the discount exceed the line value', () => {
    expect(clampDiscount(1, 99, 150)).toBe(99);
    expect(clampDiscount(1, 99, -5)).toBe(0);
    expect(clampDiscount(2, 99, 50)).toBe(50);
  });
});

describe('paidTotal', () => {
  it('counts AUTHORISED and CAPTURED only', () => {
    expect(
      paidTotal([
        { amount: 400, status: 'AUTHORISED' },
        { amount: 100, status: 'CAPTURED' },
        { amount: 50, status: 'FAILED' },
        { amount: 25, status: 'REFUNDED' },
      ]),
    ).toBe(500);
  });
});

describe('changeDue', () => {
  it('is the overpayment, or zero', () => {
    expect(changeDue(330, 400)).toBe(70);
    expect(changeDue(330, 330)).toBe(0);
    expect(changeDue(330, 100)).toBe(0);
  });
});
