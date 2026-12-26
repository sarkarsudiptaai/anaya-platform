// Server Actions for the Catalog masters. Every mutation runs here, on
// the server, so the platform JWT never reaches the browser — the client
// only ever sees plain results. In demo mode the same steps run against
// the in-memory demo store and the result is marked demo. Errors are
// plain sentences, never stack traces or status dumps.
'use server';

import { revalidatePath } from 'next/cache';

import type { Brand, Sku } from '@/lib/api';
import { getSessionUser } from '@/lib/auth';
import {
  createBrand,
  createCategory,
  createSku,
  createUom,
  deleteBrand,
  deleteCategory,
  deleteUom,
  deactivateSku,
  reactivateSku,
  updateBrand,
  updateCategory,
  updateSku,
  updateUom,
  type Category,
  type Uom,
} from '@/lib/catalog-api';
import { hasPermission } from '@/lib/session';
import {
  demoCreateBrand,
  demoCreateCategory,
  demoCreateSku,
  demoCreateUom,
  demoDeactivateSku,
  demoDeleteBrand,
  demoDeleteCategory,
  demoDeleteUom,
  demoReactivateSku,
  demoUpdateBrand,
  demoUpdateCategory,
  demoUpdateSku,
  demoUpdateUom,
} from './demo-catalog';

export type CatalogMode = 'live' | 'demo';

export type CatalogActionResult = {
  ok: boolean;
  error?: string;
  /** True when the save happened in the demo store, not the services. */
  demo?: boolean;
};

function fail(error: string): CatalogActionResult {
  return { ok: false, error };
}

function errorForStatus(status: number, kind: 'save' | 'delete'): string {
  if (status === 0) {
    return 'Could not reach the Anaya services. Check the Gateway is running and try again.';
  }
  if (status === 400) {
    return 'The services refused those fields — check them and try again.';
  }
  if (status === 401) {
    return 'Your sign-in has run out — log in again and retry.';
  }
  if (status === 403) {
    return 'Your role cannot do this step — ask the shop owner.';
  }
  if (status === 404) {
    return 'That master no longer exists on the services.';
  }
  if (status === 409) {
    return kind === 'delete'
      ? 'It is in use somewhere else, so it cannot be deleted.'
      : 'One of those already exists — check the code or name.';
  }
  return 'The services answered with an error — try again.';
}

function fromDemo<T>(
  result: { ok: true; item: T } | { ok: false; error: string },
): CatalogActionResult {
  return result.ok ? { ok: true, demo: true } : fail(result.error);
}

function nullToEmpty(value: FormDataEntryValue | null): string {
  return typeof value === 'string' ? value.trim() : '';
}

function nullToGuid(value: FormDataEntryValue | null): string | null {
  const trimmed = nullToEmpty(value);
  return trimmed === '' ? null : trimmed;
}

function parseFactor(value: FormDataEntryValue | null): number | null {
  const trimmed = nullToEmpty(value);
  if (trimmed === '') return null;
  const parsed = Number(trimmed);
  return Number.isFinite(parsed) ? parsed : null;
}

// ---- Brands ----

export async function saveBrandAction(
  mode: CatalogMode,
  form: FormData,
): Promise<CatalogActionResult> {
  const id = nullToEmpty(form.get('id'));
  const name = nullToEmpty(form.get('name'));
  if (!name) return fail('Give the brand a name.');
  if (mode === 'demo') {
    const result =
      id === '' ? demoCreateBrand(name) : demoUpdateBrand(id, name);
    return fromDemo(result);
  }
  const result =
    id === '' ? await createBrand(name) : await updateBrand(id, name);
  if (!result.ok) return fail(result.error ?? errorForStatus(result.status, 'save'));
  revalidatePath('/app/catalog/brands');
  return { ok: true };
}

export async function deleteBrandAction(
  mode: CatalogMode,
  id: string,
): Promise<CatalogActionResult> {
  if (mode === 'demo') return fromDemo(demoDeleteBrand(id));
  const result = await deleteBrand(id);
  if (!result.ok) return fail(result.error ?? errorForStatus(result.status, 'delete'));
  revalidatePath('/app/catalog/brands');
  return { ok: true };
}

// ---- Categories ----

export async function saveCategoryAction(
  mode: CatalogMode,
  form: FormData,
): Promise<CatalogActionResult> {
  const id = nullToEmpty(form.get('id'));
  const code = nullToEmpty(form.get('code')).toUpperCase();
  const name = nullToEmpty(form.get('name'));
  const parentId = nullToGuid(form.get('parentId'));
  if (id === '' && !code) return fail('Give the category a code.');
  if (!name) return fail('Give the category a name.');
  if (parentId === id && id !== '') {
    return fail('A category cannot be its own parent.');
  }
  if (mode === 'demo') {
    const result =
      id === ''
        ? demoCreateCategory({ code, name, parentId })
        : demoUpdateCategory(id, { name, parentId });
    return fromDemo(result);
  }
  const result =
    id === ''
      ? await createCategory({ code, name, parentId })
      : await updateCategory(id, { name, parentId });
  if (!result.ok) return fail(result.error ?? errorForStatus(result.status, 'save'));
  revalidatePath('/app/catalog/categories');
  return { ok: true };
}

export async function deleteCategoryAction(
  mode: CatalogMode,
  id: string,
): Promise<CatalogActionResult> {
  if (mode === 'demo') return fromDemo(demoDeleteCategory(id));
  const result = await deleteCategory(id);
  if (!result.ok) return fail(result.error ?? errorForStatus(result.status, 'delete'));
  revalidatePath('/app/catalog/categories');
  return { ok: true };
}

// ---- UoMs ----

