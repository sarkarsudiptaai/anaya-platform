// Unit tests for the browser offline outbox (lib/offline-queue.ts):
// pure functions + in-memory stores, no mocks. localStorage is
// undefined under vitest's node environment, which is exactly the
// guard the LocalStorage stores must survive.
import { describe, expect, it } from 'vitest';

import {
  cacheProduct,
  enqueueSale,
  LocalStorageOfflineQueueStore,
  LocalStorageProductCacheStore,
  MemoryOfflineQueueStore,
  MemoryProductCacheStore,
  newOfflineDraft,
  pendingEntries,
  removeEntry,
  searchCachedProducts,
  updateEntry,
  type CachedProduct,
  type OfflineLineDraft,
  type OfflinePaymentDraft,
  type OfflineSaleDraft,
} from './offline-queue';

const LINES: OfflineLineDraft[] = [
  { skuId: 'sku-colgate', qty: 1, unitPrice: 99, discount: 0, taxRate: 5, batchId: 'batch-1' },
  { skuId: 'sku-dal', qty: 1, unitPrice: 165, discount: 0, taxRate: 0, batchId: null },
];

const PAYMENTS: OfflinePaymentDraft[] = [
  { method: 'CASH', amount: 264, reference: null },
];

function draft(overrides: Partial<OfflineSaleDraft> = {}): OfflineSaleDraft {
  return {
    ...newOfflineDraft({
      invoiceNumber: 'INV-2001',
      idempotencyKey: 'idem-2001',
      storeId: 'store-1',
      tillId: 'till-1',
      daySessionId: 'day-1',
      lines: LINES,
      payments: PAYMENTS,
    }),
    ...overrides,
  };
}

describe('newOfflineDraft', () => {
  it('starts QUEUED, keeps the idempotencyKey, and stamps createdAt', () => {
    const d = newOfflineDraft({
      invoiceNumber: 'INV-2001',
      idempotencyKey: 'idem-2001',
      storeId: 'store-1',
      tillId: 'till-1',
      daySessionId: 'day-1',
      lines: LINES,
      payments: PAYMENTS,
    });
    expect(d.status).toBe('QUEUED');
    expect(d.idempotencyKey).toBe('idem-2001');
    expect(d.localId).not.toBe('');
    expect(d.createdAt).not.toBe('');
    expect(d.serverSaleId).toBeUndefined();
    expect(d.syncedAt).toBeUndefined();
  });

  it('gives each draft a distinct localId', () => {
    const a = draft();
    const b = draft();
    expect(a.localId).not.toBe(b.localId);
  });
});

describe('enqueueSale + MemoryOfflineQueueStore round-trip', () => {
  it('loads back what was enqueued, with lines and payments intact', () => {
    const store = new MemoryOfflineQueueStore();
    const d = draft();
    const entries = enqueueSale(store, d);
    expect(entries).toHaveLength(1);
    expect(entries[0]).toEqual(d);
    expect(store.load()).toEqual([d]);
  });

  it('re-enqueueing the same localId replaces instead of duplicating', () => {
    const store = new MemoryOfflineQueueStore();
    const d = draft();
    enqueueSale(store, d);
    const again = enqueueSale(store, { ...d, status: 'FAILED', error: 'down' });
    expect(again).toHaveLength(1);
    expect(again[0].status).toBe('FAILED');
    expect(again[0].error).toBe('down');
  });
});

describe('updateEntry status transitions', () => {
  it('moves QUEUED → SYNCING → SYNCED and records the server id', () => {
    const store = new MemoryOfflineQueueStore();
    const d = draft();
    enqueueSale(store, d);

    const syncing = updateEntry(store, d.localId, { status: 'SYNCING' });
    expect(syncing[0].status).toBe('SYNCING');

    const synced = updateEntry(store, d.localId, {
      status: 'SYNCED',
      serverSaleId: 'sale-42',
      syncedAt: '2026-12-04T14:30:00.000Z',
    });
    expect(synced[0].status).toBe('SYNCED');
    expect(synced[0].serverSaleId).toBe('sale-42');
    expect(synced[0].syncedAt).toBe('2026-12-04T14:30:00.000Z');
  });

  it('moves QUEUED → FAILED and keeps the error text', () => {
    const store = new MemoryOfflineQueueStore();
    const d = draft();
    enqueueSale(store, d);

    const failed = updateEntry(store, d.localId, {
      status: 'FAILED',
      error: 'gateway unreachable',
    });
    expect(failed[0].status).toBe('FAILED');
    expect(failed[0].error).toBe('gateway unreachable');
  });

  it('never rewrites the localId, even if the patch tries to', () => {
    const store = new MemoryOfflineQueueStore();
    const d = draft();
    enqueueSale(store, d);
    const entries = updateEntry(store, d.localId, {
      localId: 'spoofed',
      status: 'SYNCED',
    });
    expect(entries[0].localId).toBe(d.localId);
  });

  it('leaves other entries untouched', () => {
    const store = new MemoryOfflineQueueStore();
    const a = draft({ invoiceNumber: 'INV-2001' });
    const b = draft({ invoiceNumber: 'INV-2002' });
    enqueueSale(store, a);
    enqueueSale(store, b);
    const entries = updateEntry(store, a.localId, { status: 'SYNCED' });
    expect(entries.find((e) => e.localId === b.localId)?.status).toBe('QUEUED');
  });
});

