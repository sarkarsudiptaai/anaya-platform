// Unit tests for the Procurement client (lib/procurement-api.ts).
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
  createGoodsReceipt,
  getOpenPurchaseOrders,
  getPurchaseOrder,
  getSuppliers,
  postGoodsReceipt,
  recordGoodsReceiptQc,
  submitGoodsReceiptForQc,
} from './procurement-api';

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

const poListItem = {
  id: '11111111-1111-4111-8111-111111111111',
  poNumber: 'PO-2001',
  supplierId: '22222222-2222-4222-8222-222222222222',
  storeId: '33333333-3333-4333-8333-333333333333',
  status: 'SENT',
  orderDate: '2026-12-04',
  expectedDate: '2026-12-11',
  totalAmount: 1780,
  approvedBy: null,
  idempotencyKey: null,
  lines: [],
  createdAt: '2026-12-04T08:00:00Z',
  updatedAt: '2026-12-04T08:00:00Z',
  version: 1,
};

const poDetail = {
  ...poListItem,
  lines: [
    {
      id: '44444444-4444-4444-8444-444444444444',
      poId: poListItem.id,
      skuId: '55555555-5555-4555-8555-555555555555',
      uomId: null,
      qtyOrdered: 20,
      qtyReceived: 0,
      unitCost: 89,
      lineTotal: 1780,
      createdAt: '2026-12-04T08:00:00Z',
    },
  ],
};

const grn = {
  id: '66666666-6666-4666-8666-666666666666',
  grnNumber: 'GRN-1001',
  poId: poListItem.id,
  storeId: poListItem.storeId,
  receivedDate: '2026-12-04',
  status: 'DRAFT',
  idempotencyKey: 'grn-GRN-1001',
  lines: [
    {
      id: '77777777-7777-4777-8777-777777777777',
      grnId: '66666666-6666-4666-8666-666666666666',
      poLineId: poDetail.lines[0].id,
      skuId: poDetail.lines[0].skuId,
      qtyReceived: 20,
      qtyAccepted: 20,
      qtyRejected: 0,
      batchId: null,
      qcStatus: 'PENDING',
      createdAt: '2026-12-04T09:00:00Z',
    },
  ],
  createdAt: '2026-12-04T09:00:00Z',
  updatedAt: '2026-12-04T09:00:00Z',
  version: 1,
};

describe('getOpenPurchaseOrders', () => {
  it('lists SENT orders and fills in lines from GetById', async () => {
    stubFetch([
      jsonResponse(200, { items: [poListItem], page: 1, pageSize: 20, total: 1 }),
      jsonResponse(200, { items: [], page: 1, pageSize: 20, total: 0 }),
      jsonResponse(200, poDetail),
    ]);
    const result = await getOpenPurchaseOrders();
    expect(result.live).toBe(true);
    expect(result.data?.length).toBe(1);
    expect(result.data?.[0].poNumber).toBe('PO-2001');
    expect(result.data?.[0].lines.length).toBe(1);
    expect(result.data?.[0].lines[0].qtyOrdered).toBe(20);
  });

  it('returns live false when the gateway is unreachable', async () => {
    stubFetch([new Error('fetch failed')]);
    const result = await getOpenPurchaseOrders();
    expect(result).toEqual({ live: false, status: 0, kind: 'unreachable', data: null });
  });

  it('returns live false on a 401', async () => {
    stubFetch([jsonResponse(401, { title: 'Unauthorized' })]);
    const result = await getOpenPurchaseOrders();
    expect(result.live).toBe(false);
  });
});

describe('getPurchaseOrder', () => {
  it('returns the order with lines on 200', async () => {
    stubFetch([jsonResponse(200, poDetail)]);
    const result = await getPurchaseOrder(poListItem.id);
    expect(result.live).toBe(true);
    expect(result.data?.lines[0].qtyReceived).toBe(0);
  });
});

describe('getSuppliers', () => {
  it('returns the supplier names on 200', async () => {
    stubFetch([
      jsonResponse(200, {
        items: [{ id: poListItem.supplierId, code: 'SUP-001', name: 'Anaya Wholesale' }],
        page: 1,
        pageSize: 100,
        total: 1,
      }),
    ]);
    const result = await getSuppliers();
    expect(result.live).toBe(true);
    expect(result.data?.[0].name).toBe('Anaya Wholesale');
  });
});

