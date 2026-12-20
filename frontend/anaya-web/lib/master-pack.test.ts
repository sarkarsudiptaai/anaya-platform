import { describe, expect, it } from 'vitest';
import { MemoryKvStore } from './idb';
import {
  applyPackEntries,
  findPackCustomerByPhone,
  packAgeLabel,
  packCustomers,
  packProducts,
  replacePackSnapshot,
  searchPackProducts,
  type MasterPackEntry,
  type PackMeta,
} from './master-pack';

const meta: PackMeta = {
  deviceId: 'd1', storeId: 'store-1', effectivePriceListId: 'pl-1',
  version: 7, appliedAt: new Date().toISOString(), hasForcedChanges: false,
};

function entry(partial: Partial<MasterPackEntry>): MasterPackEntry {
  return {
    packVersion: 7, scopeKey: 'ALL', entityType: 'SKU', entityId: 'sku-1',
    skuId: 'sku-1', operation: 'UPSERT', payload: '{}', isSellable: true,
    isForced: false, effectiveFrom: null, ...partial,
  };
}

const entries: MasterPackEntry[] = [
  entry({ payload: JSON.stringify({ skuId: 'sku-1', skuCode: 'COL-100', name: 'Colgate', hsnCode: '3306', barcode: '8901', pluCode: '11' }) }),
  entry({ entityId: 'sku-2', skuId: 'sku-2', payload: JSON.stringify({ skuId: 'sku-2', skuCode: 'MILK', name: 'Amul Milk', hsnCode: '0401', barcode: '8902' }) }),
  entry({ scopeKey: 'PRICELIST:pl-1', entityType: 'PRICE', payload: JSON.stringify({ skuId: 'sku-1', sellingPrice: 99, mrp: 110 }) }),
  entry({ entityType: 'HSN', entityId: 'hsn-1', skuId: null, payload: JSON.stringify({ hsnCode: '3306', gstRate: 18 }) }),
  entry({ scopeKey: 'STORE:store-1', entityType: 'ASSORTMENT', entityId: 'sku-2', skuId: 'sku-2', isSellable: false, isForced: true, payload: JSON.stringify({ storeId: 'store-1', skuId: 'sku-2', status: 'RECALLED', reason: 'batch recall' }) }),
  entry({ scopeKey: 'STORE:store-1', entityType: 'ASSORTMENT', payload: JSON.stringify({ storeId: 'store-1', skuId: 'sku-1', status: 'LISTED' }) }),
];

describe('master pack on device (S-E4.1/S-E4.4)', () => {
  it('derives price/tax/sellability; recalled SKU blocked with reason', () => {
    const products = packProducts(entries, 'store-1', 'pl-1');
    const colgate = products.find((p) => p.skuId === 'sku-1')!;
    expect(colgate.price).toBe(99);
    expect(colgate.taxRate).toBe(18);
    expect(colgate.sellable).toBe(true);
    const milk = products.find((p) => p.skuId === 'sku-2')!;
    expect(milk.sellable).toBe(false);
    expect(milk.blockReason).toContain('RECALLED');
    expect(milk.price).toBeNull(); // never invented
  });

  it('search: barcode exact before name', () => {
    const products = packProducts(entries, 'store-1', 'pl-1');
    expect(searchPackProducts(products, '8901')[0].skuId).toBe('sku-1');
    expect(searchPackProducts(products, 'col')[0].skuId).toBe('sku-1');
    expect(searchPackProducts(products, '11')[0].skuId).toBe('sku-1');
  });

  it('snapshot replace + delta tombstone + ack-after-write meta', async () => {
    const store = new MemoryKvStore();
    const metaKv = new MemoryKvStore();
    await replacePackSnapshot(entries, meta, store, metaKv);
    expect(await store.all()).toHaveLength(entries.length);
    const next = await applyPackEntries(
      [entry({ operation: 'DELETE' })],
      { ...meta, version: 8 },
      store,
      metaKv,
    );
    expect(next.version).toBe(8);
    const remaining = await store.all<MasterPackEntry>();
    expect(remaining.some((e) => e.entityType === 'SKU' && e.entityId === 'sku-1')).toBe(false);
  });

  it('pack customers: phone lookup, merge survivor, erased hidden', () => {
    const cust = (id: string, payload: Record<string, unknown>) => entry({
      entityType: 'CUSTOMER', entityId: id, payload: JSON.stringify(payload),
    });
    const customers = packCustomers([
      cust('c1', { phone: '9876543210', fullName: 'Meera', pointsBalance: 320,
        udhaarLimit: 5000, udhaarBalance: 1200, marketingConsent: true,
        status: 'ACTIVE', snapshotAt: '2026-12-20T00:00:00Z' }),
      cust('c2', { phone: '9000000001', status: 'MERGED',
        mergedIntoCustomerId: 'c1' }),
      cust('c3', { phone: '9000000002', status: 'ERASED', erased: true }),
    ]);
    expect(findPackCustomerByPhone(customers, '9876543210')?.pointsBalance).toBe(320);
    expect(findPackCustomerByPhone(customers, '9000000001')?.customerId).toBe('c1');
    expect(findPackCustomerByPhone(customers, '9000000002')).toBeNull();
    expect(findPackCustomerByPhone(customers, '9000000003')).toBeNull();
  });

  it('age label', () => {
    expect(packAgeLabel(null)).toContain('no master pack');
    expect(packAgeLabel(meta)).toContain('v7');
  });
});
