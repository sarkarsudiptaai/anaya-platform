// Server-only typed client for Catalog masters (Catalog 5002, via the
// Gateway port 5000). Lists return { live, status, kind, data } and NEVER
// throw on network failure; mutations return { ok, status, data, error }
// with a ProblemDetails-aware plain-language error. Demo masters may
// stand in ONLY when kind is 'unreachable' (and demo is opted in) —
// 401/403/404/5xx are honest states, never demo dressed as truth.
//
// Shapes are copied from the backend DTOs (Anaya.Catalog.Application/Dtos)
// and CATALOG_EXIT_CHECK.md — 31 routes, all v1 paths kept. JSON is
// camelCase (ASP.NET Core default). Deletes return 204; a guarded delete
// of an in-use Brand, Category or UoM returns 409.
//
// Only SKUs support server-side ?search= — brands, categories, UoMs,
// tax slabs and HSN masters list page/pageSize only, so those pages filter
// the fetched page client-side. SKU list/search lives in lib/api.ts
// (getSkus) — imported here, never duplicated.
import 'server-only';

import { gatewayFetch, gatewayJson } from './gateway';
import type { Brand, Paged, Sku } from './api';
import type { GatewayKind } from './session';

export type { Brand, Sku };

export type Category = {
  id: string;
  code: string;
  name: string;
  parentId: string | null;
  createdAt: string;
  updatedAt: string;
  version: number;
};

export type Uom = {
  id: string;
  code: string;
  name: string;
  isBase: boolean;
  baseUomId: string | null;
  conversionFactor: number | null;
  createdAt: string;
  updatedAt: string;
  version: number;
};

export type TaxSlab = {
  id: string;
  code: string;
  cgstRate: number | null;
  sgstRate: number | null;
  igstRate: number | null;
  effectiveFrom: string | null;
  effectiveTo: string | null;
  createdAt: string;
  updatedAt: string;
  version: number;
};

export type HsnMaster = {
  id: string;
  hsnCode: string;
  description: string | null;
  gstRate: number | null;
  createdAt: string;
  updatedAt: string;
  version: number;
};

export type CatalogResult<T> = {
  /** True only when the gateway answered 2xx with data. */
  live: boolean;
  status: number;
  /** live / unreachable / unauthenticated / forbidden / not-found / error.
   * Demo is allowed only on 'unreachable' (+ explicit opt-in). */
  kind: GatewayKind;
  data: T | null;
};

export type MutationResult<T> = {
  ok: boolean;
  status: number;
  data: T | null;
  error?: string;
};

async function list<T>(
  path: string,
): Promise<CatalogResult<Paged<T>>> {
  let result: Awaited<ReturnType<typeof gatewayJson<Paged<T>>>>;
  try {
    result = await gatewayJson<Paged<T>>(path);
  } catch {
    return { live: false, status: 0, kind: 'unreachable', data: null };
  }
  if (!result.ok || result.data === null) {
    return { live: false, status: result.status, kind: result.kind, data: null };
  }
  return { live: true, status: result.status, kind: 'live', data: result.data };
}

function pageQuery(page: number, pageSize: number): string {
  return `page=${page}&pageSize=${pageSize}`;
}

/** GET /catalog/api/brands — Catalog 5002. */
export function listBrands(
  page = 1,
  pageSize = 100,
): Promise<CatalogResult<Paged<Brand>>> {
  return list<Brand>(`/catalog/api/brands?${pageQuery(page, pageSize)}`);
}

/** GET /catalog/api/categories — Catalog 5002. */
export function listCategories(
  page = 1,
  pageSize = 100,
): Promise<CatalogResult<Paged<Category>>> {
  return list<Category>(
    `/catalog/api/categories?${pageQuery(page, pageSize)}`,
  );
}

/** GET /catalog/api/uoms — Catalog 5002. */
export function listUoms(
  page = 1,
  pageSize = 100,
): Promise<CatalogResult<Paged<Uom>>> {
  return list<Uom>(`/catalog/api/uoms?${pageQuery(page, pageSize)}`);
}

/** GET /catalog/api/tax-slabs — Catalog 5002. Read-only in the UI. */
export function listTaxSlabs(
  page = 1,
  pageSize = 100,
): Promise<CatalogResult<Paged<TaxSlab>>> {
  return list<TaxSlab>(
    `/catalog/api/tax-slabs?${pageQuery(page, pageSize)}`,
  );
}

/** GET /catalog/api/hsn — Catalog 5002. Read-only in the UI. */
export function listHsnMasters(
  page = 1,
  pageSize = 100,
): Promise<CatalogResult<Paged<HsnMaster>>> {
  return list<HsnMaster>(`/catalog/api/hsn?${pageQuery(page, pageSize)}`);
}