describe('createGoodsReceipt', () => {
  it('creates the GRN on 201', async () => {
    stubFetch([jsonResponse(201, grn)]);
    const result = await createGoodsReceipt({
      grnNumber: 'GRN-1001',
      poId: poListItem.id,
      storeId: poListItem.storeId,
      receivedDate: '2026-12-04',
      idempotencyKey: 'grn-GRN-1001',
      lines: [
        {
          poLineId: poDetail.lines[0].id,
          skuId: poDetail.lines[0].skuId,
          qtyReceived: 20,
          qtyAccepted: 20,
          batchId: null,
        },
      ],
    });
    expect(result.ok).toBe(true);
    expect(result.status).toBe(201);
    expect(result.data?.grnNumber).toBe('GRN-1001');
  });

  it('surfaces the API detail on a 400 over-receipt', async () => {
    stubFetch([
      jsonResponse(400, {
        title: 'Validation failed',
        detail: 'Received quantity exceeds the ordered quantity.',
      }),
    ]);
    const result = await createGoodsReceipt({
      grnNumber: 'GRN-1001',
      poId: poListItem.id,
      storeId: poListItem.storeId,
      receivedDate: '2026-12-04',
      idempotencyKey: 'grn-GRN-1001',
      lines: [
        {
          poLineId: poDetail.lines[0].id,
          skuId: poDetail.lines[0].skuId,
          qtyReceived: 21,
          qtyAccepted: 21,
          batchId: null,
        },
      ],
    });
    expect(result.ok).toBe(false);
    expect(result.status).toBe(400);
    expect(result.error).toBe('Received quantity exceeds the ordered quantity.');
  });

  it('returns status 0 when the gateway is unreachable', async () => {
    stubFetch([new Error('fetch failed')]);
    const result = await createGoodsReceipt({
      grnNumber: 'GRN-1001',
      poId: poListItem.id,
      storeId: poListItem.storeId,
      receivedDate: '2026-12-04',
      idempotencyKey: 'grn-GRN-1001',
      lines: [],
    });
    expect(result.ok).toBe(false);
    expect(result.status).toBe(0);
  });
});

describe('GRN lifecycle', () => {
  it('submits for QC, records a pass, and posts', async () => {
    stubFetch([
      jsonResponse(200, { ...grn, status: 'QC_PENDING' }),
      jsonResponse(200, { ...grn.lines[0], qcStatus: 'PASS' }),
      jsonResponse(200, { ...grn, status: 'POSTED' }),
    ]);
    const submitted = await submitGoodsReceiptForQc(grn.id);
    expect(submitted.ok).toBe(true);
    expect(submitted.data?.status).toBe('QC_PENDING');
    const qc = await recordGoodsReceiptQc(grn.id, grn.lines[0].id, true);
    expect(qc.ok).toBe(true);
    expect(qc.data?.qcStatus).toBe('PASS');
    const posted = await postGoodsReceipt(grn.id);
    expect(posted.ok).toBe(true);
    expect(posted.data?.status).toBe('POSTED');
  });
});

import { getPendingGoodsReceipts } from './procurement-api';
describe('partial PO + kind preservation', () => {
  it('open POs include PARTIALLY_RECEIVED', async () => {
    const partial = { ...poListItem, id: '99999999-9999-4999-8999-999999999999', poNumber: 'PO-2002', status: 'PARTIALLY_RECEIVED' };
    const fetchMock = stubFetch([
      jsonResponse(200, { items: [poListItem], page: 1, pageSize: 20, total: 1 }),
      jsonResponse(200, { items: [partial], page: 1, pageSize: 20, total: 1 }),
      jsonResponse(200, poDetail),
      jsonResponse(200, { ...partial, lines: poDetail.lines }),
    ]);
    const result = await getOpenPurchaseOrders();
    expect(result.live).toBe(true);
    expect(result.data?.map((p) => p.status).sort()).toEqual(['PARTIALLY_RECEIVED', 'SENT']);
    const urls = fetchMock.mock.calls.map((c) => String(c[0]));
    expect(urls.some((u) => u.includes('status=PARTIALLY_RECEIVED'))).toBe(true);
  });
  it('pending GRNs preserve 403 kind, not unreachable', async () => {
    stubFetch([jsonResponse(403, { title: 'Forbidden' }), jsonResponse(200, { items: [], page: 1, pageSize: 20, total: 0 })]);
    const result = await getPendingGoodsReceipts();
    expect(result).toEqual({ live: false, status: 403, kind: 'forbidden', data: null });
  });
});
