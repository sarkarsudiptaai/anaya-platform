// Unit tests for the close-day client (lib/pos-close-api.ts): the
// expected-cash rules, the day summary, and the close call. The gateway is
// never called for real — global fetch is stubbed, and next/headers +
// server-only are mocked because lib/gateway.ts imports them (both are
// Next-runtime-only).
import { afterEach, describe, expect, it, vi } from 'vitest';

vi.mock('next/headers', () => ({
  cookies: vi.fn(async () => ({
    get: () => undefined,
  })),
}));

vi.mock('server-only', () => ({}));

import {
  closeDaySession,
  closeDemoSession,
  getDaySummary,
  summariseDay,
} from './pos-close-api';
import type { DaySession, Sale } from './api';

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

const session: DaySession = {
  id: '11111111-1111-4111-8111-111111111111',
  storeId: '146055e9-70a3-4b7e-8cfb-456dc86687f5',
  tillId: 'a3e177e8-5f42-4b2b-9281-4cf49f8e447c',
  openedBy: '22222222-2222-4222-8222-222222222222',
  businessDate: '2026-12-04',
  closedBy: null,
  closeOverrideReason: null,
  closeApprovedBy: null,
  reopenOfSessionId: null,
  reopenReason: null,
  reopenApprovedBy: null,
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

function sale(over: Partial<Sale> = {}): Sale {
  const now = new Date().toISOString();
  return {
    id: '33333333-3333-4333-8333-333333333333',
    invoiceNumber: 'INV-1001',
    storeId: session.storeId,
    tillId: session.tillId,
    daySessionId: session.id,
    customerId: null,
    status: 'COMPLETED',
    subtotal: 330,
    discountTotal: 0,
    taxTotal: 0,
    grandTotal: 330,
    offlineCreated: false,
    syncedAt: null,
    idempotencyKey: 'key-1',
    createdAt: now,
    updatedAt: now,
    version: 1,
    ...over,
  };
}

function payment(over: {
  id?: string;
  method?: string;
  amount?: number;
  status?: string;
}) {
  return {
    id: over.id ?? '44444444-4444-4444-8444-444444444444',
    saleId: sale().id,
    method: over.method ?? 'CASH',
    amount: over.amount ?? 400,
    reference: null,
    status: over.status ?? 'AUTHORISED',
    createdAt: new Date().toISOString(),
    updatedAt: new Date().toISOString(),
    version: 1,
  };
}

describe('summariseDay', () => {
  it('caps cash per sale at its grand total — the ₹400 cash on a ₹330 bill counts as ₹330', () => {
    const summary = summariseDay(session, [
      {
        sale: sale(),
        payments: [payment({ method: 'CASH', amount: 400 })],
      },
      {
        sale: sale({
          id: '55555555-5555-4555-8555-555555555555',
          invoiceNumber: 'INV-1002',
          grandTotal: 100,
          subtotal: 100,
        }),
        payments: [payment({ method: 'UPI', amount: 100 })],
      },
    ]);
    expect(summary.billsToday).toBe(2);
    expect(summary.salesTotal).toBe(430);
    expect(summary.cashTaken).toBe(330);
    expect(summary.expectedCash).toBe(5330);
    expect(summary.paymentMix).toEqual({ CASH: 400, UPI: 100 });
  });

  it('excludes VOIDED sales entirely — their payments do not count', () => {
    const summary = summariseDay(session, [
      {
        sale: sale(),
        payments: [payment({ method: 'CASH', amount: 330 })],
      },
      {
        sale: sale({
          id: '55555555-5555-4555-8555-555555555555',
          invoiceNumber: 'INV-1002',
          status: 'VOIDED',
          grandTotal: 100,
          subtotal: 100,
        }),
        payments: [payment({ method: 'CASH', amount: 100 })],
      },
    ]);
    expect(summary.billsToday).toBe(1);
    expect(summary.voidedCount).toBe(1);
    expect(summary.salesTotal).toBe(330);
    expect(summary.cashTaken).toBe(330);
    expect(summary.paymentMix).toEqual({ CASH: 330 });
  });

  it('counts only AUTHORISED/CAPTURED payments — FAILED and REFUNDED do not count', () => {
    const summary = summariseDay(session, [
      {
        sale: sale(),
        payments: [
          payment({ method: 'CASH', amount: 200, status: 'CAPTURED' }),
          payment({
            id: '66666666-6666-4666-8666-666666666666',
            method: 'CASH',
            amount: 500,
            status: 'FAILED',
          }),
          payment({
            id: '77777777-7777-4777-8777-777777777777',
            method: 'CARD',
            amount: 100,
            status: 'REFUNDED',
          }),
        ],
      },
    ]);
    expect(summary.cashTaken).toBe(200);
    expect(summary.paymentMix).toEqual({ CASH: 200 });
  });
});

describe('getDaySummary', () => {
  it('builds the summary from the open session, today sales and payments', async () => {
    const sale1 = sale();
    const sale2 = sale({
      id: '55555555-5555-4555-8555-555555555555',
      invoiceNumber: 'INV-1002',
      grandTotal: 100,
      subtotal: 100,
    });
    stubFetch([
      jsonResponse(200, {
        items: [session],
        page: 1,
        pageSize: 20,
        total: 1,
      }),
      jsonResponse(200, {
        items: [sale1, sale2],
        page: 1,
        pageSize: 100,
        total: 2,
      }),
      jsonResponse(200, {
        items: [payment({ method: 'CASH', amount: 400 })],
        page: 1,
        pageSize: 100,
        total: 1,
      }),
      jsonResponse(200, {
        items: [payment({ method: 'UPI', amount: 100 })],
        page: 1,
        pageSize: 100,
        total: 1,
      }),
    ]);
    const result = await getDaySummary([session.tillId]);
    expect(result.live).toBe(true);
    expect(result.summary?.billsToday).toBe(2);
    expect(result.summary?.salesTotal).toBe(430);
    expect(result.summary?.expectedCash).toBe(5330);
    expect(result.summary?.paymentMix).toEqual({ CASH: 400, UPI: 100 });
  });

  it('returns live true with a null summary when no day is open', async () => {
    stubFetch([
      jsonResponse(200, { items: [], page: 1, pageSize: 20, total: 0 }),
    ]);
    const result = await getDaySummary([session.tillId]);
    expect(result.live).toBe(true);
    expect(result.summary).toBeNull();
  });

  it('returns live false when the gateway is unreachable', async () => {
    stubFetch([new Error('fetch failed')]);
    const result = await getDaySummary([session.tillId]);
    expect(result.live).toBe(false);
    expect(result.summary).toBeNull();
  });
});

describe('closeDaySession', () => {
  const closedSession: DaySession = {
    ...session,
    status: 'CLOSED',
    closedAt: '2026-12-04T21:00:00Z',
    closingCash: 5330,
    expectedCash: 5330,
    variance: 0,
  };

  it('closes the day and returns the service-computed expected cash and variance', async () => {
    stubFetch([jsonResponse(200, closedSession)]);
    const result = await closeDaySession(session.id, 5330);
    expect(result.ok).toBe(true);
    expect(result.status).toBe(200);
    expect(result.session?.status).toBe('CLOSED');
    expect(result.session?.expectedCash).toBe(5330);
    expect(result.session?.variance).toBe(0);
  });

  it('surfaces the 400 when the day is already closed', async () => {
    stubFetch([
      jsonResponse(400, {
        title: 'Day session already closed.',
        status: 400,
      }),
    ]);
    const result = await closeDaySession(session.id, 5330);
    expect(result.ok).toBe(false);
    expect(result.status).toBe(400);
    expect(result.error).toBe('Day session already closed.');
  });

  it('returns a plain error when the gateway is unreachable', async () => {
    stubFetch([new Error('fetch failed')]);
    const result = await closeDaySession(session.id, 5330);
    expect(result.ok).toBe(false);
    expect(result.status).toBe(0);
    expect(result.error).toBe('Could not reach the Anaya services.');
  });

  it('rejects a negative closing cash without calling the gateway', async () => {
    const fetchMock = stubFetch([]);
    const result = await closeDaySession(session.id, -10);
    expect(result.ok).toBe(false);
    expect(result.error).toBe('Closing cash must be zero or more.');
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it('closes the demo session in memory with the computed variance', () => {
    const demoSession: DaySession = { ...session };
    const result = closeDemoSession(demoSession, 5100, 5330);
    expect(result.ok).toBe(true);
    expect(result.session?.status).toBe('CLOSED');
    expect(result.session?.closingCash).toBe(5100);
    expect(result.session?.expectedCash).toBe(5330);
    expect(result.session?.variance).toBe(-230);
  });

  it('refuses to close the demo session twice', () => {
    const demoSession: DaySession = { ...session };
    const first = closeDemoSession(demoSession, 5000, 5000);
    expect(first.ok).toBe(true);
    const second = closeDemoSession(demoSession, 5000, 5000);
    expect(second.ok).toBe(false);
    expect(second.error).toBe('This day is already closed.');
  });
});
describe('payment mix POINTS/COUPON', () => {
  it('includes points and coupon tenders in the mix', () => {
    const summary = summariseDay(session, [{
      sale: sale({ grandTotal: 330 }),
      payments: [
        payment({ method: 'POINTS', amount: 100 }),
        payment({ method: 'COUPON', amount: 50 }),
        payment({ method: 'CASH', amount: 180 }),
      ],
    }]);
    expect(summary.paymentMix).toEqual({ POINTS: 100, COUPON: 50, CASH: 180 });
    expect(summary.cashTaken).toBe(180);
  });
});