/** Plain-language error for a failed mutation, from the HTTP status. */
function mutationError(
  status: number,
  detail: string | undefined,
  kind: 'save' | 'delete',
): string {
  if (status === 0) return 'Could not reach the Anaya services.';
  if (detail) return detail;
  switch (status) {
    case 400:
      return 'The services refused those fields — check them and try again.';
    case 401:
      return 'Your sign-in has expired — log in again.';
    case 403:
      return 'You do not have permission for this step.';
    case 404:
      return 'Not found — it may have been changed elsewhere.';
    case 409:
      return kind === 'delete'
        ? 'It is in use somewhere else, so it cannot be deleted.'
        : 'One of those already exists — check the code or name.';
    default:
      return `The services answered ${status}.`;
  }
}

/**
 * POST/PUT/DELETE through the gateway with a ProblemDetails-aware result.
 * Reads the failure body for its `detail`/`title` when the API gives one.
 */
async function mutate<T>(
  path: string,
  init: RequestInit,
  kind: 'save' | 'delete',
): Promise<MutationResult<T>> {
  let res: Response;
  try {
    res = await gatewayFetch(path, init);
  } catch {
    return {
      ok: false,
      status: 0,
      data: null,
      error: mutationError(0, undefined, kind),
    };
  }
  if (!res.ok) {
    let detail: string | undefined;
    try {
      const body = (await res.json()) as {
        detail?: unknown;
        title?: unknown;
      };
      if (typeof body.detail === 'string') detail = body.detail;
      else if (typeof body.title === 'string') detail = body.title;
    } catch {
      // No JSON error body — fall back to the status message.
    }
    return {
      ok: false,
      status: res.status,
      data: null,
      error: mutationError(res.status, detail, kind),
    };
  }
  if (res.status === 204) return { ok: true, status: 204, data: null };
  const data = (await res.json()) as T;
  return { ok: true, status: res.status, data };
}

function post<T>(path: string, body: unknown): Promise<MutationResult<T>> {
  return mutate<T>(path, { method: 'POST', body: JSON.stringify(body) }, 'save');
}

function put<T>(path: string, body: unknown): Promise<MutationResult<T>> {
  return mutate<T>(path, { method: 'PUT', body: JSON.stringify(body) }, 'save');
}

function del(path: string): Promise<MutationResult<null>> {
  return mutate<null>(path, { method: 'DELETE' }, 'delete');
}

// ---- Brands ----

/** POST /catalog/api/brands — body { name }. */
export function createBrand(name: string): Promise<MutationResult<Brand>> {
  return post<Brand>('/catalog/api/brands', { name });
}

/** PUT /catalog/api/brands/{id} — body { name }. */
export function updateBrand(
  id: string,
  name: string,
): Promise<MutationResult<Brand>> {
  return put<Brand>(`/catalog/api/brands/${id}`, { name });
}

/** DELETE /catalog/api/brands/{id} — 204 on success, 409 while in use. */
export function deleteBrand(id: string): Promise<MutationResult<null>> {
  return del(`/catalog/api/brands/${id}`);
}

// ---- Categories ----

/** POST /catalog/api/categories — body { code, name, parentId }. */
export function createCategory(input: {
  code: string;
  name: string;
  parentId: string | null;
}): Promise<MutationResult<Category>> {
  return post<Category>('/catalog/api/categories', input);
}

/** PUT /catalog/api/categories/{id} — body { name, parentId }. */
export function updateCategory(
  id: string,
  input: { name: string; parentId: string | null },
): Promise<MutationResult<Category>> {
  return put<Category>(`/catalog/api/categories/${id}`, input);
}

/** DELETE /catalog/api/categories/{id} — 204 on success, 409 while in use. */
export function deleteCategory(id: string): Promise<MutationResult<null>> {
  return del(`/catalog/api/categories/${id}`);
}

// ---- UoMs ----

/** POST /catalog/api/uoms — body { code, name, isBase, baseUomId, conversionFactor }. */
export function createUom(input: {
  code: string;
  name: string;
  isBase: boolean;
  baseUomId: string | null;
  conversionFactor: number | null;
}): Promise<MutationResult<Uom>> {
  return post<Uom>('/catalog/api/uoms', input);
}

/** PUT /catalog/api/uoms/{id} — body { name, isBase, baseUomId, conversionFactor }. */
export function updateUom(
  id: string,
  input: {
    name: string;
    isBase: boolean;
    baseUomId: string | null;
    conversionFactor: number | null;
  },
): Promise<MutationResult<Uom>> {
  return put<Uom>(`/catalog/api/uoms/${id}`, input);
}

/** DELETE /catalog/api/uoms/{id} — 204 on success, 409 while in use. */
export function deleteUom(id: string): Promise<MutationResult<null>> {
  return del(`/catalog/api/uoms/${id}`);
}

// ---- SKUs ----

/** POST /catalog/api/skus — body per CreateSkuRequest. */
export function createSku(input: {
  skuCode: string;
  name: string;
  categoryId: string;
  brandId: string | null;
  baseUomId: string;
  makeOrBuy: string;
  hsnCode: string | null;
  barcode: string | null;
  pluCode?: string | null;
}): Promise<MutationResult<Sku>> {
  return post<Sku>('/catalog/api/skus', input);
}

