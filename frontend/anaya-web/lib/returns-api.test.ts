// Unit tests for the Returns client (lib/returns-api.ts): live/demo
// branching and the sale lookup. The gateway is never called for real —
// global fetch is stubbed per URL, and next/headers + server-only are
// mocked because lib/gateway.ts imports them (both are Next-runtime-only).
import { afterEach, describe, expect, it, vi } from 'vitest';

let mockCookieToken: string | undefined;

vi.mock('next/headers', () => ({
  cookies: vi.fn(async () => ({
    get: () =>
      mockCookieToken ? { value: mockCookieToken } : undefined,
  })),
}));

vi.mock('server-only', () => ({}));

import {
  createReturn,
  currentUserId,
  fetchReturnDoc,
  findSaleByInvoice,
  probeReturnsBackend,
} from './returns-api';

function jsonResponse(status: number, body: unknown) {
  return {
    ok: status >= 200 && status < 300,
    status,
    json: async () => body,
  };
}

type Route = { status: number; body: unknown } | Error;

/** Stub fetch with a URL-substring → response map (first match wins). */
function stubFetchRoutes(routes: Record<string, Route>) {
  const fetchMock = vi.fn(async (url: unknown) => {
    const key = Object.keys(routes).find((k) =>
      String(url).includes(k),
    );
    if (!key) throw new Error(`unexpected fetch: ${String(url)}`);
    const route = routes[key];
    if (route instanceof Error) throw route;
    return jsonResponse(route.status, route.body);
  });
  vi.stubGlobal('fetch', fetchMock);
  return fetchMock;
}

function stubFetchFailure(error: Error) {
  const fetchMock = vi.fn(async () => {
    throw error;
  });
  vi.stubGlobal('fetch', fetchMock);
  return fetchMock;
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
  mockCookieToken = undefined;
});

const SALE = {
  id: 'sale-1',
  invoiceNumber: 'INV-1001',
  storeId: 'store-1',
  tillId: 'till-1',
  status: 'COMPLETED',
  grandTotal: 99,
};

const SALE_PAGE = {
  items: [SALE],
  page: 1,
  pageSize: 100,
  total: 1,
};

const SALE_LINES = {
  items: [
    {
      id: 'line-1',
      saleId: 'sale-1',
      skuId: 'sku-colgate',
      qty: 1,
      unitPrice: 99,
      lineTotal: 99,
    },
  ],
  page: 1,
  pageSize: 100,
  total: 1,
};

const SALE_PAYMENTS = {
  items: [{ id: 'pay-1', saleId: 'sale-1', method: 'UPI', amount: 99 }],
  page: 1,
  pageSize: 100,
  total: 1,
};

describe('findSaleByInvoice', () => {
  it('returns the bill with its lines, payments and SKU name, live', async () => {
    stubFetchRoutes({
      '/pos/api/sales?': { status: 200, body: SALE_PAGE },
      '/pos/api/sales/sale-1/lines': { status: 200, body: SALE_LINES },
      '/pos/api/sales/sale-1/payments': {
        status: 200,
        body: SALE_PAYMENTS,
      },
      '/catalog/api/skus/sku-colgate': {
        status: 200,
        body: { id: 'sku-colgate', name: 'Colgate' },
      },
    });
    const result = await findSaleByInvoice('inv-1001');
    expect(result.live).toBe(true);
    expect(result.data?.sale.invoiceNumber).toBe('INV-1001');
    expect(result.data?.lines).toHaveLength(1);
    expect(result.data?.payments[0].method).toBe('UPI');
    expect(result.data?.skuNames['sku-colgate']).toBe('Colgate');
  });

  it('returns live=true with data null when the bill does not exist', async () => {
    stubFetchRoutes({
      '/pos/api/sales?': {
        status: 200,
        body: { items: [], page: 1, pageSize: 100, total: 0 },
      },
    });
    const result = await findSaleByInvoice('INV-9999');
    expect(result).toEqual({ live: true, status: 200, data: null });
  });

  it('returns live=false, status 0 when the gateway is unreachable', async () => {
    stubFetchFailure(new Error('ECONNREFUSED'));
    const result = await findSaleByInvoice('INV-1001');
    expect(result).toEqual({ live: false, status: 0, data: null });
  });

  it('returns live=false on 401 (bad or expired token)', async () => {
    stubFetchRoutes({
      '/pos/api/sales?': { status: 401, body: { title: 'Unauthorized' } },
    });
    const result = await findSaleByInvoice('INV-1001');
    expect(result.live).toBe(false);
    expect(result.status).toBe(401);
  });
});