describe('removeEntry', () => {
  it('removes only the named entry', () => {
    const store = new MemoryOfflineQueueStore();
    const a = draft({ invoiceNumber: 'INV-2001' });
    const b = draft({ invoiceNumber: 'INV-2002' });
    enqueueSale(store, a);
    enqueueSale(store, b);
    const entries = removeEntry(store, a.localId);
    expect(entries).toHaveLength(1);
    expect(entries[0].localId).toBe(b.localId);
    expect(store.load()).toHaveLength(1);
  });

  it('is a no-op for an unknown localId', () => {
    const store = new MemoryOfflineQueueStore();
    const d = draft();
    enqueueSale(store, d);
    expect(removeEntry(store, 'no-such-id')).toHaveLength(1);
  });
});

describe('pendingEntries', () => {
  it('returns QUEUED and FAILED oldest-first and excludes SYNCED', () => {
    const entries: OfflineSaleDraft[] = [
      draft({ invoiceNumber: 'INV-2003', createdAt: '2026-12-04T10:03:00.000Z', status: 'SYNCED' }),
      draft({ invoiceNumber: 'INV-2002', createdAt: '2026-12-04T10:02:00.000Z', status: 'FAILED' }),
      draft({ invoiceNumber: 'INV-2001', createdAt: '2026-12-04T10:01:00.000Z', status: 'QUEUED' }),
      draft({ invoiceNumber: 'INV-2004', createdAt: '2026-12-04T10:04:00.000Z', status: 'SYNCING' }),
      draft({ invoiceNumber: 'INV-2005', createdAt: '2026-12-04T10:05:00.000Z', status: 'CONFLICT' }),
    ];
    const pending = pendingEntries(entries);
    expect(pending.map((e) => e.invoiceNumber)).toEqual(['INV-2001', 'INV-2002']);
  });
});

describe('LocalStorage stores without localStorage', () => {
  it('queue store loads [] and saves without throwing when localStorage is undefined', () => {
    expect(typeof localStorage).toBe('undefined');
    const store = new LocalStorageOfflineQueueStore();
    expect(store.load()).toEqual([]);
    expect(() => store.save([draft()])).not.toThrow();
    expect(store.load()).toEqual([]);
  });

  it('product cache store loads [] and saves without throwing when localStorage is undefined', () => {
    const store = new LocalStorageProductCacheStore();
    expect(store.load()).toEqual([]);
    expect(() =>
      store.save([
        {
          skuId: 'sku-1',
          skuCode: 'COL-100',
          name: 'Colgate',
          barcode: '8901030',
          lastPrice: 99,
          lastTaxRate: 5,
        },
      ]),
    ).not.toThrow();
    expect(store.load()).toEqual([]);
  });
});

describe('product cache', () => {
  const colgate: CachedProduct = {
    skuId: 'sku-colgate',
    skuCode: 'COL-100',
    name: 'Colgate MaxFresh 100g',
    barcode: '8901030890123',
    lastPrice: 99,
    lastTaxRate: 5,
  };
  const dal: CachedProduct = {
    skuId: 'sku-dal',
    skuCode: 'DAL-500',
    name: 'Toor Dal 500g',
    barcode: '8901030000001',
    lastPrice: 165,
    lastTaxRate: 0,
  };

  it('upserts by skuId: same sku replaces, new sku appends', () => {
    const store = new MemoryProductCacheStore();
    cacheProduct(store, colgate);
    cacheProduct(store, dal);
    expect(store.load()).toHaveLength(2);

    const repriced = { ...colgate, lastPrice: 105 };
    const after = cacheProduct(store, repriced);
    expect(after).toHaveLength(2);
    expect(after.find((p) => p.skuId === 'sku-colgate')?.lastPrice).toBe(105);
  });

  it('barcode match beats skuCode match beats name match', () => {
    // One product whose barcode equals another product's skuCode.
    const byBarcode: CachedProduct = {
      skuId: 'sku-a',
      skuCode: 'AAA-1',
      name: 'Plain Soap',
      barcode: 'DAL-500',
      lastPrice: 40,
      lastTaxRate: 5,
    };
    // One product whose name contains the query text.
    const byName: CachedProduct = {
      skuId: 'sku-b',
      skuCode: 'BBB-2',
      name: 'DAL-500 Fry Mix',
      barcode: null,
      lastPrice: 60,
      lastTaxRate: 5,
    };
    const products = [byName, dal, byBarcode];
    const found = searchCachedProducts(products, 'DAL-500');
    expect(found.map((p) => p.skuId)).toEqual(['sku-a', 'sku-dal', 'sku-b']);
  });

  it('barcode match is case-insensitive and trims whitespace', () => {
    const found = searchCachedProducts([colgate], '  8901030890123 ');
    expect(found).toHaveLength(1);
    const mixed = searchCachedProducts(
      [{ ...colgate, barcode: 'AbC-123' }],
      'abc-123',
    );
    expect(mixed).toHaveLength(1);
  });

  it('skuCode match is exact and case-insensitive; name match is contains', () => {
    expect(searchCachedProducts([colgate], 'col-100')).toHaveLength(1);
    expect(searchCachedProducts([colgate], 'COL-10')).toHaveLength(0);
    expect(searchCachedProducts([colgate], 'maxfresh')).toHaveLength(1);
    expect(searchCachedProducts([colgate], 'MAXFRESH')).toHaveLength(1);
  });

  it('returns [] for an empty query and for no match', () => {
    expect(searchCachedProducts([colgate, dal], '   ')).toEqual([]);
    expect(searchCachedProducts([colgate, dal], 'no-such-thing')).toEqual([]);
  });
});
