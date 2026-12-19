// Unit tests for the typed API client (lib/api.ts): live/demo branching.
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
  getBrands,
  getDashboards,
  getKpiValue,
  getStockBalances,
  getTodaySales,
  todayPeriod,
} from './api';

function jsonResponse(status: number, body: unknown) {
  return {
    ok: status >= 200 && status < 300,
    status,
    json: async () => body,
  };
}

function stubFetch(response: unknown) {
  const fetchMock = vi.fn();
  if (response instanceof Error) {
    fetchMock.mockRejectedValue(response);
  } else {
    fetchMock.mockResolvedValue(response);
  }
  vi.stubGlobal('fetch', fetchMock);
  return fetchMock;
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('getBrands', () => {
  it('returns live data when the gateway answers 200', async () => {
    const fetchMock = stubFetch(
      jsonResponse(200, {
        items: [{ id: 'b1', name: 'Colgate-Palmolive' }],
        page: 1,
        pageSize: 20,
        total: 1,
      }),
    );
    const result = await getBrands();
    expect(result.live).toBe(true);
    expect(result.data?.total).toBe(1);
    expect(result.data?.items[0].name).toBe('Colgate-Palmolive');
    expect(String(fetchMock.mock.calls[0][0])).toContain(
      '/catalog/api/brands',
    );
  });

  it('returns live=false when the gateway is unreachable', async () => {
    stubFetch(new Error('ECONNREFUSED'));
    const result = await getBrands();
    expect(result).toEqual({ live: false, status: 0, kind: 'unreachable', data: null });
  });

  it('returns live=false on a non-2xx status (e.g. 401 without a token)', async () => {
    stubFetch(jsonResponse(401, { title: 'Unauthorized' }));
    const result = await getBrands();
    expect(result).toEqual({ live: false, status: 401, kind: 'unauthenticated', data: null });
  });
});

describe('getTodaySales', () => {
  it('returns the paged sales list live', async () => {
    stubFetch(
      jsonResponse(200, {
        items: [
          { id: 's1', status: 'COMPLETED', grandTotal: 330 },
          { id: 's2', status: 'DRAFT', grandTotal: 100 },
        ],
        page: 1,
        pageSize: 20,
        total: 2,
      }),
    );
    const result = await getTodaySales();
    expect(result.live).toBe(true);
    expect(result.data?.items).toHaveLength(2);
  });
});

describe('getStockBalances', () => {
  it('returns live=false when the fetch throws', async () => {
    stubFetch(new Error('fetch failed'));
    const result = await getStockBalances();
    expect(result).toEqual({ live: false, status: 0, kind: 'unreachable', data: null });
  });
});

describe('getKpiValue', () => {
  it('returns the KPI value live', async () => {
    stubFetch(
      jsonResponse(200, {
        id: 'kv1',
        kpiId: 'K01',
        period: '2026-12-04',
        value: 330,
        components: { netSales: 330 },
      }),
    );
    const result = await getKpiValue('K01', '2026-12-04');
    expect(result.live).toBe(true);
    expect(result.data?.value).toBe(330);
    expect(result.data?.components.netSales).toBe(330);
  });

  it('returns live=false on 404 (no value recorded for that day yet)', async () => {
    stubFetch(jsonResponse(404, { title: 'Not Found' }));
    const result = await getKpiValue('K01', '2026-12-04');
    expect(result).toEqual({ live: false, status: 404, kind: 'not-found', data: null });
  });
});

describe('getDashboards', () => {
  it('returns live=false on a 502 (gateway up, Reporting down)', async () => {
    stubFetch(jsonResponse(502, { title: 'Bad Gateway' }));
    const result = await getDashboards();
    expect(result).toEqual({ live: false, status: 502, kind: 'unreachable', data: null });
  });
});

describe('todayPeriod', () => {
  it('returns the store day in Asia/Kolkata, YYYY-MM-DD', () => {
    // 10:00 UTC = 15:30 IST, same calendar day.
    expect(todayPeriod(new Date('2026-12-04T10:00:00Z'))).toBe('2026-12-04');
    // 20:00 UTC = 01:30 IST next day — the store day has rolled over.
    expect(todayPeriod(new Date('2026-12-04T20:00:00Z'))).toBe('2026-12-05');
  });
});