describe('createReturn', () => {
  it('returns the created return live on 201', async () => {
    stubFetchRoutes({
      '/returns/api/returns': {
        status: 201,
        body: {
          id: 'ret-1',
          returnNumber: 'RET-20261204-ABC123',
          status: 'RECEIVED',
        },
      },
    });
    const result = await createReturn({
      returnNumber: 'RET-20261204-ABC123',
      sourceId: 'sale-1',
      storeId: 'store-1',
      customerId: null,
      reasonCode: 'DAMAGED',
      returnDate: '2026-12-04',
      idempotencyKey: 'key-1',
      lines: [{ skuId: 'sku-colgate', qtyReturned: 1, condition: 'GOOD' }],
    });
    expect(result.live).toBe(true);
    expect(result.data?.status).toBe('RECEIVED');
  });

  it('returns live=false, status 409 on a duplicate return number', async () => {
    stubFetchRoutes({
      '/returns/api/returns': {
        status: 409,
        body: { title: 'Conflict' },
      },
    });
    const result = await createReturn({
      returnNumber: 'RET-20261204-ABC123',
      sourceId: 'sale-1',
      storeId: null,
      customerId: null,
      reasonCode: 'DAMAGED',
      returnDate: '2026-12-04',
      idempotencyKey: 'key-1',
      lines: [{ skuId: 'sku-colgate', qtyReturned: 1, condition: 'GOOD' }],
    });
    expect(result.live).toBe(false);
    expect(result.status).toBe(409);
  });
});

describe('fetchReturnDoc', () => {
  it('assembles the whole document when all five reads answer', async () => {
    stubFetchRoutes({
      '/returns/api/returns/ret-1/lines': {
        status: 200,
        body: { items: [{ id: 'rl-1' }], page: 1, pageSize: 100, total: 1 },
      },
      '/returns/api/returns/ret-1/inspections': {
        status: 200,
        body: { items: [], page: 1, pageSize: 100, total: 0 },
      },
      '/returns/api/returns/ret-1/refunds': {
        status: 200,
        body: { items: [], page: 1, pageSize: 100, total: 0 },
      },
      '/returns/api/returns/ret-1/exchanges': {
        status: 200,
        body: { items: [], page: 1, pageSize: 100, total: 0 },
      },
      '/returns/api/returns/ret-1': {
        status: 200,
        body: { id: 'ret-1', status: 'RECEIVED' },
      },
    });
    const doc = await fetchReturnDoc('ret-1');
    expect(doc?.return.id).toBe('ret-1');
    expect(doc?.lines).toHaveLength(1);
    expect(doc?.inspections).toHaveLength(0);
  });

  it('returns null when any part fails', async () => {
    stubFetchRoutes({
      '/returns/api/returns/ret-1': {
        status: 404,
        body: { title: 'Not Found' },
      },
    });
    const doc = await fetchReturnDoc('ret-1');
    expect(doc).toBeNull();
  });
});

describe('probeReturnsBackend', () => {
  it('is true on any HTTP answer', async () => {
    stubFetchRoutes({
      '/returns/api/returns': { status: 401, body: {} },
    });
    await expect(probeReturnsBackend()).resolves.toBe(true);
  });

  it('is false when the gateway cannot be reached', async () => {
    stubFetchFailure(new Error('ECONNREFUSED'));
    await expect(probeReturnsBackend()).resolves.toBe(false);
  });
});

describe('currentUserId', () => {
  function fakeToken(sub: string): string {
    const payload = Buffer.from(JSON.stringify({ sub })).toString('base64url');
    return `header.${payload}.signature`;
  }

  it('returns null with no token cookie', async () => {
    await expect(currentUserId()).resolves.toBeNull();
  });

  it('reads the sub claim from the access token', async () => {
    mockCookieToken = fakeToken('user-123');
    await expect(currentUserId()).resolves.toBe('user-123');
  });

  it('returns null for a malformed token', async () => {
    mockCookieToken = 'not-a-jwt';
    await expect(currentUserId()).resolves.toBeNull();
  });
});
import { RESUMABLE_RETURN_STATUSES } from './returns-api';
describe('resumable return statuses', () => {
  it('includes outcome statuses so Close is reachable after refresh', () => {
    expect([...RESUMABLE_RETURN_STATUSES]).toEqual(expect.arrayContaining(
      ['RECEIVED', 'UNDER_INSPECTION', 'RESTOCKED', 'EXCHANGED', 'REFUNDED', 'DISPOSED']));
  });
});
