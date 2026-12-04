// Unit tests for the POS till client (lib/pos-api.ts): live/demo branching,
// the void rule, and invoice numbers. The gateway is never called for real
// — global fetch is stubbed, and next/headers + server-only are mocked
// because lib/gateway.ts imports them (both are Next-runtime-only).
import { afterEach, describe, expect, it, vi } from 'vitest';

vi.mock('next/headers', () => ({
  cookies: vi.fn(async () => ({
    get: () => undefined,
  })),
}));

vi.mock('server-only', () => ({}));

import {
  capturePayment,
  createSale,
  enqueueOfflineSync,
  getEffectivePrice,
  isGuid,
  markOfflineSyncSynced,
  newInvoiceNumber,
  openDaySession,
  resolveSyncConflict,
  validateVoidApproval,
} from './pos-api';
import type { DaySession } from './api';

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

const demoSession: DaySession = {
  id: '11111111-1111-4111-8111-111111111111',
  storeId: '10000000-0000-4000-8000-000000000001',
  tillId: '20000000-0000-4000-8000-000000000001',
  openedBy: '22222222-2222-4222-8222-222222222222',
  openedAt: '2026-12-04T08:00:00Z',
  openingCash: 5000,
  status: 'OPEN',
  closedAt: null,
  closingCash: null,
  expectedCash: null,
  variance: null,
  createdAt: '2026-12-04T08:00:00Z',
  updatedAt: '2026-12-04T08:00:00Z',
  version: 1,
};

describe('getEffectivePrice', () => {
  it('returns the live final price when Pricing answers 200', async () => {
    stubFetch([
      jsonResponse(200, {
        skuId: 'sku-1',
        priceListId: null,
        priceListCode: 'CENTRAL',
        mrp: 330,
        sellingPrice: 300,
        discountAmount: 0,
        finalPrice: 300,
        appliedPromotionCode: null,
        asOf: '2026-12-04',
      }),
    ]);
    const result = await getEffectivePrice('sku-1');
    expect(result.live).toBe(true);
    expect(result.data?.finalPrice).toBe(300);
  });

  it('is not live when the gateway cannot be reached', async () => {
    stubFetch([new Error('fetch failed')]);
    const result = await getEffectivePrice('sku-1');
    expect(result.live).toBe(false);
    expect(result.data).toBeNull();
  });

  it('is not live on a 401 (expired sign-in)', async () => {
    stubFetch([jsonResponse(401, { title: 'Unauthorized' })]);
    const result = await getEffectivePrice('sku-1');
    expect(result.live).toBe(false);
  });
});

describe('openDaySession', () => {
  it('returns the open session on 201', async () => {
    stubFetch([jsonResponse(201, { ...demoSession })]);
    const result = await openDaySession(
      5000,
      demoSession.openedBy,
      demoSession.storeId,
      demoSession.tillId,
    );
    expect(result.ok).toBe(true);
    expect(result.data?.status).toBe('OPEN');
  });

  it('surfaces the API detail on a 400 (second open on the same till)', async () => {
    stubFetch([
      jsonResponse(400, {
        title: 'One open session per till',
        detail: 'Till 1 already has an open day session.',
      }),
    ]);
    const result = await openDaySession(
      5000,
      demoSession.openedBy,
      demoSession.storeId,
      demoSession.tillId,
    );
    expect(result.ok).toBe(false);
    expect(result.error).toBe('Till 1 already has an open day session.');
  });
});

describe('createSale', () => {
  it('retries once with a fresh invoice number on a 409', async () => {
    const sale = {
      id: '33333333-3333-4333-8333-333333333333',
      invoiceNumber: 'INV-20261204-100000-123',
      storeId: demoSession.storeId,
      tillId: demoSession.tillId,
      daySessionId: demoSession.id,
      customerId: null,
      status: 'DRAFT',
      subtotal: 0,
      discountTotal: 0,
      taxTotal: 0,
      grandTotal: 0,
      offlineCreated: false,
      syncedAt: null,
      idempotencyKey: 'key-1',
      createdAt: '2026-12-04T10:00:00Z',
      updatedAt: '2026-12-04T10:00:00Z',
      version: 1,
    };
    stubFetch([
      jsonResponse(409, { title: 'Duplicate invoice number' }),
      jsonResponse(201, sale),
    ]);
    const result = await createSale(demoSession);
    expect(result.ok).toBe(true);
    expect(result.data?.invoiceNumber).toBe('INV-20261204-100000-123');
  });
});