/** PUT /catalog/api/skus/{id} — body per UpdateSkuRequest. */
export function updateSku(
  id: string,
  input: {
    name: string;
    categoryId: string;
    brandId: string | null;
    baseUomId: string;
    makeOrBuy: string;
    hsnCode: string | null;
    barcode: string | null;
    pluCode?: string | null;
  },
): Promise<MutationResult<Sku>> {
  return put<Sku>(`/catalog/api/skus/${id}`, input);
}

// There is deliberately NO deleteSku: SkusController has no DELETE —
// a SKU is deactivated (history, stock and returns keep working) and
// reactivated through the lifecycle leg below.

/** POST /catalog/api/skus/{id}/deactivate — a SKU is never hard-deleted. */
export function deactivateSku(id: string): Promise<MutationResult<Sku>> {
  return mutate<Sku>(
    `/catalog/api/skus/${id}/deactivate`,
    { method: 'POST' },
    'save',
  );
}

/** POST /catalog/api/platform-catalog/skus/{id}/lifecycle
 * { lifecycleStatus: 'ACTIVE' } — reactivates a deactivated SKU
 * (SetLifecycle ACTIVE also sets IsActive). Returns true. */
export function reactivateSku(id: string): Promise<MutationResult<boolean>> {
  return post<boolean>(`/catalog/api/platform-catalog/skus/${id}/lifecycle`, {
    lifecycleStatus: 'ACTIVE',
  });
}

// ---- Slice B: HSN/tax-slab editors, barcode register, variants ----
// Create: POST /catalog/api/hsn, /catalog/api/tax-slabs (catalog.write).
// Edit: PUT /catalog/api/platform-catalog/hsn/{id} {description,gstRate},
// PUT .../tax-slabs/{id} {cgstRate,sgstRate,igstRate,endDate}.
export type SkuBarcode = {
  id: string; skuId: string; barcode: string; kind: string;
  qtyMultiplier: number; uomCode: string | null; isActive: boolean; version: number;
};
export type VariantGroup = { id: string; name: string; description: string | null; version: number };
export type SkuVariant = {
  id: string; variantGroupId: string; skuId: string;
  attributeName: string; attributeValue: string | null; version: number;
};
export type VariantMatrixResult = {
  parentSkuId: string; variantGroupId: string;
  children: { skuId?: string; skuCode?: string; name?: string }[]; skippedExisting: number;
};
export const createHsnMaster = (b: { hsnCode: string; description: string | null; gstRate: number | null }) =>
  post<HsnMaster>('/catalog/api/hsn', b);
export const updateHsnMaster = (id: string, b: { description: string | null; gstRate: number | null }) =>
  put<boolean>(`/catalog/api/platform-catalog/hsn/${id}`, b);
export const createTaxSlab = (b: { code: string; cgstRate: number | null; sgstRate: number | null; igstRate: number | null; effectiveFrom: string | null; effectiveTo: string | null }) =>
  post<TaxSlab>('/catalog/api/tax-slabs', b);
export const updateTaxSlab = (id: string, b: { cgstRate: number | null; sgstRate: number | null; igstRate: number | null; endDate: string | null }) =>
  put<boolean>(`/catalog/api/platform-catalog/tax-slabs/${id}`, b);
export const listSkuBarcodes = (skuId: string, page = 1, pageSize = 50) =>
  list<SkuBarcode>(`/catalog/api/skus/${skuId}/barcodes?${pageQuery(page, pageSize)}`);
export const addSkuBarcode = (skuId: string, b: { barcode: string; kind: string; qtyMultiplier: number; uomCode: string | null }) =>
  post<SkuBarcode>(`/catalog/api/skus/${skuId}/barcodes`, b);
export const deactivateSkuBarcode = (barcodeId: string) =>
  mutate<SkuBarcode>(`/catalog/api/skus/barcodes/${barcodeId}/deactivate`, { method: 'POST' }, 'save');
export const listVariantGroups = (page = 1, pageSize = 100) =>
  list<VariantGroup>(`/catalog/api/variant-groups?${pageQuery(page, pageSize)}`);
export const createVariantGroup = (b: { name: string; description: string | null }) =>
  post<VariantGroup>('/catalog/api/variant-groups', b);
export const listVariants = (groupId: string, page = 1, pageSize = 100) =>
  list<SkuVariant>(`/catalog/api/variant-groups/${groupId}/variants?${pageQuery(page, pageSize)}`);
export const createVariant = (groupId: string, b: { skuId: string; attributeName: string; attributeValue: string | null }) =>
  post<SkuVariant>(`/catalog/api/variant-groups/${groupId}/variants`, b);
export const generateVariantMatrix = (parentSkuId: string, axes: { name: string; values: string[] }[]) =>
  post<VariantMatrixResult>('/catalog/api/platform-catalog/variant-matrix', { parentSkuId, axes });
