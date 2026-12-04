// Unit tests for the refund-value seam (lib/refund-value.ts): the value
// of the goods coming back, read from the original bill, and the exchange
// working. Pure functions only — no fetch, no server imports.
import { describe, expect, it } from 'vitest';

import {
  BillValueSource,
  exchangeWorking,
  refundValueSource,
} from './refund-value';
import type { ReturnDoc, SaleWithLines } from './returns-api';

function saleLine(skuId: string, qty: number, unitPrice: number) {
  return {
    id: `sale-line-${skuId}`,
    saleId: 'sale-1',
    skuId,
    qty,
    unitPrice,
    discount: 0,
    taxRate: 0,
    taxAmount: 0,
    lineTotal: qty * unitPrice,
    batchId: null,
    createdAt: '2026-12-04T10:00:00.000Z',
    updatedAt: '2026-12-04T10:00:00.000Z',
    version: 1,
  };
}

function returnLine(skuId: string, qtyReturned: number) {
  return {
    id: `rline-${skuId}`,
    returnId: 'ret-1',
    skuId,
    qtyReturned,
    qtyRestocked: 0,
    qtyDisposed: 0,
    condition: 'GOOD',
    createdAt: '2026-12-04T10:00:00.000Z',
    updatedAt: '2026-12-04T10:00:00.000Z',
    version: 1,
  };
}

function saleWithLines(): SaleWithLines {
  return {
    sale: {
      id: 'sale-1',
      invoiceNumber: 'INV-1001',
      storeId: 'store-1',
      tillId: 'till-1',
      daySessionId: 'session-1',
      customerId: null,
      status: 'COMPLETED',
      subtotal: 363,
      discountTotal: 0,
      taxTotal: 0,
      grandTotal: 363,
      offlineCreated: false,
      syncedAt: null,
      idempotencyKey: 'key-1',
      createdAt: '2026-12-04T10:00:00.000Z',
      updatedAt: '2026-12-04T10:00:00.000Z',
      version: 1,
    },
    lines: [
      saleLine('sku-colgate', 2, 99),
      saleLine('sku-toor-dal', 1, 165),
    ],
    payments: [],
    skuNames: { 'sku-colgate': 'Colgate', 'sku-toor-dal': 'Toor Dal' },
  };
}

function returnDoc(lines: ReturnType<typeof returnLine>[]): ReturnDoc {
  return {
    return: {
      id: 'ret-1',
      returnNumber: 'RET-1001',
      sourceType: 'POS_SALE',
      sourceId: 'sale-1',
      storeId: 'store-1',
      customerId: null,
      status: 'UNDER_INSPECTION',
      reasonCode: 'DAMAGED',
      returnDate: '2026-12-04',
      idempotencyKey: 'key-ret-1',
      createdAt: '2026-12-04T10:00:00.000Z',
      updatedAt: '2026-12-04T10:00:00.000Z',
      version: 1,
    },
    lines,
    inspections: [],
    refunds: [],
    exchanges: [],
  };
}

describe('BillValueSource', () => {
  it('values returned lines at the prices charged on the bill', () => {
    const source = new BillValueSource();
    // 1 × Colgate ₹99 + 1 × Toor Dal ₹165 = ₹264.
    const value = source.valueFor(
      saleWithLines(),
      returnDoc([returnLine('sku-colgate', 1), returnLine('sku-toor-dal', 1)]),
    );
    expect(value).toBe(264);
  });

  it('respects the returned quantity, not the bought quantity', () => {
    const source = new BillValueSource();
    // 2 × Colgate ₹99 bought, 1 returned = ₹99.
    const value = source.valueFor(
      saleWithLines(),
      returnDoc([returnLine('sku-colgate', 1)]),
    );
    expect(value).toBe(99);
  });

  it('ignores return lines with no matching bill line', () => {
    const source = new BillValueSource();
    const value = source.valueFor(
      saleWithLines(),
      returnDoc([returnLine('sku-unknown', 3)]),
    );
    expect(value).toBe(0);
  });

  it('is zero when nothing is returned', () => {
    const source = new BillValueSource();
    expect(source.valueFor(saleWithLines(), returnDoc([]))).toBe(0);
  });
});

describe('refundValueSource (today)', () => {
  it('is the bill source, named so the panel can say where the value came from', () => {
    expect(refundValueSource).toBeInstanceOf(BillValueSource);
    expect(refundValueSource.name).toBe('Original bill');
  });
});

describe('exchangeWorking', () => {
  it('replacement dearer than the goods coming back: customer pays the difference', () => {
    // 2 × Toor Dal ₹165 = ₹330, goods back ₹99 → +₹231.
    expect(exchangeWorking(165, 2, 99)).toEqual({
      replacementTotal: 330,
      difference: 231,
    });
  });

  it('replacement cheaper than the goods coming back: customer is owed money', () => {
    // 1 × Amul Milk ₹66, goods back ₹99 → −₹33.
    expect(exchangeWorking(66, 1, 99)).toEqual({
      replacementTotal: 66,
      difference: -33,
    });
  });

  it('equal values: no difference either way', () => {
    expect(exchangeWorking(99, 1, 99)).toEqual({
      replacementTotal: 99,
      difference: 0,
    });
  });
});
