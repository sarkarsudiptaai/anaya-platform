// Unit tests for the Catalog masters client (lib/catalog-api.ts) and the
// demo store (components/catalog/demo-catalog.ts). The gateway is never
// called for real — global fetch is stubbed, and next/headers +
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
  createBrand,
  createSku,
  deleteBrand,
  deleteCategory,
  listBrands,
  listCategories,
} from './catalog-api';
import {
  demoCreateBrand,
  demoCreateSku,
  demoDeleteBrand,
  getDemoBrands,
  getDemoSkus,
  resetDemoCatalog,
} from '../components/catalog/demo-catalog';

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
  resetDemoCatalog();
});

const brandPage = {
  items: [{ id: 'b1', name: 'Amul', createdAt: '2026-12-04T00:00:00Z', updatedAt: '2026-12-04T00:00:00Z', version: 1 }],
  page: 1,
  pageSize: 100,
  total: 1,
};

describe('listBrands', () => {
  it('returns the live page when Catalog answers 200', async () => {
    stubFetch([jsonResponse(200, brandPage)]);
    const result = await listBrands();
    expect(result.live).toBe(true);
    expect(result.status).toBe(200);
    expect(result.data?.items[0].name).toBe('Amul');
    expect(result.data?.total).toBe(1);
  });

  it('is not live when the gateway cannot be reached', async () => {
    stubFetch([new Error('ECONNREFUSED')]);
    const result = await listBrands();
    expect(result.live).toBe(false);
    expect(result.status).toBe(0);
    expect(result.data).toBeNull();
  });

  it('is not live on a 401', async () => {
    stubFetch([jsonResponse(401, { title: 'Unauthorized' })]);
    const result = await listBrands();
    expect(result.live).toBe(false);
    expect(result.status).toBe(401);
  });
});

describe('listCategories', () => {
  it('returns the live page when Catalog answers 200', async () => {
    stubFetch([
      jsonResponse(200, {
        items: [{ id: 'c1', code: 'GROCERY', name: 'Grocery', parentId: null, createdAt: '2026-12-04T00:00:00Z', updatedAt: '2026-12-04T00:00:00Z', version: 1 }],
        page: 1,
        pageSize: 100,
        total: 1,
      }),
    ]);
    const result = await listCategories();
    expect(result.live).toBe(true);
    expect(result.data?.items[0].code).toBe('GROCERY');
  });
});

describe('createBrand', () => {
  it('returns the created brand on 201', async () => {
    stubFetch([
      jsonResponse(201, { id: 'b2', name: 'Nestle', createdAt: '2026-12-04T00:00:00Z', updatedAt: '2026-12-04T00:00:00Z', version: 1 }),
    ]);
    const result = await createBrand('Nestle');
    expect(result.ok).toBe(true);
    expect(result.status).toBe(201);
    expect(result.data?.name).toBe('Nestle');
  });

  it('says the brand already exists on a 409', async () => {
    stubFetch([jsonResponse(409, { title: 'Conflict', detail: 'A brand with this name already exists.' })]);
    const result = await createBrand('Amul');
    expect(result.ok).toBe(false);
    expect(result.status).toBe(409);
    expect(result.error).toContain('already exists');
  });

  it('is not ok when the gateway cannot be reached', async () => {
    stubFetch([new Error('ECONNREFUSED')]);
    const result = await createBrand('Amul');
    expect(result.ok).toBe(false);
    expect(result.status).toBe(0);
  });
});