export async function saveUomAction(
  mode: CatalogMode,
  form: FormData,
): Promise<CatalogActionResult> {
  const id = nullToEmpty(form.get('id'));
  const code = nullToEmpty(form.get('code')).toUpperCase();
  const name = nullToEmpty(form.get('name'));
  const isBase = form.get('isBase') === 'on';
  const baseUomId = isBase ? null : nullToGuid(form.get('baseUomId'));
  const factorText = nullToEmpty(form.get('conversionFactor'));
  const conversionFactor = isBase ? null : parseFactor(form.get('conversionFactor'));
  if (id === '' && !code) return fail('Give the unit a code.');
  if (!name) return fail('Give the unit a name.');
  if (!isBase) {
    if (baseUomId === null) {
      return fail('A non-base unit needs a base unit to convert to.');
    }
    if (baseUomId === id && id !== '') {
      return fail('A unit cannot convert to itself.');
    }
    if (factorText === '' || conversionFactor === null || conversionFactor <= 0) {
      return fail('Give the conversion factor — how many base units one of these is.');
    }
  }
  if (mode === 'demo') {
    const result =
      id === ''
        ? demoCreateUom({ code, name, isBase, baseUomId, conversionFactor })
        : demoUpdateUom(id, { name, isBase, baseUomId, conversionFactor });
    return fromDemo(result);
  }
  const result =
    id === ''
      ? await createUom({ code, name, isBase, baseUomId, conversionFactor })
      : await updateUom(id, { name, isBase, baseUomId, conversionFactor });
  if (!result.ok) return fail(result.error ?? errorForStatus(result.status, 'save'));
  revalidatePath('/app/catalog/uoms');
  return { ok: true };
}

export async function deleteUomAction(
  mode: CatalogMode,
  id: string,
): Promise<CatalogActionResult> {
  if (mode === 'demo') return fromDemo(demoDeleteUom(id));
  const result = await deleteUom(id);
  if (!result.ok) return fail(result.error ?? errorForStatus(result.status, 'delete'));
  revalidatePath('/app/catalog/uoms');
  return { ok: true };
}

// ---- SKUs ----
// No delete action: the backend has no SKU DELETE. Deactivate +
// reactivate (lifecycle ACTIVE) only. Live writes require
// catalog.write here as well as in Catalog itself.

async function requireCatalogWrite(
  mode: CatalogMode,
): Promise<string | null> {
  if (mode === 'demo') return null;
  const session = await getSessionUser();
  if (!session) return 'Your sign-in has run out — log in again and retry.';
  if (!hasPermission(session, 'catalog.write')) {
    return 'Your role cannot change products (catalog.write) — ask the shop owner.';
  }
  return null;
}

export async function saveSkuAction(
  mode: CatalogMode,
  form: FormData,
): Promise<CatalogActionResult> {
  const id = nullToEmpty(form.get('id'));
  const skuCode = nullToEmpty(form.get('skuCode')).toUpperCase();
  const name = nullToEmpty(form.get('name'));
  const categoryId = nullToEmpty(form.get('categoryId'));
  const brandId = nullToGuid(form.get('brandId'));
  const baseUomId = nullToEmpty(form.get('baseUomId'));
  const makeOrBuy = nullToEmpty(form.get('makeOrBuy')).toUpperCase();
  const hsnCode = nullToEmpty(form.get('hsnCode'));
  const barcode = nullToEmpty(form.get('barcode'));
  // PLU: field is always rendered prefilled on edit, so an empty value
  // is an explicit clear — never a silent drop of the stored PLU.
  const pluCode = nullToEmpty(form.get('pluCode'));
  if (id === '' && !skuCode) return fail('Give the product a code.');
  if (!name) return fail('Give the product a name.');
  if (!categoryId) return fail('Choose a category for the product.');
  if (!baseUomId) return fail('Choose a unit for the product.');
  if (makeOrBuy !== 'MAKE' && makeOrBuy !== 'BUY') {
    return fail('Choose BUY or MAKE.');
  }
  const input = {
    name,
    categoryId,
    brandId,
    baseUomId,
    makeOrBuy,
    hsnCode: hsnCode === '' ? null : hsnCode,
    barcode: barcode === '' ? null : barcode,
    pluCode: pluCode === '' ? null : pluCode,
  };
  const denied = await requireCatalogWrite(mode);
  if (denied) return fail(denied);
  if (mode === 'demo') {
    const result =
      id === ''
        ? demoCreateSku({ skuCode, ...input })
        : demoUpdateSku(id, input);
    return fromDemo(result);
  }
  const result =
    id === ''
      ? await createSku({ skuCode, ...input })
      : await updateSku(id, input);
  if (!result.ok) return fail(result.error ?? errorForStatus(result.status, 'save'));
  revalidatePath('/app/catalog/skus');
  return { ok: true };
}

export async function deactivateSkuAction(
  mode: CatalogMode,
  id: string,
): Promise<CatalogActionResult> {
  const denied = await requireCatalogWrite(mode);
  if (denied) return fail(denied);
  if (mode === 'demo') return fromDemo(demoDeactivateSku(id));
  const result = await deactivateSku(id);
  if (!result.ok) return fail(result.error ?? errorForStatus(result.status, 'save'));
  revalidatePath('/app/catalog/skus');
  return { ok: true };
}

export async function reactivateSkuAction(
  mode: CatalogMode,
  id: string,
): Promise<CatalogActionResult> {
  const denied = await requireCatalogWrite(mode);
  if (denied) return fail(denied);
  if (mode === 'demo') return fromDemo(demoReactivateSku(id));
  const result = await reactivateSku(id);
  if (!result.ok) return fail(result.error ?? errorForStatus(result.status, 'save'));
  revalidatePath('/app/catalog/skus');
  return { ok: true };
}

export type { Brand, Category, Sku, Uom };