describe('newInvoiceNumber', () => {
  it('builds INV-YYYYMMDD-HHMMSS-NNN from a fixed date', () => {
    const at = new Date(2026, 11, 4, 14, 30, 5);
    expect(newInvoiceNumber(at, '417')).toBe('INV-20261204-143005-417');
  });
});

describe('validateVoidApproval', () => {
  it('rejects a self-approved void', () => {
    expect(
      validateVoidApproval('user-1', 'user-1'),
    ).toBe('A person cannot approve their own void — ask someone else.');
  });

  it('rejects a missing approver', () => {
    expect(validateVoidApproval('user-1', '  ')).toBe(
      'Name the person approving this void.',
    );
  });

  it('accepts a different approver', () => {
    expect(validateVoidApproval('user-1', 'user-2')).toBeNull();
  });
});

describe('isGuid', () => {
  it('accepts a Guid and rejects anything else', () => {
    expect(isGuid('22222222-2222-4222-8222-222222222222')).toBe(true);
    expect(isGuid('Store Manager')).toBe(false);
    expect(isGuid('')).toBe(false);
  });
});

describe('createSale with explicit offline options', () => {
  it('returns the 200 replay as-is without retrying', async () => {
    const fetchMock = stubFetch([
      jsonResponse(200, {
        id: '33333333-3333-4333-8333-333333333333',
        invoiceNumber: 'INV-20261204-100000-123',
        status: 'COMPLETED',
      }),
    ]);
    const result = await createSale(demoSession, {
      offlineCreated: true,
      invoiceNumber: 'INV-20261204-100000-123',
      idempotencyKey: 'key-1',
    });
    expect(result.ok).toBe(true);
    expect(result.status).toBe(200);
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });
});

describe('capturePayment', () => {
  it('marks the payment CAPTURED on 200', async () => {
    stubFetch([
      jsonResponse(200, { id: 'pay-1', status: 'CAPTURED', amount: 330 }),
    ]);
    const result = await capturePayment('pay-1');
    expect(result.ok).toBe(true);
    expect(result.data?.status).toBe('CAPTURED');
  });

  it('surfaces the 400 on a second capture', async () => {
    stubFetch([
      jsonResponse(400, {
        title: 'Invalid status transition',
        detail: 'Only an authorised payment can be captured.',
      }),
    ]);
    const result = await capturePayment('pay-1');
    expect(result.ok).toBe(false);
    expect(result.error).toBe('Only an authorised payment can be captured.');
  });
});

describe('offline sync queue', () => {
  it('enqueues a document and marks it synced', async () => {
    stubFetch([
      jsonResponse(201, {
        id: 'entry-1',
        documentType: 'SALE',
        documentId: 'sale-1',
        status: 'QUEUED',
      }),
      jsonResponse(200, {
        id: 'entry-1',
        documentType: 'SALE',
        documentId: 'sale-1',
        status: 'SYNCED',
      }),
    ]);
    const queued = await enqueueOfflineSync(
      'SALE',
      'sale-1',
      '{"invoiceNumber":"INV-1"}',
    );
    expect(queued.ok).toBe(true);
    expect(queued.data?.status).toBe('QUEUED');
    const synced = await markOfflineSyncSynced('entry-1');
    expect(synced.ok).toBe(true);
    expect(synced.data?.status).toBe('SYNCED');
  });

  it('resolves a conflict with SERVER_WINS', async () => {
    stubFetch([
      jsonResponse(200, { id: 'conf-1', status: 'RESOLVED' }),
    ]);
    const result = await resolveSyncConflict(
      'conf-1',
      '22222222-2222-4222-8222-222222222222',
      'SERVER_WINS',
    );
    expect(result.ok).toBe(true);
    expect(result.data?.status).toBe('RESOLVED');
  });
});