describe('createSku', () => {
  it('sends the CreateSkuRequest fields and returns the created SKU on 201', async () => {
    const fetchMock = stubFetch([
      jsonResponse(201, {
        id: 's1', skuCode: 'COLGATE', name: 'Colgate Toothpaste 100g',
        categoryId: 'c1', brandId: 'b1', baseUomId: 'u1', makeOrBuy: 'BUY',
        hsnCode: '3306', barcode: 'demo-colgate', isActive: true,
        createdAt: '2026-12-04T00:00:00Z', updatedAt: '2026-12-04T00:00:00Z', version: 1,
      }),
    ]);
    const result = await createSku({
      skuCode: 'COLGATE',
      name: 'Colgate Toothpaste 100g',
      categoryId: 'c1',
      brandId: 'b1',
      baseUomId: 'u1',
      makeOrBuy: 'BUY',
      hsnCode: '3306',
      barcode: 'demo-colgate',
    });
    expect(result.ok).toBe(true);
    expect(result.data?.skuCode).toBe('COLGATE');
    const sent = JSON.parse(String(fetchMock.mock.calls[0][1]?.body ?? '{}')) as Record<string, unknown>;
    expect(sent).toEqual({
      skuCode: 'COLGATE',
      name: 'Colgate Toothpaste 100g',
      categoryId: 'c1',
      brandId: 'b1',
      baseUomId: 'u1',
      makeOrBuy: 'BUY',
      hsnCode: '3306',
      barcode: 'demo-colgate',
    });
  });

  it('refuses a SKU without a category on a 400', async () => {
    stubFetch([jsonResponse(400, { title: 'Validation failed', detail: 'CategoryId is required.' })]);
    const result = await createSku({
      skuCode: 'X1', name: 'No category', categoryId: '', brandId: null,
      baseUomId: 'u1', makeOrBuy: 'BUY', hsnCode: null, barcode: null,
    });
    expect(result.ok).toBe(false);
    expect(result.status).toBe(400);
    expect(result.error).toContain('CategoryId is required');
  });
});

describe('deleteBrand', () => {
  it('succeeds with no data on 204', async () => {
    stubFetch([jsonResponse(204, null)]);
    const result = await deleteBrand('b1');
    expect(result.ok).toBe(true);
    expect(result.status).toBe(204);
    expect(result.data).toBeNull();
  });

  it('says the brand is in use on a 409', async () => {
    stubFetch([jsonResponse(409, { title: 'Conflict', detail: 'Brand is in use by SKUs.' })]);
    const result = await deleteBrand('b1');
    expect(result.ok).toBe(false);
    expect(result.status).toBe(409);
    expect(result.error).toContain('in use');
  });
});

describe('deleteCategory', () => {
  it('says the category is in use on a 409', async () => {
    stubFetch([jsonResponse(409, { title: 'Conflict', detail: 'Category is in use by SKUs.' })]);
    const result = await deleteCategory('c1');
    expect(result.ok).toBe(false);
    expect(result.error).toContain('in use');
  });
});

describe('demo catalog store', () => {
  it('seeds the three established demo products', () => {
    const skus = getDemoSkus();
    expect(skus).toHaveLength(3);
    expect(skus.map((s) => s.skuCode).sort()).toEqual(['AMUL-MILK', 'COLGATE', 'TOOR-DAL']);
  });

  it('refuses a duplicate brand name in demo', () => {
    const result = demoCreateBrand('Amul');
    expect(result.ok).toBe(false);
    if (!result.ok) expect(result.error).toContain('already exists');
    expect(getDemoBrands()).toHaveLength(2);
  });

  it('refuses to delete a brand in use by a demo product', () => {
    const result = demoDeleteBrand('demo-brand-colgate');
    expect(result.ok).toBe(false);
    if (!result.ok) expect(result.error).toContain('in use');
    expect(getDemoBrands()).toHaveLength(2);
  });

  it('refuses a demo SKU whose category does not exist', () => {
    const result = demoCreateSku({
      skuCode: 'X1', name: 'Orphan', categoryId: 'no-such-category',
      brandId: null, baseUomId: 'demo-uom-pcs', makeOrBuy: 'BUY',
      hsnCode: null, barcode: null,
    });
    expect(result.ok).toBe(false);
    if (!result.ok) expect(result.error).toContain('category');
    expect(getDemoSkus()).toHaveLength(3);
  });
});
