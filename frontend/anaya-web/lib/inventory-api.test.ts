// Unit tests for the Inventory reads client (lib/inventory-api.ts).
// The gateway is never called for real — global fetch is stubbed, and
// next/headers + server-only are mocked because lib/gateway.ts imports
// them (both are Next-runtime-only).
import { afterEach, describe, expect, it, vi } from 'vitest';

vi.mock('next/headers', () => ({
  cookies: vi.fn(async () => ({
    get: () => undefined,
  })),
}));

vi.mock('server-only', () => ({}));

import {
  getAllStockBalances,
  getAtp,
  getBatches,
  getLedger,
} from './inventory-api';

function jsonResponse(status: number, body: unknown) {
  return {
    ok: status >= 200 && status < 300,
    status,
    json: async () => body,
  };
}

function stubFetch(responses: unknown[]) {
  const fetchMock = vi.fn();
  for (const response of responses) {
    if (response instanceof Error) {
      fetchMock.mockRejectedValueOnce(response);
    } else {
      fetchMock.mockResolvedValueOnce(response);
    }
  }
  vi.stubGlobal('fetch', fetchMock);
  return fetchMock;
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

const SKU_ID = '55555555-5555-4555-8555-555555555555';
const STORE_ID = '33333333-3333-4333-8333-333333333333';

describe('getAtp', () => {
  it('returns the canonical 28-5-3-2 = 18 breakdown', async () => {
    stubFetch([
      jsonResponse(200, {
        skuId: SKU_ID,
        storeId: STORE_ID,
        physicalQty: 28,
        reservedQty: 5,
        allocatedQty: 3,
        quarantinedQty: 2,
        availableQty: 18,
      }),
    ]);
    const result = await getAtp(SKU_ID, STORE_ID);
    expect(result.live).toBe(true);
    expect(result.data?.availableQty).toBe(18);
    expect(
      result.data!.physicalQty -
        result.data!.reservedQty -
        result.data!.allocatedQty -
        result.data!.quarantinedQty,
    ).toBe(18);
  });

  it('returns live false on a 404', async () => {
    stubFetch([jsonResponse(404, { title: 'Not found' })]);
    const result = await getAtp(SKU_ID, STORE_ID);
    expect(result.live).toBe(false);
    expect(result.data).toBeNull();
  });

  it('returns live false when the gateway is unreachable', async () => {
    stubFetch([new Error('fetch failed')]);
    const result = await getAtp(SKU_ID, STORE_ID);
    expect(result).toEqual({ live: false, status: 0, kind: 'unreachable', data: null });
  });
});

describe('getLedger', () => {
  it('returns ledger rows with movement types', async () => {
    stubFetch([
      jsonResponse(200, {
        items: [
          {
            id: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa',
            skuId: SKU_ID,
            storeId: STORE_ID,
            documentType: 'GRN',
            documentId: 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb',
            documentNumber: 'GRN-1001',
            movementType: 'IN',
            qty: 28,
            uomId: null,
            batchId: null,
            idempotencyKey: null,
            createdAt: '2026-12-04T09:00:00Z',
          },
        ],
        page: 1,
        pageSize: 20,
        total: 1,
      }),
    ]);
    const result = await getLedger(SKU_ID, STORE_ID);
    expect(result.live).toBe(true);
    expect(result.data?.items.length).toBe(1);
    expect(result.data?.items[0].movementType).toBe('IN');
    expect(result.data?.items[0].documentNumber).toBe('GRN-1001');
  });
});

describe('getBatches', () => {
  it('returns active batch codes for the SKU', async () => {
    stubFetch([
      jsonResponse(200, {
        items: [
          {
            id: 'cccccccc-cccc-4ccc-8ccc-cccccccccccc',
            skuId: SKU_ID,
            batchCode: 'BATCH-001',
            manufacturingDate: null,
            expiryDate: null,
            status: 'ACTIVE',
            createdAt: '2026-12-04T08:00:00Z',
            updatedAt: '2026-12-04T08:00:00Z',
            version: 1,
          },
        ],
        page: 1,
        pageSize: 100,
        total: 1,
      }),
    ]);
    const result = await getBatches(SKU_ID);
    expect(result.live).toBe(true);
    expect(result.data?.[0].batchCode).toBe('BATCH-001');
  });
});

describe('getAllStockBalances', () => {
  it('pages through balances until a short page', async () => {
    const pageOf = (count: number) =>
      jsonResponse(200, {
        items: Array.from({ length: count }, (_, i) => ({
          id: `balance-${i}`,
          skuId: `sku-${i}`,
          storeId: STORE_ID,
          physicalQty: 1,
          reservedQty: 0,
          allocatedQty: 0,
          quarantinedQty: 0,
          availableQty: 1,
          updatedAt: '2026-12-04T08:00:00Z',
        })),
        page: 1,
        pageSize: 100,
        total: count,
      });
    stubFetch([pageOf(100), pageOf(1)]);
    const result = await getAllStockBalances(STORE_ID);
    expect(result.live).toBe(true);
    expect(result.data?.length).toBe(101);
  });

  it('returns live false when the first page fails', async () => {
    stubFetch([new Error('fetch failed')]);
    const result = await getAllStockBalances(STORE_ID);
    expect(result).toEqual({ live: false, status: 0, kind: 'unreachable', data: null });
  });
});

import { getBatchBalances, getInTransit, getValuation } from './inventory-api';
describe('slice 8 stock depth', () => {
  it('reads batch balances, in-transit and valuation', async () => {
    const fetchMock = stubFetch([
      jsonResponse(200, [{ id: 'b1', batchCode: 'EARLY', qty: 5 }]),
      jsonResponse(200, [{ skuId: 's1', inTransitQty: 2 }]),
      jsonResponse(200, { skuStoreCount: 1, totalQty: 5, totalValue: 500, lines: [] }),
    ]);
    expect((await getBatchBalances('store-1')).live).toBe(true);
    expect((await getInTransit('store-1')).data?.[0].inTransitQty).toBe(2);
    expect((await getValuation()).data?.totalValue).toBe(500);
    expect(String(fetchMock.mock.calls[0][0])).toContain('/inventory/api/stock-depth/batch-balances');
  });
});
describe('kind preservation', () => {
  it('getAllStockBalances preserves 500 kind', async () => {
    stubFetch([jsonResponse(500, { title: 'Error' })]);
    expect(await getAllStockBalances(STORE_ID)).toEqual(
      { live: false, status: 500, kind: 'error', data: null });
  });
});
